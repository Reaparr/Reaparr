using System.Buffers;

namespace Reaparr.Application;

public record MoveFileWithResumeCommand : ICommand<Result>
{
    public required string SourcePath { get; init; }

    public required string TargetPath { get; init; }

    internal string? StagingPath { get; init; }

    internal bool Overwrite { get; init; }

    // A published destination is not an owned partial. Recovery may compare it but never truncate it.
    internal bool VerifyOnly { get; init; }

    public required long CurrentOffset { get; init; }

    public required long DataTotal { get; init; }

    public required Action<MoveFileTransferProgressDTO> Progress { get; init; }
}

public record MoveFileTransferProgressDTO
{
    /// <summary>
    /// Gets or sets the total size received of the file in bytes.
    /// </summary>
    public required long Transferred { get; init; }

    /// <summary>
    /// Gets or sets the total size of the file in bytes.
    /// </summary>
    public required long DataTotal { get; init; }

    /// <summary>
    /// Gets or sets the file transfer speeds.
    /// </summary>
    public required long FileTransferSpeed { get; init; }
}

public class MoveFileWithResumeValidator : AbstractValidator<MoveFileWithResumeCommand>
{
    public MoveFileWithResumeValidator()
    {
        RuleFor(x => x.SourcePath).NotEmpty();
        RuleFor(x => x.TargetPath).NotEmpty();
        RuleFor(x => x.DataTotal).GreaterThan(0);
        RuleFor(x => x.CurrentOffset).GreaterThanOrEqualTo(0);
    }
}

internal sealed class MoveSourceDeletionError(string sourcePath)
    : Error($"Failed to delete source file after move: {sourcePath}");

public class MoveFileWithResumeCommandHandler : ICommandHandler<MoveFileWithResumeCommand, Result>
{
    private readonly ILogger _log;
    private readonly IFile _file;

    /// <summary>
    /// Based on https://github.com/dotnet/runtime/discussions/74405#discussioncomment-3488674
    /// 1048576 bytes = 1 MB
    /// </summary>
    private const int BUFFER_SIZE = 1048576;

    public MoveFileWithResumeCommandHandler(ILogger log, IFile file)
    {
        _log = log.ForContext<MoveFileWithResumeCommandHandler>();
        _file = file;
    }

