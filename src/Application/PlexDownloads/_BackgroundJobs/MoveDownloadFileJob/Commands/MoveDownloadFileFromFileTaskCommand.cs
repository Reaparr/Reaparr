using System.Reactive.Subjects;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;

namespace Reaparr.Application;

public readonly record struct MovedDownloadFile(string FilePath, long FinalBytes);

public record MoveDownloadFileFromFileTaskCommand(
    DownloadTaskKey Key,
    Subject<IDownloadFileTransferProgress>? MoveDownloadFileProgress = null
) : ICommand<Result<MovedDownloadFile>>
{
    internal DownloadStatus? ExpectedStatus { get; init; }
    internal long? ResumeRevision { get; init; }
}

public class MoveDownloadFileFromFileTaskCommandValidator : AbstractValidator<MoveDownloadFileFromFileTaskCommand>
{
    public MoveDownloadFileFromFileTaskCommandValidator()
    {
        RuleFor(x => x.Key).NotNull().DependentRules(() => RuleFor(x => x.Key.Id).NotEqual(Guid.Empty));
    }
}

public class MoveDownloadFileFromFileTaskCommandHandler
    : ICommandHandler<MoveDownloadFileFromFileTaskCommand, Result<MovedDownloadFile>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IEventPublisher _eventPublisher;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IReaparrDbContext _dbContext;
    private readonly ITelemetry _telemetry;

    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IFile _file;
    private readonly IDirectory _directory;
    private readonly IPath _path;
    private readonly IDownloadManagerSettings _downloadManagerSettings;
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly DownloadOutputPaths _outputs;

    public MoveDownloadFileFromFileTaskCommandHandler(
        ILogger log,
        ICommandExecutor commandExecutor,
        IEventPublisher eventPublisher,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IReaparrDbContext dbContext,
        IReaparrDbContextFactory dbContextFactory,
        IFile file,
        IDirectory directory,
        IPath path,
        IDownloadManagerSettings downloadManagerSettings,
        IHostApplicationLifetime appLifetime,
        ITelemetry telemetry,
        DownloadOutputPaths outputs
    )
    {
        _log = log.ForContext<MoveDownloadFileFromFileTaskCommandHandler>();
        _commandExecutor = commandExecutor;
        _eventPublisher = eventPublisher;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
        _file = file;
        _directory = directory;
        _path = path;
        _downloadManagerSettings = downloadManagerSettings;
        _appLifetime = appLifetime;
        _telemetry = telemetry;
        _outputs = outputs;
    }

    public async Task<Result<MovedDownloadFile>> ExecuteAsync(
        MoveDownloadFileFromFileTaskCommand command,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await MoveAsync(command, cancellationToken);
        }
        finally
        {
            command.MoveDownloadFileProgress?.OnCompleted();
        }
    }

    private async Task<Result<MovedDownloadFile>> MoveAsync(
        MoveDownloadFileFromFileTaskCommand command,
        CancellationToken cancellationToken
    )
    {
        var key = command.Key;
        var moveDownloadFileProgress = command.MoveDownloadFileProgress;

        var downloadTask = await _dbContext.GetDownloadTaskFileAsync(command.Key, cancellationToken);
        if (downloadTask == null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.Key.Id).LogError();

        // Resolve paths
        var downloadFilePath = downloadTask.DownloadFilePath;
        var destinationPath = downloadTask.DestinationFilePath;
        var keepInDownloads = ShouldKeepInDownloads(downloadTask);
        try
        {
            var interrupted =
                downloadTask.DownloadStatus
                is DownloadStatus.MovePaused
                    or DownloadStatus.AutoMovePaused
                    or DownloadStatus.MoveError;
            var firstCopy = downloadTask.DirectoryMeta.MoveDestinationWasAbsent;
            var directory = downloadTask.DestinationDirectory;
            var replacementPath =
                (keepInDownloads && !interrupted && !firstCopy) || string.IsNullOrEmpty(directory)
                    ? null
                    : DownloadOutputPaths.GetMoveStagingPath(directory, key.Id, overwrite: true);
            // Reserve before probing: another writer's output is not evidence that this move finished.
            using var reservation = await _outputs.TryReserveMoveAsync(
                _dbContext,
                downloadTask,
                replacementPath,
                cancellationToken
            );
            // Stop or a newer pause may have won between job admission and ownership of the paths.
            if (
                command.ExpectedStatus is { } expected
                && (
                    await _dbContext.GetDownloadStatusAsync(key) != expected
                    || (
                        command.ResumeRevision is { } revision
                        && _downloadTaskUpdateDispatcher.GetLifecycleRevision(key.Id) != revision
                    )
                )
            )
                return ResultExtensions
                    .TaskIsCancelled(nameof(MoveDownloadFileFromFileTaskCommandHandler))
                    .LogWarning();
            if (reservation is null)
                return await ErrorDownloadTask(
                    key,
                    Result.Fail("Another operation owns a source or output file for move {DownloadTaskId}", key.Id)
                );
            var stagingPath = replacementPath is null
                ? null
                : DownloadOutputPaths.GetMoveStagingPath(directory, key.Id, overwrite: false);
            var staged = stagingPath is not null && _file.Exists(stagingPath);
            var overwrite = false;
            if (
                !keepInDownloads
                && !staged
                && !firstCopy
                && replacementPath is not null
                && _file.Exists(replacementPath)
            )
            {
                stagingPath = replacementPath;
                staged = overwrite = true;
            }
            using var moveActivity = _telemetry.StartMoveDownloadFile(
                downloadTask,
                downloadFilePath,
                destinationPath,
                keepInDownloads,
                GetRetentionReason(downloadTask, keepInDownloads)
            );

            _log.Here().Debug("Starting file move process for {DownloadFilePath}", downloadFilePath);

            var isResumingMove = interrupted && downloadTask.CurrentFileTransferBytesOffset != 0;
            if (staged && isResumingMove)
                return await ErrorDownloadTask(
                    key,
                    Result.Fail("Cannot resume a direct move while a staging file exists at '{Path}'", stagingPath!)
                );

            if (string.IsNullOrWhiteSpace(downloadFilePath) || !_file.Exists(downloadFilePath))
            {
                _log.Here()
                    .Debug(
                        "Source file not found at expected path for {DownloadTaskId}, checking fallback locations",
                        key.Id
                    );

                string? movedInDownloadsPath = null;
                if (!string.IsNullOrWhiteSpace(downloadFilePath))
                    movedInDownloadsPath = downloadFilePath.RemoveReapTempSuffix();

                var destinationExists = !string.IsNullOrWhiteSpace(destinationPath) && _file.Exists(destinationPath);
                var movedInDownloadsExists =
                    !string.IsNullOrWhiteSpace(movedInDownloadsPath) && _file.Exists(movedInDownloadsPath);

                // A recovered rename can already be the destination, even when the configured roots differ by a dot segment.
                if (
                    movedInDownloadsExists
                    && (
                        keepInDownloads
                        || (destinationExists && _outputs.PathsMatch(movedInDownloadsPath!, destinationPath))
                    )
                )
                {
                    var movedInDownloadsSizeResult = GetFileLength(movedInDownloadsPath!);
                    if (movedInDownloadsSizeResult.IsFailed)
                        return await ErrorDownloadTask(key, movedInDownloadsSizeResult.ToResult());

                    if (movedInDownloadsSizeResult.Value != downloadTask.DataTotal)
                    {
                        var result = Result.Fail(
                            "Renamed download file has an unexpected size. Expected {ExpectedBytes} bytes but found {ActualBytes} bytes at '{Path}'",
                            downloadTask.DataTotal,
                            movedInDownloadsSizeResult.Value,
                            movedInDownloadsPath!
                        );
                        return await ErrorDownloadTask(key, result);
                    }

                    if (keepInDownloads && staged)
                        _file.Delete(stagingPath!);

                    _log.Here()
                        .Warning(
                            "Source file was missing for {DownloadTaskId}, but the renamed file is already at its final location. Treating move as finished",
                            key.Id
                        );

                    return await PersistFinishedMoveAsync(movedInDownloadsPath!, movedInDownloadsSizeResult.Value);
                }

                if (movedInDownloadsExists)
                {
                    // The .reaptemp rename already happened but the file was not moved to the destination yet.
                    // Resume the move using the renamed file as the source.
                    _log.Here()
                        .Warning(
                            "Source .reaptemp file was missing for {DownloadTaskId} but renamed file exists in downloads. Resuming move to destination",
                            key.Id
                        );
                    downloadFilePath = movedInDownloadsPath!;
                    _telemetry.SetMoveDownloadFileSourcePath(moveActivity, downloadFilePath);
                }
                else if (!keepInDownloads && destinationExists && !staged)
                {
                    var destinationSizeResult = GetFileLength(destinationPath);
                    if (destinationSizeResult.IsFailed)
                        return await ErrorDownloadTask(key, destinationSizeResult.ToResult());

                    if (destinationSizeResult.Value != downloadTask.DataTotal)
                    {
                        var result = Result.Fail(
                            "Existing destination file has an unexpected size. Expected {ExpectedBytes} bytes but found {ActualBytes} bytes at '{Path}'",
                            downloadTask.DataTotal,
                            destinationSizeResult.Value,
                            destinationPath
                        );
                        return await ErrorDownloadTask(key, result);
                    }

                    _log.Here()
                        .Warning(
                            "Source file was missing for {DownloadTaskId}, but a completed file already exists at destination. Treating move as finished",
                            key.Id
                        );

                    return await PersistFinishedMoveAsync(destinationPath, destinationSizeResult.Value);
                }
                else
                {
                    var result = Result
                        .Fail("Source file does not exist and cannot be moved: {DownloadFilePath}", downloadFilePath)
                        .LogError();
                    return await ErrorDownloadTask(key, result);
                }
            }
            else if (!keepInDownloads)
            {
                var plain = downloadFilePath.RemoveReapTempSuffix();
                if (_file.Exists(plain) && !_outputs.PathsMatch(plain, destinationPath))
                    return await ErrorDownloadTask(
                        key,
                        Result.Fail(
                            "Both temporary and renamed download sources exist for '{Path}'; refusing to move either",
                            downloadFilePath
                        )
                    );
            }

            var destinationDirectoryPath = _path.GetDirectoryName(destinationPath);

            _log.Here()
                .Debug(
                    "Move strategy for {DownloadTaskId}: KeepInDownloads={KeepInDownloads}, Source={SourcePath}, Destination={DestinationPath}",
                    key.Id,
                    keepInDownloads,
                    downloadFilePath,
                    destinationPath
                );

            if (keepInDownloads)
            {
                // Rename it to remove .reapTemp suffix if present
                var targetInDownloads = downloadFilePath.RemoveReapTempSuffix();
                _log.Here()
                    .Debug(
                        "Renaming to remove .reaptemp suffix in downloads folder for {DownloadTaskId}: {TargetPath}",
                        key.Id,
                        targetInDownloads
                    );

                var sourceBytes = _file.FileSystem.FileInfo.New(downloadFilePath).Length;
                if (sourceBytes != downloadTask.DataTotal)
                    return await ErrorDownloadTask(
                        key,
                        Result.Fail(
                            "Download file has an unexpected size. Expected {ExpectedBytes} bytes but found {ActualBytes} bytes at '{Path}'",
                            downloadTask.DataTotal,
                            sourceBytes,
                            downloadFilePath
                        )
                    );

                _file.Move(downloadFilePath, targetInDownloads, overwrite: true);
                var finalBytes = _file.FileSystem.FileInfo.New(targetInDownloads).Length;
                // Retention can change while a first copy is paused. Only discard it after the rename succeeds.
                if (staged)
                    _file.Delete(stagingPath!);

                _log.Here()
                    .Debug(
                        "Keep-in-downloads rename succeeded for {DownloadTaskId}: {TargetPath}",
                        key.Id,
                        targetInDownloads
                    );
                return await PersistFinishedMoveAsync(targetInDownloads, finalBytes);
            }

            // Ensure destination directory exists
            var directoryPathResult = Result.Try(() => _path.GetDirectoryName(destinationPath));
            if (directoryPathResult.IsFailed)
                return await ErrorDownloadTask(key, directoryPathResult.ToResult());

            if (string.IsNullOrEmpty(directoryPathResult.Value))
                return await ErrorDownloadTask(key, Result.Fail("Could not determine the directory name of path"));

            // Ensure the destination directory exists only when we are actually moving
            _log.Here()
                .Debug(
                    "Ensuring destination directory exists for {DownloadTaskId}: {DestinationDirectory}",
                    key.Id,
                    destinationDirectoryPath
                );
            var createDirectoryResult = Result
                .Try(() => _directory.CreateDirectory(destinationDirectoryPath!))
                .ToResult();
            if (createDirectoryResult.IsFailed)
                return await ErrorDownloadTask(key, createDirectoryResult);

            var destinationAlreadyExists = _file.Exists(destinationPath);
            long startingOffset;
            if (staged)
            {
                if (!overwrite && destinationAlreadyExists)
                    return await ErrorDownloadTask(
                        key,
                        Result.Fail("A file appeared at the move destination: {Path}", destinationPath)
                    );

                // The last durable progress tick can lag the copy. The copy handler verifies every staged byte.
                var length = GetFileLength(stagingPath!);
                if (length.IsFailed)
                    return await ErrorDownloadTask(key, length.ToResult());
                // Older workers resume directly into the published destination. Never expose staged bytes as its offset.
                downloadTask.CurrentFileTransferBytesOffset = 0;
                startingOffset = length.Value;
            }
            else if (isResumingMove)
            {
                stagingPath = null;
                if (!destinationAlreadyExists)
                {
                    var result = Result.Fail(
                        "Paused move cannot resume because destination '{Path}' is missing for stored offset {ExpectedBytes}",
                        destinationPath,
                        downloadTask.CurrentFileTransferBytesOffset
                    );
                    return await ErrorDownloadTask(key, result);
                }

                var length = GetFileLength(destinationPath);
                if (length.IsFailed)
                    return await ErrorDownloadTask(key, length.ToResult());

                // Progress is persisted periodically. Only the copy handler can verify bytes beyond the checkpoint.
                startingOffset = downloadTask.CurrentFileTransferBytesOffset;
                if (startingOffset < 0 || length.Value < startingOffset || length.Value > downloadTask.DataTotal)
                {
                    var result = Result.Fail(
                        "Paused move cannot resume because destination length {ActualBytes} is outside the range from stored offset {ExpectedBytes} to total {TotalBytes} at '{Path}'",
                        length.Value,
                        downloadTask.CurrentFileTransferBytesOffset,
                        downloadTask.DataTotal,
                        destinationPath
                    );
                    return await ErrorDownloadTask(key, result);
                }
            }
            else if (destinationAlreadyExists && firstCopy)
            {
                // The rename may have completed before even the first progress tick. Verify without writing.
                stagingPath = null;
                startingOffset = downloadTask.DataTotal;
            }
            else
            {
                if (destinationAlreadyExists)
                {
                    overwrite = true;
                    stagingPath = replacementPath;
                }
                else if (!firstCopy)
                {
                    // A failed Delete may remove the stage but leave the source. Remember the decision independently.
                    downloadTask.DirectoryMeta.MoveDestinationWasAbsent = true;
                    if (await _dbContext.UpdateDownloadTaskDirectoryAsync(downloadTask, CancellationToken.None) == 0)
                        return ResultExtensions
                            .TaskIsCancelled(nameof(MoveDownloadFileFromFileTaskCommand))
                            .LogWarning();
                }
                startingOffset = downloadTask.CurrentFileTransferBytesOffset = 0;
                downloadTask.FileDataTransferred = 0;
            }

            // Update status before moving
            await _dbContext.CreateDownloadClientLog(
                key,
                NotificationLevel.Information,
                DownloadStatus.Moving,
                $"Preparing to move download file from '{downloadFilePath}' to '{destinationPath}'"
            );
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(key, DownloadStatus.Moving, cancellationToken);

            _log.Here()
                .Debug(
                    "Starting move for {DownloadTaskId}: {SourcePath} -> {DestinationPath} (offset: {Offset} bytes)",
                    key.Id,
                    downloadFilePath,
                    destinationPath,
                    startingOffset
                );
            var moveResult = await MoveWithResumeAsync(
                downloadTask,
                downloadFilePath,
                destinationPath,
                stagingPath,
                overwrite,
                startingOffset,
                key,
                cancellationToken
            );
            if (moveResult.IsCancelled)
            {
                _log.Here().Warning("Move was cancelled for file task {FileTaskId}", key.Id);

                await PersistInterruptedMoveAsync();

                return moveResult.LogWarning();
            }

            if (moveResult.IsFailed)
            {
                // After publication the destination, not staging, backs the full checkpoint, even on a full-prefix retry.
                var published = moveResult.HasError<MoveSourceDeletionError>();
                if (published)
                    downloadTask.CurrentFileTransferBytesOffset = downloadTask.FileDataTransferred =
                        downloadTask.DataTotal;
                if (published || downloadTask.FileDataTransferred > startingOffset)
                {
                    downloadTask.FileTransferSpeed = 0;
                    downloadTask.TimeRemaining = 0;
                    await _dbContext.UpdateDownloadFileTransferProgress(
                        key,
                        downloadTask.ToFileTransferProgress(),
                        CancellationToken.None
                    );
                }
                return await ErrorDownloadTask(key, moveResult);
            }

            _log.Here().Debug("Resumable move completed successfully for {DownloadTaskId}", key.Id);
            var finalLength = _file.FileSystem.FileInfo.New(destinationPath).Length;

            return await PersistFinishedMoveAsync(destinationPath, finalLength);
        }
        catch (OperationCanceledException)
        {
            _log.Here().Warning("The file move operation was cancelled for file task {FileTaskId}", key.Id);

            await PersistInterruptedMoveAsync();

            return ResultExtensions.TaskIsCancelled(nameof(MoveDownloadFileFromFileTaskCommandHandler)).LogWarning();
        }
        catch (Exception ex)
        {
            _log.Here().Error(ex, "An error occurred while moving file for file task {FileTaskId}", key.Id);
            return await ErrorDownloadTask(key, Result.Fail(new ExceptionalError(ex)));
        }

        async Task<Result<MovedDownloadFile>> PersistFinishedMoveAsync(string path, long finalBytes)
        {
            // The file is already published. A late cancellation must not leave it resumable.
            downloadTask.CurrentFileTransferBytesOffset = downloadTask.DataTotal;
            downloadTask.FileDataTransferred = downloadTask.DataTotal;
            downloadTask.FileTransferSpeed = 0;
            downloadTask.TimeRemaining = 0;
            var progress = downloadTask.ToFileTransferProgress();
            await _dbContext.UpdateDownloadFileTransferProgress(key, progress, CancellationToken.None);
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                key,
                DownloadStatus.MoveFinished,
                CancellationToken.None
            );
            // Dispatch can log a failed write without throwing. Only a committed move can be completed by the job.
            var status = await _dbContext.GetDownloadStatusAsync(key);
            if (status != DownloadStatus.MoveFinished)
            {
                if (
                    status
                    is null
                        or DownloadStatus.Stopped
                        or DownloadStatus.Deleted
                        or DownloadStatus.Completed
                        or DownloadStatus.MovePaused
                        or DownloadStatus.AutoMovePaused
                )
                    return ResultExtensions.TaskIsCancelled(nameof(MoveDownloadFileFromFileTaskCommandHandler));

                var failure = Result.Fail("Could not persist MoveFinished for download task {DownloadTaskId}", key.Id);
                return status == DownloadStatus.Moving ? await ErrorDownloadTask(key, failure) : failure;
            }
            moveDownloadFileProgress?.OnNext(progress);
            _log.Here().Debug("Move finished for {DownloadTaskId}: {DestinationPath}", key.Id, path);
            return new MovedDownloadFile(path, finalBytes);
        }

        async Task PersistInterruptedMoveAsync()
        {
            // Shutdown interrupts running moves before it snapshots the remaining Quartz jobs.
            var status = _appLifetime.ApplicationStopping.IsCancellationRequested
                ? DownloadStatus.AutoMovePaused
                : DownloadStatus.MovePaused;
            downloadTask.FileTransferSpeed = 0;
            downloadTask.TimeRemaining = 0;
            var progress = downloadTask.ToFileTransferProgress();
            await _dbContext.UpdateDownloadFileTransferProgress(key, progress, CancellationToken.None);
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(key, status, CancellationToken.None);
            moveDownloadFileProgress?.OnNext(progress);
        }
    }

    private async Task<Result> MoveWithResumeAsync(
        DownloadTaskFileBase downloadTask,
        string sourcePath,
        string targetPath,
        string? stagingPath,
        bool overwrite,
        long startingOffset,
        DownloadTaskKey key,
        CancellationToken cancellationToken
    )
    {
        var progressChannel = Channel.CreateBounded<IDownloadFileTransferProgress>(
            new BoundedChannelOptions(1)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.DropOldest,
            }
        );

        var consumerTask = Task.Run(
            async () =>
            {
                await foreach (var dto in progressChannel.Reader.ReadAllAsync(cancellationToken))
                {
                    try
                    {
                        using var contextProgress = await _dbContextFactory.CreateAsync();
                        await contextProgress.UpdateDownloadFileTransferProgress(
                            key,
                            dto,
                            cancellationToken: cancellationToken
                        );
                        _downloadTaskUpdateDispatcher.NotifyFileTransferProgress(key);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _log.Here().Error(ex, "Error while processing file transfer progress for {FileTaskId}", key.Id);
                    }
                }
            },
            CancellationToken.None
        );

        var stopwatch = Stopwatch.StartNew();

        void SendProgress(MoveFileTransferProgressDTO progress)
        {
            downloadTask.CurrentFileTransferBytesOffset = stagingPath is null ? progress.Transferred : 0;
            downloadTask.FileDataTransferred = progress.Transferred;
            downloadTask.FileTransferSpeed = progress.FileTransferSpeed;
            downloadTask.TimeRemaining = DataFormat.GetTimeRemaining(
                Math.Max(0, downloadTask.DataTotal - progress.Transferred),
                progress.FileTransferSpeed
            );
            var rawPercent =
                downloadTask.DataTotal > 0 ? (decimal)progress.Transferred / downloadTask.DataTotal * 100m : 0m;
            downloadTask.Percentage = Math.Clamp(rawPercent, 0m, 100m);

            if (stopwatch.ElapsedMilliseconds > 1000)
            {
                // ReSharper disable once TemplateIsNotCompileTimeConstantProblem
                _log.Here().Debug(downloadTask.ToString());
                var fileTransferProgress = downloadTask.ToFileTransferProgress();
                progressChannel.Writer.TryWrite(fileTransferProgress);
                stopwatch.Restart();
            }
        }

        try
        {
            var result = await _commandExecutor.Send(
                new MoveFileWithResumeCommand
                {
                    SourcePath = sourcePath,
                    TargetPath = targetPath,
                    StagingPath = stagingPath,
                    Overwrite = overwrite,
                    VerifyOnly = startingOffset == downloadTask.DataTotal,
                    Progress = SendProgress,
                    CurrentOffset = startingOffset,
                    DataTotal = downloadTask.DataTotal,
                },
                cancellationToken
            );

            return result;
        }
        finally
        {
            progressChannel.Writer.TryComplete();

            try
            {
                await consumerTask;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Ignore cancellation during progress channel completion.
            }
        }
    }

    private TelemetryRetentionReason GetRetentionReason(DownloadTaskFileBase downloadTask, bool keepInDownloads)
    {
        if (!keepInDownloads)
            return TelemetryRetentionReason.Destination;
        if (downloadTask.DirectoryMeta.KeepCompletedInDownloadFolder)
            return TelemetryRetentionReason.TaskSetting;
        if (_downloadManagerSettings.KeepCompletedInDownloadFolder)
            return TelemetryRetentionReason.GlobalSetting;
        if (downloadTask.DownloadFilePath.RemoveReapTempSuffix() == downloadTask.DestinationFilePath)
            return TelemetryRetentionReason.SamePath;
        if (string.IsNullOrWhiteSpace(downloadTask.DestinationFilePath))
            return TelemetryRetentionReason.MissingDestination;
        return TelemetryRetentionReason.Destination;
    }

    private async Task<Result> ErrorDownloadTask(DownloadTaskKey key, Result result)
    {
        await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(key, DownloadStatus.MoveError, result);

        await _eventPublisher.PublishAsync(new SendNotificationResult(result), CancellationToken.None);

        return result.LogError();
    }

    private Result<long> GetFileLength(string path) => Result.Try(() => _file.FileSystem.FileInfo.New(path).Length);

    private bool ShouldKeepInDownloads(DownloadTaskFileBase downloadTask) =>
        downloadTask.DirectoryMeta.KeepCompletedInDownloadFolder
        || _downloadManagerSettings.KeepCompletedInDownloadFolder
        || downloadTask.DownloadFilePath.RemoveReapTempSuffix() == downloadTask.DestinationFilePath
        || string.IsNullOrWhiteSpace(downloadTask.DestinationFilePath);
}
