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
    internal bool DeferFailureNotification { get; init; }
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

        async Task<Result> ErrorDownloadTask(DownloadTaskKey task, Result result)
        {
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                task,
                DownloadStatus.MoveError,
                result,
                CancellationToken.None
            );
            if (!command.DeferFailureNotification)
                await _eventPublisher.PublishAsync(
                    new SendNotificationResult(result)
                    {
                        DownloadTask = task,
                        FailureStatus = DownloadStatus.MoveError,
                    },
                    CancellationToken.None
                );
            return result.LogError();
        }

        var downloadTask = await _dbContext.GetDownloadTaskFileAsync(command.Key, cancellationToken);
        if (downloadTask == null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), command.Key.Id).LogError();

        var expectedStatus = downloadTask.DownloadStatus;
        if (
            (command.ExpectedStatus is { } scheduled && scheduled != expectedStatus)
            || downloadTask.DownloadTaskPhase != DownloadTaskPhase.FileTransfer
            || expectedStatus == DownloadStatus.Moving
        )
            return Superseded();

        var revision = command.ResumeRevision ?? _downloadTaskUpdateDispatcher.GetLifecycleRevision(key.Id);
        var ownsPaths = false;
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
                cancellationToken,
                keepInDownloads
            );
            if (!await IsCurrentAsync())
                return Superseded();
            if (reservation is null)
                return await ErrorDownloadTask(
                    Result.Fail("Another operation owns a source or output file for move {DownloadTaskId}", key.Id)
                );
            ownsPaths = true;
            var stagingPath = replacementPath is null
                ? null
                : DownloadOutputPaths.GetMoveStagingPath(directory, key.Id, overwrite: false);
            var staged = stagingPath is not null && _file.Exists(stagingPath);
            var overwrite = false;
            if (!staged && !firstCopy && replacementPath is not null && _file.Exists(replacementPath))
            {
                stagingPath = replacementPath;
                staged = overwrite = true;
            }
            using var moveActivity = _telemetry.StartMoveDownloadFile(
                downloadTask,
                keepInDownloads,
                GetRetentionReason(downloadTask, keepInDownloads)
            );

            _log.Here().Debug("Starting file move process for {DownloadFilePath}", downloadFilePath);

            var isResumingMove = interrupted && downloadTask.CurrentFileTransferBytesOffset != 0;
            if (staged && isResumingMove)
                return await ErrorDownloadTask(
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
                        return await ErrorDownloadTask(movedInDownloadsSizeResult.ToResult());

                    if (movedInDownloadsSizeResult.Value != downloadTask.DataTotal)
                    {
                        var result = Result.Fail(
                            "Renamed download file has an unexpected size. Expected {ExpectedBytes} bytes but found {ActualBytes} bytes at '{Path}'",
                            downloadTask.DataTotal,
                            movedInDownloadsSizeResult.Value,
                            movedInDownloadsPath!
                        );
                        return await ErrorDownloadTask(result);
                    }

                    if (keepInDownloads && staged)
                    {
                        var claim = await ClaimMoveAsync();
                        if (claim.IsCancelledOrFailed)
                            return claim;
                        _file.Delete(stagingPath!);
                    }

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
                }
                else if (!keepInDownloads && destinationExists && !staged)
                {
                    var destinationSizeResult = GetFileLength(destinationPath);
                    if (destinationSizeResult.IsFailed)
                        return await ErrorDownloadTask(destinationSizeResult.ToResult());

                    if (destinationSizeResult.Value != downloadTask.DataTotal)
                    {
                        var result = Result.Fail(
                            "Existing destination file has an unexpected size. Expected {ExpectedBytes} bytes but found {ActualBytes} bytes at '{Path}'",
                            downloadTask.DataTotal,
                            destinationSizeResult.Value,
                            destinationPath
                        );
                        return await ErrorDownloadTask(result);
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
                    return await ErrorDownloadTask(result);
                }
            }
            else if (!keepInDownloads)
            {
                var plain = downloadFilePath.RemoveReapTempSuffix();
                if (_file.Exists(plain) && !_outputs.PathsMatch(plain, destinationPath))
                    return await ErrorDownloadTask(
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
                        Result.Fail(
                            "Download file has an unexpected size. Expected {ExpectedBytes} bytes but found {ActualBytes} bytes at '{Path}'",
                            downloadTask.DataTotal,
                            sourceBytes,
                            downloadFilePath
                        )
                    );

                var claim = await ClaimMoveAsync();
                if (claim.IsCancelledOrFailed)
                    return claim;
                _file.Move(downloadFilePath, targetInDownloads, overwrite: true);
                var finalBytes = _file.FileSystem.FileInfo.New(targetInDownloads).Length;
                // Retention can change while copying. Only discard the stage after the rename succeeds.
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
                return await ErrorDownloadTask(directoryPathResult.ToResult());

            if (string.IsNullOrEmpty(directoryPathResult.Value))
                return await ErrorDownloadTask(Result.Fail("Could not determine the directory name of path"));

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
                return await ErrorDownloadTask(createDirectoryResult);

            var destinationAlreadyExists = _file.Exists(destinationPath);
            long startingOffset;
            if (staged)
            {
                if (!overwrite && destinationAlreadyExists)
                    return await ErrorDownloadTask(
                        Result.Fail("A file appeared at the move destination: {Path}", destinationPath)
                    );

                // The last durable progress tick can lag the copy. The copy handler verifies every staged byte.
                var length = GetFileLength(stagingPath!);
                if (length.IsFailed)
                    return await ErrorDownloadTask(length.ToResult());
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
                    return await ErrorDownloadTask(result);
                }

                var length = GetFileLength(destinationPath);
                if (length.IsFailed)
                    return await ErrorDownloadTask(length.ToResult());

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
                    return await ErrorDownloadTask(result);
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

            await _dbContext.CreateDownloadClientLog(
                key,
                NotificationLevel.Information,
                DownloadStatus.Moving,
                $"Preparing to move download file from '{downloadFilePath}' to '{destinationPath}'"
            );
            var copyClaim = await ClaimMoveAsync();
            if (copyClaim.IsCancelledOrFailed)
                return copyClaim;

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
                    if (
                        await _dbContext.UpdateDownloadFileTransferProgress(
                            key,
                            downloadTask,
                            expectedStatus,
                            CancellationToken.None
                        ) == 0
                    )
                        return Superseded();
                }
                return await ErrorDownloadTask(moveResult);
            }

            _log.Here().Debug("Resumable move completed successfully for {DownloadTaskId}", key.Id);
            var finalLength = _file.FileSystem.FileInfo.New(destinationPath).Length;

            return await PersistFinishedMoveAsync(destinationPath, finalLength);
        }
        catch (OperationCanceledException)
        {
            _log.Here().Warning("The file move operation was cancelled for file task {FileTaskId}", key.Id);

            // Waiting for the downloader to release its writer does not give us a checkpoint to save.
            if (ownsPaths)
                await PersistInterruptedMoveAsync();

            return ResultExtensions.TaskIsCancelled(nameof(MoveDownloadFileFromFileTaskCommandHandler)).LogWarning();
        }
        catch (Exception ex)
        {
            _log.Here().Error(ex, "An error occurred while moving file for file task {FileTaskId}", key.Id);
            return await ErrorDownloadTask(Result.Fail(new ExceptionalError(ex)));
        }

        static Result Superseded() =>
            ResultExtensions.TaskIsCancelled(nameof(MoveDownloadFileFromFileTaskCommandHandler)).LogWarning();

        async Task<bool> IsCurrentAsync() =>
            await _dbContext.GetDownloadStatusAsync(key) == expectedStatus
            && _downloadTaskUpdateDispatcher.GetLifecycleRevision(key.Id) == revision;

        async Task<Result> ClaimMoveAsync()
        {
            var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                key,
                expectedStatus,
                revision,
                DownloadStatus.Moving,
                cancellationToken
            );
            if (committed)
            {
                expectedStatus = DownloadStatus.Moving;
                revision++;
            }
            if (outcome.IsFailed && !outcome.IsCancelled)
                return await ErrorDownloadTask(outcome);
            if (outcome.IsCancelled || (committed && cancellationToken.IsCancellationRequested))
            {
                await PersistInterruptedMoveAsync();
                return outcome.IsCancelled ? outcome.LogIfFailed() : Superseded();
            }
            return committed ? outcome : Superseded();
        }

        async Task<Result> ErrorDownloadTask(Result result)
        {
            var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                key,
                expectedStatus,
                revision,
                DownloadStatus.MoveError,
                CancellationToken.None,
                result
            );
            outcome.LogIfFailed();
            // A retry can legitimately fail again without changing an existing MoveError.
            if (!committed && outcome.IsSuccess && !await IsCurrentAsync())
                return Superseded();

            await _eventPublisher.PublishAsync(new SendNotificationResult(result), CancellationToken.None);
            return result.LogError();
        }

        async Task<Result<MovedDownloadFile>> PersistFinishedMoveAsync(string path, long finalBytes)
        {
            // The file is already published. A late cancellation must not leave it resumable.
            downloadTask.CurrentFileTransferBytesOffset = downloadTask.DataTotal;
            downloadTask.FileDataTransferred = downloadTask.DataTotal;
            downloadTask.FileTransferSpeed = 0;
            downloadTask.TimeRemaining = 0;
            var progress = downloadTask.ToFileTransferProgress();
            // A second manual pause advances LifecycleRevision without changing MovePaused.
            // Claim MoveFinished first so a stale recovery cannot overwrite offsets on a paused row.
            var progressStatus = expectedStatus;
            var claimedMoveFinishedFirst = false;
            if (expectedStatus == DownloadStatus.MovePaused)
            {
                var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    key,
                    expectedStatus,
                    revision,
                    DownloadStatus.MoveFinished,
                    CancellationToken.None
                );
                outcome.LogIfFailed();
                if (!committed)
                {
                    if (!await IsCurrentAsync())
                        return Superseded();
                    return await ErrorDownloadTask(
                        outcome.IsCancelledOrFailed
                            ? outcome
                            : Result.Fail("Could not persist MoveFinished for download task {DownloadTaskId}", key.Id)
                    );
                }
                expectedStatus = DownloadStatus.MoveFinished;
                revision++;
                progressStatus = DownloadStatus.MoveFinished;
                claimedMoveFinishedFirst = true;
            }
            if (
                await _dbContext.UpdateDownloadFileTransferProgress(
                    key,
                    progress,
                    progressStatus,
                    CancellationToken.None
                ) == 0
            )
                return Superseded();
            if (claimedMoveFinishedFirst)
                _downloadTaskUpdateDispatcher.NotifyFileTransferProgress(key);
            if (expectedStatus != DownloadStatus.MoveFinished)
            {
                var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                    key,
                    expectedStatus,
                    revision,
                    DownloadStatus.MoveFinished,
                    CancellationToken.None
                );
                outcome.LogIfFailed();
                if (!committed)
                {
                    if (!await IsCurrentAsync())
                        return Superseded();
                    return await ErrorDownloadTask(
                        outcome.IsCancelledOrFailed
                            ? outcome
                            : Result.Fail("Could not persist MoveFinished for download task {DownloadTaskId}", key.Id)
                    );
                }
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
            if (
                expectedStatus == DownloadStatus.Moving
                && await _dbContext.UpdateDownloadFileTransferProgress(
                    key,
                    progress,
                    expectedStatus,
                    CancellationToken.None
                ) == 0
            )
                return;
            var (committed, outcome) = await _downloadTaskUpdateDispatcher.TryChangeStatusAsync(
                key,
                expectedStatus,
                revision,
                status,
                CancellationToken.None
            );
            outcome.LogIfFailed();
            if (committed)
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
                        if (
                            await contextProgress.UpdateDownloadFileTransferProgress(
                                key,
                                dto,
                                DownloadStatus.Moving,
                                cancellationToken
                            ) == 0
                        )
                            break;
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
                _log.ForContext("DownloadProgress", true).Here().Debug(downloadTask.ToString());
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
        if (SameOutputPath(downloadTask))
            return TelemetryRetentionReason.SamePath;
        if (string.IsNullOrWhiteSpace(downloadTask.DestinationFilePath))
            return TelemetryRetentionReason.MissingDestination;
        return TelemetryRetentionReason.Destination;
    }

    private Result<long> GetFileLength(string path) => Result.Try(() => _file.FileSystem.FileInfo.New(path).Length);

    private bool ShouldKeepInDownloads(DownloadTaskFileBase downloadTask) =>
        downloadTask.DirectoryMeta.KeepCompletedInDownloadFolder
        || _downloadManagerSettings.KeepCompletedInDownloadFolder
        || SameOutputPath(downloadTask)
        || string.IsNullOrWhiteSpace(downloadTask.DestinationFilePath);

    private bool SameOutputPath(DownloadTaskFileBase downloadTask) =>
        !string.IsNullOrWhiteSpace(downloadTask.DownloadFilePath)
        && !string.IsNullOrWhiteSpace(downloadTask.DestinationFilePath)
        && Result.Try(() =>
            _outputs.PathsMatch(downloadTask.DownloadFilePath.RemoveReapTempSuffix(), downloadTask.DestinationFilePath)
        )
            is { IsSuccess: true, Value: true };
}