    public async Task<Result> ExecuteAsync(MoveFileWithResumeCommand command, CancellationToken cancellationToken)
    {
        var sourcePath = command.SourcePath;
        var targetPath = command.TargetPath;
        var currentOffset = command.CurrentOffset;
        var dataTotal = command.DataTotal;

        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommand)).LogWarning();

        if (currentOffset < 0 || currentOffset > dataTotal)
            return CreateByteCountMismatchFailure(dataTotal, currentOffset, sourcePath, targetPath);

        var samePath = Result.Try(() => PathsMatch(_file.FileSystem.Path, sourcePath, targetPath));
        if (samePath.IsFailed)
            return samePath.ToResult().LogIfFailed();
        if (samePath.Value)
            return Result.Fail("Cannot move a file onto itself: {SourcePath}", sourcePath).LogError();

        // Only a legacy nonzero offset resumes directly into the destination.
        var stagingPath = command.StagingPath;
        var overwrite = command.Overwrite;
        if (stagingPath is null && currentOffset == 0)
        {
            overwrite = _file.Exists(targetPath);
            stagingPath = DownloadOutputPaths.GetMoveStagingPath(
                Path.GetDirectoryName(targetPath) ?? string.Empty,
                Guid.NewGuid(),
                overwrite
            );
        }

        var copyPath = stagingPath ?? targetPath;
        var copy = await Result.Try(() => CopyAsync(command, copyPath, cancellationToken));
        if (copy.IsSuccess && stagingPath is not null)
            copy = Result.Try(() => _file.Move(stagingPath, targetPath, overwrite));
        if (copy.IsCancelledOrFailed)
        {
            if (stagingPath is not null && command.StagingPath is null)
                Result.Try(() => _file.Delete(stagingPath)).LogIfFailed();
            return copy.LogIfFailed();
        }

        var deleteSourceResult = Result.Try(() => _file.Delete(sourcePath));
        if (deleteSourceResult.IsFailed)
            return deleteSourceResult.WithError(new MoveSourceDeletionError(sourcePath)).LogError();

        return Result.Ok();
    }

    private async Task<Result> CopyAsync(
        MoveFileWithResumeCommand command,
        string targetPath,
        CancellationToken cancellationToken
    )
    {
        var sourcePath = command.SourcePath;
        var currentOffset = command.CurrentOffset;
        var dataTotal = command.DataTotal;

        var inputStreamResult = Result.Try(() =>
            _file.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read)
        );
        if (inputStreamResult.IsFailed)
            return inputStreamResult.ToResult().LogIfFailed();

        await using (Stream readStream = inputStreamResult.Value)
        {
            var sourceLength = Result.Try(() => inputStreamResult.Value.Length);
            if (sourceLength.IsFailed)
                return sourceLength.ToResult().LogIfFailed();
            if (sourceLength.Value != dataTotal)
                return CreateByteCountMismatchFailure(dataTotal, sourceLength.Value, sourcePath, command.TargetPath);

            var writeStreamResult = Result.Try(() =>
            {
                if (command.CurrentOffset > 0 || (command.StagingPath is not null && _file.Exists(targetPath)))
                {
                    var existing = _file.FileSystem.FileInfo.New(targetPath);
                    if (existing.Exists && existing.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException($"Cannot resume a move through a link at '{targetPath}'");
                    var access = command.VerifyOnly ? FileAccess.Read : FileAccess.ReadWrite;
                    return _file.Open(targetPath, FileMode.Open, access, FileShare.Read);
                }

                return _file.Open(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            });
            if (writeStreamResult.IsFailed)
                return writeStreamResult.ToResult().LogIfFailed();

            await using Stream writeStream = writeStreamResult.Value;
            var targetLength = writeStream.Length;
            if ((currentOffset == 0 || command.VerifyOnly) && targetLength != currentOffset)
                return CreateByteCountMismatchFailure(currentOffset, targetLength, sourcePath, targetPath);
            if (targetLength > dataTotal)
                return CreateByteCountMismatchFailure(dataTotal, targetLength, sourcePath, targetPath);

            var buffer = ArrayPool<byte>.Shared.Rent(BUFFER_SIZE);
            try
            {
                if (currentOffset > 0)
                {
                    if (targetLength < currentOffset)
                        return Result
                            .Fail(
                                "Resume offset {CurrentOffset} exceeds on-disk file length {WriteStreamLength} for '{TargetPath}'; cannot resume safely",
                                currentOffset,
                                targetLength,
                                targetPath
                            )
                            .LogError();

                    // Verify the whole open destination, leaving both streams positioned at the first missing byte.
                    var prefix = await Result.Try(async Task<bool> () =>
                    {
                        for (var remaining = targetLength; remaining > 0; )
                        {
                            var count = (int)Math.Min(remaining, BUFFER_SIZE / 2);
                            var source = buffer.AsMemory(0, count);
                            var target = buffer.AsMemory(BUFFER_SIZE / 2, count);
                            await readStream.ReadExactlyAsync(source, cancellationToken);
                            await writeStream.ReadExactlyAsync(target, cancellationToken);
                            if (!source.Span.SequenceEqual(target.Span))
                                return false;
                            remaining -= count;
                        }
                        return true;
                    });
                    if (prefix.IsCancelled || cancellationToken.IsCancellationRequested)
                        return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommandHandler)).LogWarning();
                    if (prefix.IsFailed)
                        return prefix.ToResult().LogIfFailed();
                    if (!prefix.Value)
                        return Result
                            .Fail("Resume prefix does not match the source for '{TargetPath}'", targetPath)
                            .LogError();

                    if (targetLength > currentOffset)
                    {
                        currentOffset = targetLength;
                        command.Progress(
                            new MoveFileTransferProgressDTO
                            {
                                Transferred = currentOffset,
                                DataTotal = dataTotal,
                                FileTransferSpeed = 0,
                            }
                        );
                    }
                }

                var stopwatch = Stopwatch.StartNew();
                var previousDataTransferred = 0L;
                while (true)
                {
                    var readResult = await Result.Try(async Task<int> () =>
                        await readStream.ReadAsync(buffer, 0, BUFFER_SIZE, cancellationToken)
                    );

                    if (readResult.IsCancelled || cancellationToken.IsCancellationRequested)
                    {
                        _log.Here()
                            .Warning(
                                "User cancellation requested during file move from {SourcePath} to {TargetPath}",
                                sourcePath,
                                targetPath
                            );
                        return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommandHandler));
                    }

                    if (readResult.IsFailed)
                        return readResult.ToResult().LogError();

                    var bytesRead = readResult.Value;
                    if (bytesRead == 0)
                        break;
                    if (bytesRead > dataTotal - currentOffset)
                        return CreateByteCountMismatchFailure(
                            dataTotal,
                            currentOffset + bytesRead,
                            sourcePath,
                            targetPath
                        );

                    var writeResult = await Result.Try(async Task () =>
                    {
                        await writeStream.WriteAsync(buffer, 0, bytesRead, cancellationToken);
                        // A completed write may still be buffered. Finish it before publishing a resumable offset.
                        await writeStream.FlushAsync(CancellationToken.None);
                    });

                    if (writeResult.IsFailed)
                    {
                        if (writeResult.IsCancelled || cancellationToken.IsCancellationRequested)
                            return ResultExtensions
                                .TaskIsCancelled(nameof(MoveFileWithResumeCommandHandler))
                                .LogWarning();
                        return writeResult.LogError();
                    }

                    // Checkpoint a completed write before honoring cancellation that raced its return.
                    currentOffset += bytesRead;
                    previousDataTransferred += bytesRead;

                    command.Progress(
                        new MoveFileTransferProgressDTO
                        {
                            Transferred = currentOffset,
                            DataTotal = dataTotal,
                            FileTransferSpeed = DataFormat.GetTransferSpeed(
                                previousDataTransferred,
                                stopwatch.Elapsed.TotalSeconds
                            ),
                        }
                    );
                    if (cancellationToken.IsCancellationRequested)
                        return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommandHandler)).LogWarning();
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommandHandler));

        if (currentOffset != dataTotal)
            return CreateByteCountMismatchFailure(dataTotal, currentOffset, sourcePath, targetPath);

        // Check the actual paths after flushing and closing, not just the number of bytes written.
        var lengths = Result.Try(() =>
            (
                Source: _file.FileSystem.FileInfo.New(sourcePath).Length,
                Target: _file.FileSystem.FileInfo.New(targetPath).Length
            )
        );
        if (lengths.IsFailed)
            return lengths.ToResult().LogIfFailed();
        if (lengths.Value.Source != dataTotal)
            return CreateByteCountMismatchFailure(dataTotal, lengths.Value.Source, sourcePath, targetPath);
        if (lengths.Value.Target != dataTotal)
            return CreateByteCountMismatchFailure(dataTotal, lengths.Value.Target, sourcePath, targetPath);
        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(MoveFileWithResumeCommandHandler));

        return Result.Ok();
    }

    internal static bool PathsMatch(IPath path, string sourcePath, string targetPath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var source = path.GetFullPath(sourcePath);
        var target = path.GetFullPath(targetPath);
        if (string.Equals(source, target, comparison))
            return true;
        if (!string.Equals(path.GetFileName(source), path.GetFileName(target), comparison))
            return false;

        // A linked category root can make two different paths refer to the same entry. Unlinking either loses both.
        return string.Equals(ResolveParents(source), ResolveParents(target), comparison);

        string ResolveParents(string file)
        {
            var parent = path.FileSystem.DirectoryInfo.New(path.GetDirectoryName(file)!);
            while (parent is not null)
            {
                if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    var resolved = parent.ResolveLinkTarget(true)
                        ?? throw new IOException($"Cannot resolve '{parent.FullName}'");
                    file = path.GetFullPath(
                        path.Combine(resolved.FullName, path.GetRelativePath(parent.FullName, file))
                    );
                    parent = path.FileSystem.DirectoryInfo.New(resolved.FullName);
                }
                parent = parent.Parent;
            }
            return file;
        }
    }

    private static Result CreateByteCountMismatchFailure(
        long expectedBytes,
        long transferredBytes,
        string sourcePath,
        string targetPath
    ) =>
        Result
            .Fail(
                "Move ended with a byte count mismatch. Expected {ExpectedBytes} bytes but transferred {TransferredBytes} bytes from '{SourcePath}' to '{TargetPath}'",
                expectedBytes,
                transferredBytes,
                sourcePath,
                targetPath
            )
            .LogError();
}
