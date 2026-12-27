namespace Reaparr.Application;

public record EnsureDownloadDirectoryCommand(string Directory, long FileSize) : ICommand<Result>
{
    // Portable task paths can represent Windows volumes that would be relative names on a Unix host.
    internal static bool IsValidRoot(string path, bool isWindows) =>
        path.IsValidDownloadRoot() && (isWindows || path.StartsWith('/'));
}

public class EnsureDownloadDirectoryCommandValidator : AbstractValidator<EnsureDownloadDirectoryCommand>
{
    public EnsureDownloadDirectoryCommandValidator()
    {
        RuleFor(x => x.Directory).NotEmpty().WithMessage("Directory cannot be empty.");
        RuleFor(x => x.FileSize).GreaterThanOrEqualTo(0).WithMessage("File size cannot be negative.");
    }
}

/// <summary>
/// The download directory cannot be created because the application user lacks filesystem
/// permissions. Automatic retries cannot succeed; the user must fix the directory permissions
/// and restart the download manually.
/// </summary>
internal sealed class DownloadDirectoryAccessDeniedError : Error
{
    public DownloadDirectoryAccessDeniedError(string directory)
        : base(
            $"The download directory '{directory}' is not writable by the application. Check the directory permissions and resume the download."
        ) { }

    internal static bool IsAccessDenied(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is UnauthorizedAccessException)
                return true;
            if (current is AggregateException aggregate && aggregate.InnerExceptions.Any(IsAccessDenied))
                return true;
        }

        return false;
    }

    internal static bool IsAccessDenied(Result result) =>
        result.Errors.Any(error => error is DownloadDirectoryAccessDeniedError)
        || (
            result.HasError<ExceptionalError>(out var exceptionalErrors)
            && exceptionalErrors.Any(error => IsAccessDenied(error.Exception))
        );
}

/// <summary>
/// The download directory is not a valid path (for example an empty or malformed drive/UNC root),
/// so its capacity can never be determined and it can never be used. This is a permanent
/// configuration error that automatic retries cannot fix.
/// </summary>
internal sealed class DownloadDirectoryInvalidPathError : Error
{
    public DownloadDirectoryInvalidPathError(string directory)
        : base(
            $"The download directory '{directory}' is not a valid path. Correct the download directory and resume the download."
        ) { }
}

/// <summary>
/// The download directory could not be prepared for the download due to a transient storage
/// condition (creation failure, capacity query failure, or insufficient free space). The
/// underlying cause is preserved in <see cref="Error.Reasons"/> for diagnosis.
/// </summary>
internal sealed class DownloadDirectoryStorageError : Error
{
    public DownloadDirectoryStorageError(string directory, IError cause)
        : base($"The download directory '{directory}' could not be prepared. {cause.Message}", cause) { }
}

public class EnsureDownloadDirectoryCommandHandler : ICommandHandler<EnsureDownloadDirectoryCommand, Result>
{
    private readonly IPath _path;
    private readonly IDirectory _directory;

    private readonly IAppBuildInfo _appBuildInfo;
    private readonly IDiskProvider _diskProvider;

    public EnsureDownloadDirectoryCommandHandler(
        IPath path,
        IDirectory directory,
        IAppBuildInfo appBuildInfo,
        IDiskProvider diskProvider
    )
    {
        _path = path;
        _directory = directory;
        _appBuildInfo = appBuildInfo;
        _diskProvider = diskProvider;
    }

    public Task<Result> ExecuteAsync(EnsureDownloadDirectoryCommand command, CancellationToken cancellationToken)
    {
        var directory = command.Directory;
        var fileSize = command.FileSize;

        if (!EnsureDownloadDirectoryCommand.IsValidRoot(directory, _appBuildInfo.IsWindows))
            return Task.FromResult(Result.Fail(new DownloadDirectoryInvalidPathError(directory)).LogError());

        var createDirectoryResult = Result.Try(() => _directory.CreateDirectory(directory));
        if (createDirectoryResult.IsFailed)
        {
            if (createDirectoryResult.HasException<UnauthorizedAccessException>())
                return Task.FromResult(Result.Fail(new DownloadDirectoryAccessDeniedError(directory)).LogError());

            if (
                createDirectoryResult.HasException<ArgumentException>()
                || createDirectoryResult.HasException<NotSupportedException>()
                || createDirectoryResult.HasException<PathTooLongException>()
            )
                return Task.FromResult(Result.Fail(new DownloadDirectoryInvalidPathError(directory)).LogError());

            return Task.FromResult(
                Result.Fail(new DownloadDirectoryStorageError(directory, createDirectoryResult.Errors[0])).LogError()
            );
        }

        // Zero indicates an unknown or empty file size; directory creation still runs, but no space threshold applies.
        if (fileSize == 0)
            return Task.FromResult(Result.Ok());

        var availableSpace = _path.GetAvailableSpaceByDirectory(directory, _appBuildInfo, _diskProvider);
        if (availableSpace.IsFailed)
        {
            if (availableSpace.Errors.Any(error => error is InvalidCapacityPathError))
                return Task.FromResult(Result.Fail(new DownloadDirectoryInvalidPathError(directory)).LogError());

            if (availableSpace.HasException<UnauthorizedAccessException>())
                return Task.FromResult(Result.Fail(new DownloadDirectoryAccessDeniedError(directory)).LogError());

            return Task.FromResult(
                Result.Fail(new DownloadDirectoryStorageError(directory, availableSpace.Errors[0])).LogError()
            );
        }

        if (availableSpace.Value < fileSize)
            return Task.FromResult(
                Result
                    .Fail(
                        new DownloadDirectoryStorageError(
                            directory,
                            new Error($"There is not enough space available in root directory {directory}")
                        )
                    )
                    .LogError()
            );

        return Task.FromResult(Result.Ok());
    }
}
