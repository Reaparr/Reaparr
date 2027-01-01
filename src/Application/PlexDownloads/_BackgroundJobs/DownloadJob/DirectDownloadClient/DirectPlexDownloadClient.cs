using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Downloader;
using Microsoft.Extensions.Hosting;
using Polly;
using Polly.Retry;
using HttpStatusCode = System.Net.HttpStatusCode;

namespace Reaparr.Application;

public class DirectPlexDownloadClient : IPlexDownloadClient
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IEventPublisher _eventPublisher;
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IDownloadSpeedLimitProvider _speedLimits;
    private readonly IFile _file;
    private readonly IFileInfoFactory _fileInfoFactory;
    private readonly ITelemetry _telemetry;
    private DownloadTaskKey? _downloadTaskKey;
    private Domain.DownloadStatus _expectedStatus;
    private long _revision;
    private string _filename = string.Empty;

    private readonly IDownloadService _downloader;
    private readonly DownloadOutputPaths _outputs;
    private IDisposable? _reservation;

    private readonly DownloadConfiguration _configuration = new();
    private readonly int _configuredDownloadSegments;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly Subject<Unit> _destroy = new();
    private readonly Lock _disposeLock = new();
    private bool _isDisposed;
    private const int MAX_TRANSIENT_DOWNLOAD_RETRIES = 2;

    private sealed class TransportCancellationError : ExceptionalError
    {
        public TransportCancellationError(TaskCanceledException exception)
            : base(exception) { }
    }

    internal System.Reactive.Concurrency.IScheduler ProgressScheduler { get; set; } = Scheduler.Default;

    internal TimeProvider RetryTimeProvider { get; set; } = TimeProvider.System;

    public DirectPlexDownloadClient(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IDownloadManagerSettings downloadManagerSettings,
        IDownloadSpeedLimitProvider speedLimits,
        IFile file,
        IFileInfoFactory fileInfoFactory,
        Func<DownloadConfiguration, IDownloadService> downloadServiceFactory,
        ITelemetry telemetry,
        IEventPublisher eventPublisher,
        DownloadOutputPaths outputs,
        IHostApplicationLifetime appLifetime
    )
    {
        _log = log.ForContext<DirectPlexDownloadClient>();
        _dbContextFactory = dbContextFactory;
        _commandExecutor = commandExecutor;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _dbContext = dbContextFactory.Create();
        _speedLimits = speedLimits;
        _file = file;
        _fileInfoFactory = fileInfoFactory;
        _telemetry = telemetry;
        _eventPublisher = eventPublisher;
        _outputs = outputs;
        _appLifetime = appLifetime;

        _configuredDownloadSegments = downloadManagerSettings.DownloadSegments;
        var downloadSegments = Math.Max(1, _configuredDownloadSegments);

        // Number of file parts, default is 1
        _configuration.ChunkCount = downloadSegments;
        _configuration.ParallelCount = downloadSegments;
        _configuration.ParallelDownload = downloadSegments > 1;
        _configuration.MaxTryAgainOnFailure = 3;
        _configuration.HttpClientTimeout = (int)TimeSpan.FromSeconds(100).TotalMilliseconds;
        _configuration.EnableAutoResumeDownload = false;
        _configuration.DownloadFileExtension = FilePathExtensions.TempDownloadFileSuffix;
        _configuration.CheckDiskSizeBeforeDownload = false;
        _configuration.MaximumMemoryBufferBytes = 50 * 1024 * 1024; // 50MB memory buffer cap

        _downloader = downloadServiceFactory(_configuration);
    }

    /// <inheritdoc/>
    public async Task<Result> Start(DownloadTaskKey downloadTaskKey, CancellationToken cancellationToken = default)
    {
        var startupStopwatch = Stopwatch.StartNew();
        _downloadTaskKey = downloadTaskKey;
        var downloadTask = await _dbContext.GetDownloadTaskFileAsync(downloadTaskKey, cancellationToken);
        if (downloadTask is null)
        {
            return ResultExtensions
                .EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.ToString())
                .LogWarning();
        }

        _expectedStatus = downloadTask.DownloadStatus;
        if (_expectedStatus != Domain.DownloadStatus.Downloading && !DownloadJob.CanStartDownload(_expectedStatus))
            return Result.Fail(new DownloadSupersededError());
        _revision = _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id);

        _filename = downloadTask.FileName;
        using var clientActivity = _telemetry.StartDirectDownload(downloadTask, _configuration.ChunkCount);

        var directUrlStopwatch = Stopwatch.StartNew();
        var urlCommand = new GetDirectDownloadUrlCommand(
            downloadTask.PlexServerId,
            downloadTask.PlexLibraryId,
            downloadTask.FileLocationUrl
        );
        var downloadUrlResult = await _commandExecutor.Send(urlCommand, cancellationToken);
        _log.Here()
            .Debug(
                "Resolved direct download URL for {MediaFileName} in {ElapsedMilliseconds} ms",
                _filename,
                directUrlStopwatch.ElapsedMilliseconds
            );

        if (downloadUrlResult.IsCancelled)
            return downloadUrlResult.ToResult();

        if (downloadUrlResult.IsFailed)
        {
            var failedResult = downloadUrlResult.ToResult();
            return await EndDownloadAsync(GetFailureStatus(failedResult), failedResult);
        }

        var downloadUrl = downloadUrlResult.Value;

        // Ensure the download directory exists and has enough disk space
        var ensureDirectoryStopwatch = Stopwatch.StartNew();
        var requiredBytes = GetRequiredDownloadBytes(downloadTask);
        var ensureDirectoryResult = requiredBytes.IsFailed
            ? requiredBytes.ToResult()
            : await EnsureDownloadDirectoryAsync(downloadTask, requiredBytes.Value, cancellationToken);
        _log.Here()
            .Debug(
                "Ensured download directory for {MediaFileName} in {ElapsedMilliseconds} ms",
                _filename,
                ensureDirectoryStopwatch.ElapsedMilliseconds
            );

        if (ensureDirectoryResult.IsCancelledOrFailed)
            return await DirectoryFailureAsync(ensureDirectoryResult);

        _reservation = await _outputs.TryReserveAsync(_dbContext, downloadTask, cancellationToken);
        if (_reservation is null)
        {
            var conflict = Result.Fail(
                new ExceptionalError(new IOException("Another download owns this output file."))
            );
            return await EndDownloadAsync(Domain.DownloadStatus.StorageError, conflict);
        }

        await SetupDownloadListeners(downloadTaskKey);
        var claim = await DownloadJob.BeginDownloadAsync(
            _dbContext,
            _downloadTaskUpdateDispatcher,
            downloadTask,
            _revision
        );
        if (claim.IsCancelledOrFailed)
            return claim.ToResult();
        _expectedStatus = Domain.DownloadStatus.Downloading;
        _revision = claim.Value;

        var downloaderStartStopwatch = Stopwatch.StartNew();

        var retryAttempt = 0;
        var checkpoint = downloadTask.DirectDownloadSnapshot;
        var retryPipeline = new ResiliencePipelineBuilder<Result> { TimeProvider = RetryTimeProvider }
            .AddRetry(
                new RetryStrategyOptions<Result>
                {
                    ShouldHandle = new PredicateBuilder<Result>().HandleResult(result =>
                        result.Reasons is [TransportCancellationError] && !cancellationToken.IsCancellationRequested
                    ),
                    MaxRetryAttempts = MAX_TRANSIENT_DOWNLOAD_RETRIES,
                    Delay = TimeSpan.FromSeconds(3),
                    BackoffType = DelayBackoffType.Constant,
                    UseJitter = false,
                    OnRetry = args =>
                    {
                        _log.Here()
                            .Verbose(
                                "Direct download transport cancellation for {MediaFileName}; retrying attempt {RetryAttempt} of {RetryCount} in {RetryDelay} after Downloader exhausted its retries",
                                _filename,
                                args.AttemptNumber + 1,
                                MAX_TRANSIENT_DOWNLOAD_RETRIES,
                                args.RetryDelay
                            );
                        return default;
                    },
                }
            )
            .Build();

        var result = await Result.Try(async Task<Result> () =>
            await retryPipeline.ExecuteAsync(
                async token =>
                {
                    var attempt = retryAttempt++;
                    using var attemptActivity = _telemetry.StartDirectDownloadAttempt(
                        downloadTask,
                        attempt + 1,
                        _configuredDownloadSegments,
                        _configuration.ChunkCount,
                        _configuration.MaximumBytesPerSecond
                    );
                    var attemptDownloadUrl = downloadUrl;
                    if (attempt > 0)
                    {
                        var attemptUrlResult = await _commandExecutor.Send(urlCommand, token);
                        if (attemptUrlResult.IsCancelled)
                            return attemptUrlResult.LogIfFailed().ToResult();

                        // The original claim predates both the backoff and the new URL probe.
                        using var retryDbContext = await _dbContextFactory.CreateAsync();
                        var current = await retryDbContext.GetDownloadTaskFileAsync(downloadTaskKey, token);
                        // A disabled library hides the file from the worker, not from guarded status writes.
                        if (current is null)
                            return await EndDownloadAsync(
                                Domain.DownloadStatus.AutoPaused,
                                ResultExtensions.TaskIsCancelled(nameof(DirectPlexDownloadClient))
                            );
                        if (
                            current.DownloadStatus != _expectedStatus
                            || _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id) != _revision
                        )
                            return Result.Fail(new DownloadSupersededError());

                        if (attemptUrlResult.IsFailed)
                        {
                            var failure = attemptUrlResult.ToResult();
                            return await EndDownloadAsync(GetFailureStatus(failure), failure);
                        }
                        attemptDownloadUrl = attemptUrlResult.Value;
                    }

                    var snapshot = checkpoint;
                    if (snapshot is { Chunks.Count: > 0 })
                    {
                        var artifact = GetResumeArtifactLength(snapshot);
                        if (artifact.IsFailed)
                        {
                            var failure = artifact.ToResult();
                            return await EndDownloadAsync(GetFailureStatus(failure), failure);
                        }

                        // The partial may have shrunk after the directory preflight.
                        var lostResumeSavings =
                            requiredBytes.Value < downloadTask.DataTotal && artifact.Value < downloadTask.DataTotal;
                        if (lostResumeSavings || (attempt > 0 && artifact.Value < 0))
                        {
                            var space = await EnsureDownloadDirectoryAsync(downloadTask, downloadTask.DataTotal, token);
                            if (space.IsCancelledOrFailed)
                                return await DirectoryFailureAsync(space);
                        }

                        if (artifact.Value < 0)
                        {
                            var reset = await _downloadTaskUpdateDispatcher.ResetProgressAsync(
                                downloadTaskKey,
                                _revision,
                                downloadTask.DataTotal,
                                token
                            );
                            if (reset.IsCancelledOrFailed)
                                return reset.LogIfFailed();
                            _revision++;
                            checkpoint = null;
                            snapshot = null;
                        }
                    }

                    var started = Stopwatch.GetTimestamp();
                    long attemptBytesReceived = 0;
                    double? firstProgressMs = null;
                    var trackAttempt = attemptActivity is not null;
                    var resumedBytes = trackAttempt ? snapshot?.Chunks.Sum(chunk => chunk.Position) ?? 0 : 0;
                    var progressGate = new Lock();
                    var writer = (Pending: (DownloadProgressChangedEventArgs?)null, Completed: false);
                    void OnProgress(object? sender, DownloadProgressChangedEventArgs args)
                    {
                        lock (progressGate)
                        {
                            if (writer.Completed)
                                return;
                            writer.Pending = args;
                            if (!trackAttempt)
                                return;
                            if (args.ReceivedBytesSize < resumedBytes)
                                resumedBytes = 0;
                            if (args.ReceivedBytesSize > resumedBytes)
                            {
                                firstProgressMs ??= Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                                attemptBytesReceived = Math.Max(
                                    attemptBytesReceived,
                                    args.ReceivedBytesSize - resumedBytes
                                );
                            }
                        }
                    }

                    void FlushProgress()
                    {
                        lock (progressGate)
                        {
                            if (writer.Pending is not { } args)
                                return;
                            writer.Pending = null;

                            var progress = new DownloadTaskProgress
                            {
                                LifecycleRevision = _revision,
                                DataTotal = args.TotalBytesToReceive,
                                Percentage = Convert.ToDecimal(args.ProgressPercentage),
                                DataReceived = args.ReceivedBytesSize,
                                DownloadSpeed =
                                    args.ProgressPercentage < 100 ? Convert.ToInt64(args.BytesPerSecondSpeed) : 0,
                                TimeRemaining = DataFormat.GetTimeRemaining(
                                    args.TotalBytesToReceive - args.ReceivedBytesSize,
                                    args.BytesPerSecondSpeed
                                ),
                            };

                            // A failed callback can hide a flush error. Only the writer confirms queued offsets.
                            var sampled = _downloader.Package.ToSnapshot();
                            if (sampled.Chunks.Sum(chunk => chunk.Position) <= args.ReceivedBytesSize)
                                checkpoint = sampled;
                            else if (
                                checkpoint is { } saved
                                && (
                                    saved.TotalFileSize != sampled.TotalFileSize
                                    || saved.ETag != sampled.ETag
                                    || saved.LastModified != sampled.LastModified
                                    || !sampled.IsSupportDownloadInRange
                                    || saved.Chunks.Sum(chunk => chunk.Position) > args.ReceivedBytesSize
                                )
                            )
                                checkpoint = null;

                            _downloadTaskUpdateDispatcher.OnProgressUpdated(downloadTaskKey, progress, checkpoint);
                        }
                    }
                    using var progressSubscription = Observable
                        .Interval(TimeSpan.FromMilliseconds(300), ProgressScheduler)
                        .Subscribe(_ => FlushProgress());
                    var completionSource = new TaskCompletionSource<AsyncCompletedEventArgs>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    void CloseProgress(bool discardPending)
                    {
                        lock (progressGate)
                        {
                            writer.Completed = true;
                            if (discardPending)
                                writer.Pending = null;
                        }
                    }
                    void OnDownloadCompleted(object? _, AsyncCompletedEventArgs args)
                    {
                        CloseProgress(!args.Cancelled && args.Error is null);
                        completionSource.TrySetResult(args);
                    }
                    Result? completion = null;
                    double transferDurationMs = 0;
                    _downloader.DownloadProgressChanged += OnProgress;
                    _downloader.DownloadFileCompleted += OnDownloadCompleted;

                    try
                    {
                        _log.Here()
                            .Debug(
                                "Starting direct download attempt {DownloadAttempt} for {DownloadTaskId} ({MediaFileName}) from {SnapshotProgress}% with {SnapshotChunkCount} chunks",
                                attempt + 1,
                                downloadTaskKey.Id,
                                _filename,
                                snapshot?.SaveProgress ?? 0,
                                snapshot?.Chunks.Count ?? 0
                            );
                        // Both overloads call Clear() themselves, but a fresh transfer still inherits the old chunks.
                        if (attempt > 0 && snapshot is not { Chunks.Count: > 0 })
                            _downloader.Package.ClearChunks();

                        var downloadFilePath = downloadTask.DownloadFilePath;
                        var downloadResult = await DownloadAttemptAsync(
                            downloadFilePath,
                            snapshot,
                            attemptDownloadUrl.DownloadUrl,
                            token
                        );
                        CloseProgress(discardPending: false);
                        // Drain the last writer event before a retry or status transition can discard it.
                        FlushProgress();
                        if (firstProgressMs is { } firstProgress)
                            transferDurationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds - firstProgress;

                        if (downloadResult.IsCancelledOrFailed)
                            return await HandleTransferFailureAsync(
                                downloadResult,
                                attemptDownloadUrl.PlexServerToken,
                                token
                            );

                        // Pre-upgrade snapshots keep their original path until the transfer succeeds.
                        string? legacyPath = null;
                        if (
                            snapshot is { Chunks.Count: > 0 }
                            && snapshot.FileName != downloadFilePath.RemoveReapTempSuffix()
                            && snapshot.FileName
                                == Path.Combine(downloadTask.DownloadDirectory, Path.GetFileName(downloadTask.FileName))
                        )
                            legacyPath = snapshot.FileName;

                        if (completionSource.Task.IsCompleted)
                        {
                            var completionArgs = await completionSource.Task;
                            if (completionArgs.Cancelled && token.IsCancellationRequested)
                                return ResultExtensions.TaskIsCancelled(nameof(Start));
                            completion = await ProcessDownloadCompletedAsync(
                                completionArgs,
                                downloadTaskKey,
                                downloadFilePath,
                                downloadTask.DataTotal,
                                legacyPath
                            );
                            return completionArgs.Error is not null && completion.IsFailed
                                ? await HandleTransferFailureAsync(
                                    completion,
                                    attemptDownloadUrl.PlexServerToken,
                                    token
                                )
                                : completion;
                        }
                        completion = await ReconcileMissingCompletionCallbackAsync(
                            downloadTaskKey,
                            downloadFilePath,
                            downloadTask.DataTotal,
                            legacyPath
                        );
                        return completion;
                    }
                    finally
                    {
                        _downloader.DownloadProgressChanged -= OnProgress;
                        _downloader.DownloadFileCompleted -= OnDownloadCompleted;
                        if (attemptActivity is not null)
                        {
                            // Completion can precede the last progress callback. Exclude bytes saved by earlier attempts.
                            if (completion?.Reasons is [VerifiedDownload verified])
                                attemptBytesReceived = Math.Max(
                                    attemptBytesReceived,
                                    verified.SizeBytes - resumedBytes
                                );
                            _telemetry.CompleteDownloadAttempt(
                                attemptActivity,
                                firstProgressMs,
                                attemptBytesReceived,
                                transferDurationMs
                            );
                        }
                    }
                },
                cancellationToken
            )
        );

        if (
            result.Reasons is [TransportCancellationError transportCancellation]
            && !cancellationToken.IsCancellationRequested
        )
        {
            result = Result
                .Fail(
                    new ExceptionalError(
                        new IOException(
                            "Direct download transport connection was cancelled.",
                            transportCancellation.Exception
                        )
                    )
                )
                .Add503ServiceUnavailableError();

            result = await EndDownloadAsync(Domain.DownloadStatus.ServerUnreachable, result);
            _log.Here()
                .Warning(
                    "Direct download transport exhausted {RetryCount} retries after {AttemptCount} attempts for {MediaFileName} in {ElapsedMilliseconds} ms",
                    MAX_TRANSIENT_DOWNLOAD_RETRIES,
                    retryAttempt,
                    _filename,
                    downloaderStartStopwatch.ElapsedMilliseconds
                );
            return result;
        }

        if (!result.IsSuccess)
            return result.IsCancelled ? result : result.LogIfFailed();

        // A cancelled database write is not a transport timeout. Never retry a verified file.
        if (result.Reasons.Any(reason => reason is VerifiedDownload))
        {
            result = await EndDownloadAsync(Domain.DownloadStatus.DownloadFinished, result);
            if (result.IsCancelledOrFailed)
                return result;
        }

        _log.Here()
            .Debug(
                "Direct downloader start workflow for {MediaFileName} completed in {DownloaderElapsedMilliseconds} ms ({TotalElapsedMilliseconds} ms total startup)",
                _filename,
                downloaderStartStopwatch.ElapsedMilliseconds,
                startupStopwatch.ElapsedMilliseconds
            );

        return result;

        async Task<Result> DirectoryFailureAsync(Result failure)
        {
            if (!failure.IsCancelled)
            {
                var status =
                    DownloadDirectoryAccessDeniedError.IsAccessDenied(failure)
                    || failure.HasError<DownloadDirectoryInvalidPathError>()
                        ? Domain.DownloadStatus.Paused
                        : Domain.DownloadStatus.StorageError;
                return await EndDownloadAsync(status, failure);
            }
            return failure;
        }
    }

    private async Task<Result> HandleTransferFailureAsync(
        Result result,
        PlexServerToken account,
        CancellationToken cancellationToken
    )
    {
        if (
            result.Reasons
            is [ExceptionalError { Exception: HttpRequestException { StatusCode: HttpStatusCode.NotFound } }]
        )
        {
            var missing = ResultExtensions.Create404NotFoundResult(
                "Plex no longer serves the requested download file."
            );
            return await EndDownloadAsync(Domain.DownloadStatus.SourceUnavailable, missing);
        }

        if (HasUnauthorizedTransfer(result))
        {
            var publishResult = await Result.Try(() =>
                _eventPublisher.PublishAsync(
                    new PlexAccountInvalidatedNotification(account.PlexAccountId, account.PlexAccountDisplayName),
                    Mode.WaitForAll,
                    cancellationToken
                )
            );
            publishResult.LogIfFailed();
        }
        return result;
    }

    private Result<long> GetRequiredDownloadBytes(DownloadTaskFileBase downloadTask)
    {
        var requiredBytes = downloadTask.DataTotal;
        if (
            downloadTask.DirectDownloadSnapshot is { Chunks.Count: > 0, IsSupportDownloadInRange: true } snapshot
            && snapshot.TotalFileSize == downloadTask.DataTotal
        )
        {
            var artifactLength = GetResumeArtifactLength(snapshot);
            if (artifactLength.IsFailed)
                return artifactLength;

            // Downloader 7.1 restarts instead of reusing saved offsets in a short file.
            if (artifactLength.Value >= snapshot.TotalFileSize)
                requiredBytes = snapshot.TotalFileSize - snapshot.Chunks.Sum(chunk => chunk.Position);
        }
        return Result.Ok(requiredBytes);
    }

    private async Task<Result> EnsureDownloadDirectoryAsync(
        DownloadTaskFileBase downloadTask,
        long requiredBytes,
        CancellationToken cancellationToken
    )
    {
        // A fully persisted resume already has its directory and needs no more file data.
        if (requiredBytes == 0 && downloadTask.DataTotal > 0)
            return Result.Ok();

        return await _commandExecutor.Send(
            new EnsureDownloadDirectoryCommand(downloadTask.DownloadDirectory, Math.Max(0, requiredBytes)),
            cancellationToken
        );
    }

    private static bool HasValidSavedPosition(DirectDownloadSnapshotChunk chunk, long totalBytes) =>
        chunk.End >= chunk.Start
        && chunk.End < totalBytes
        && chunk.Position >= 0
        && chunk.Position <= chunk.End - chunk.Start + 1;

    private static ExceptionalError TransferError(Exception exception) =>
        exception is TaskCanceledException cancellation
            ? new TransportCancellationError(cancellation)
            : new ExceptionalError(exception);

    private async Task<Result> DownloadAttemptAsync(
        string downloadFilePath,
        DirectDownloadSnapshot? snapshot,
        string downloadUrl,
        CancellationToken cancellationToken
    )
    {
        if (snapshot is { Chunks.Count: > 0 })
        {
            await SendDownloadClientLog(
                NotificationLevel.Information,
                Domain.DownloadStatus.Downloading,
                $"Resuming {_filename} download from pause"
            );
            var progress = snapshot.ToDownloadPackage();
            progress.Urls = [downloadUrl]; // Ensure we use the latest connection string
            return await Result.Try(
                Task () => _downloader.DownloadFileTaskAsync(progress, cancellationToken),
                TransferError
            );
        }

        if (snapshot is not null)
            _log.Here()
                .Warning(
                    "Ignoring invalid resume snapshot without chunks for {MediaFileName}; starting a fresh download",
                    _filename
                );

        var downloaderTargetPath = downloadFilePath.RemoveReapTempSuffix();
        return await Result.Try(
            () => _downloader.DownloadFileTaskAsync(downloadUrl, downloaderTargetPath, cancellationToken),
            TransferError
        );
    }

    // A negative length means that saved offsets are unusable. Other I/O failures must preserve the snapshot.
    private Result<long> GetResumeArtifactLength(DirectDownloadSnapshot snapshot) =>
        Result.Try(() =>
        {
            // A preallocated file can have the right length even if the saved ranges skip bytes.
            var nextStart = 0L;
            var requiredLength = 0L;
            foreach (var chunk in snapshot.Chunks)
            {
                if (snapshot.TotalFileSize > 0)
                {
                    if (chunk.Start != nextStart || !HasValidSavedPosition(chunk, snapshot.TotalFileSize))
                        return Result.Fail<long>(
                            new ExceptionalError(new IOException("Invalid saved download range."))
                        );

                    nextStart = chunk.End + 1;
                }
                if (chunk.Position > 0)
                    requiredLength = Math.Max(requiredLength, chunk.Start + chunk.Position);
            }

            if (snapshot.TotalFileSize > 0 && nextStart != snapshot.TotalFileSize)
                return Result.Fail<long>(
                    new ExceptionalError(new IOException("Saved ranges do not cover the download."))
                );

            var partialPath = snapshot.FileName + snapshot.DownloadingFileExtension;
            if (requiredLength == 0)
                return Result.Ok(_file.Exists(snapshot.FileName) && !_file.Exists(partialPath) ? -1L : 0L);

            var lengthResult = Result.Try(() => _fileInfoFactory.New(partialPath).Length);
            if (lengthResult.HasException<FileNotFoundException>())
                return Result.Ok(-1L);
            if (lengthResult.IsFailed)
                return lengthResult;

            // Downloader discards every range in a truncated file, even if the saved prefix still fits.
            return Result.Ok(
                lengthResult.Value < Math.Max(requiredLength, snapshot.TotalFileSize) ? -1L : lengthResult.Value
            );
        });

    /// <inheritdoc/>
    public async Task<Result> StopAsync()
    {
        if (_downloadTaskKey is null)
            return Result.Ok();

        _log.Here()
            .Debug(
                "DownloadTask {DownloadTaskId} ({MediaFileName}) has been requested to stop",
                _downloadTaskKey.Id,
                _filename
            );

        await _downloader.CancelTaskAsync();

        var stopMsg = _log.Here()
            .InformationMsg(
                "DownloadTask {DownloadTaskId} ({MediaFileName}) was stopped",
                _downloadTaskKey.Id,
                _filename
            );

        await SendDownloadClientLog(NotificationLevel.Information, Domain.DownloadStatus.Stopped, stopMsg);
        return Result.Ok();
    }

    private async Task SetupDownloadListeners(DownloadTaskKey key)
    {
        // Setup DownloadLimit Subscription
        var serverMachineIdentifier = await _dbContext.GetPlexServerMachineIdentifierById(key.PlexServerId);
        _subscriptions.Add(
            _speedLimits
                .GetEffectiveDownloadSpeedLimitObservable(serverMachineIdentifier)
                .TakeUntil(_destroy)
                .Subscribe(value =>
                {
                    _configuration.MaximumBytesPerSecond = value;
                })
        );
    }

    private async Task<Result> ReconcileMissingCompletionCallbackAsync(
        DownloadTaskKey key,
        string downloadFilePath,
        long expectedFileSize,
        string? legacyPath
    )
    {
        var package = _downloader.Package;

        var completionResult = package is { IsSaveComplete: false }
            ? Result.Fail<long>($"Download of {_filename} ended without completion in state {package.Status}.")
            : VerifyCompletedDownload(package, downloadFilePath, expectedFileSize, legacyPath);
        if (completionResult.IsFailed)
        {
            var failure = completionResult.ToResult();
            _log.Here()
                .Error(
                    "Download finished execution without completion callback and verification failed for {MediaFileName}",
                    _filename
                );

            return await EndDownloadAsync(Domain.DownloadStatus.Error, failure);
        }

        _log.Here()
            .Warning(
                "Download completion callback was not received for {MediaFileName}; applying verified completion reconciliation",
                _filename
            );

        return RecordVerifiedOutput(key, package!, completionResult.Value);
    }

    private async Task<Result> ProcessDownloadCompletedAsync(
        AsyncCompletedEventArgs args,
        DownloadTaskKey key,
        string downloadFilePath,
        long expectedFileSize,
        string? legacyPath
    )
    {
        var package = args.UserState as DownloadPackage;
        // Downloader reports a timed-out header probe as Stopped even when its cancellation source is live.
        var interrupted = args.Cancelled && (args.Error is not TaskCanceledException || _downloader.IsCancelled);
        if (!interrupted && args.Error is not null)
        {
            _log.Here()
                .Warning(
                    "Direct download failed for {DownloadTaskId} ({FailureType}): {ReceivedBytes} of {TotalBytes} bytes, {ChunkCount} chunks, range support {SupportsRanges}",
                    key.Id,
                    args.Error.GetType().Name,
                    package?.ReceivedBytesSize,
                    package?.TotalFileSize,
                    package?.Chunks?.Length,
                    package?.IsSupportDownloadInRange
                );
        }
        else
        {
            _log.ForContext("DownloadProgress", true)
                .Here()
                .Debug("The UserState at time of completion: {@Package}", package);
        }
        if (interrupted)
        {
            var status = await DownloadJob.GetInterruptionStatusAsync(_dbContext, _appLifetime, key.PlexServerId);
            return await EndDownloadAsync(status, Result.Ok());
        }

        if (args.Error is not null)
        {
            var errorResult = Result.Fail(TransferError(args.Error));
            if (args.Error is TaskCanceledException or HttpRequestException { StatusCode: HttpStatusCode.NotFound })
                return errorResult;

            errorResult.LogError();
            return await EndDownloadAsync(GetFailureStatus(errorResult), errorResult);
        }

        var completionResult = VerifyCompletedDownload(package, downloadFilePath, expectedFileSize, legacyPath);
        if (completionResult.IsFailed)
        {
            var failure = completionResult.ToResult();
            return await EndDownloadAsync(Domain.DownloadStatus.Error, failure);
        }

        return RecordVerifiedOutput(key, package!, completionResult.Value);
    }

    private Result RecordVerifiedOutput(DownloadTaskKey key, DownloadPackage package, long verifiedFileSize)
    {
        _downloadTaskUpdateDispatcher.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                LifecycleRevision = _revision,
                DataTotal = verifiedFileSize,
                Percentage = 100,
                DataReceived = verifiedFileSize,
                DownloadSpeed = 0,
                TimeRemaining = 0,
            },
            package.ToSnapshot()
        );
        return Result.Ok().WithSuccess(new VerifiedDownload(_filename, verifiedFileSize));
    }

    private static bool HasUnauthorizedTransfer(Result result) =>
        result
            .Errors.OfType<ExceptionalError>()
            .Any(error => error.Exception is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized });

    internal static bool HasAuthenticationFailure(Result result) =>
        result.Has401UnauthorizedError() || HasUnauthorizedTransfer(result);

    private static Domain.DownloadStatus GetFailureStatus(Result result) =>
        result.Errors.Any(error => error is PlexPassRequiredError) ? Domain.DownloadStatus.PlexPassRequired
        : result.HasPlex401UnauthorizedError() || HasAuthenticationFailure(result) ? Domain.DownloadStatus.AuthError
        : result.Has404NotFoundError() ? Domain.DownloadStatus.SourceUnavailable
        : result.IsServerUnreachable() ? Domain.DownloadStatus.ServerUnreachable
        : DownloadDirectoryAccessDeniedError.IsAccessDenied(result) ? Domain.DownloadStatus.Paused
        : result.HasStorageError() ? Domain.DownloadStatus.StorageError
        : Domain.DownloadStatus.Error;

    private Result<long> VerifyCompletedDownload(
        DownloadPackage? package,
        string downloadFilePath,
        long expectedFileSize,
        string? legacyPath
    )
    {
        if (package is null)
        {
            return Result
                .Fail<long>(
                    $"Download completion for {_filename} did not include a download package; refusing to mark as complete."
                )
                .LogError();
        }

        // Plex's indexed media size can differ from the representation served for download.
        // Prefer the transfer's total; retain the indexed size when no transfer length is available.
        expectedFileSize = package.TotalFileSize > 0 ? package.TotalFileSize : expectedFileSize;

        if (expectedFileSize <= 0)
        {
            return Result
                .Fail<long>(
                    $"Download completion for {_filename} could not be verified because the expected file size is unknown; refusing to mark the download as complete. Package reported {package.ReceivedBytesSize} received bytes, {package.TotalFileSize} total bytes and {package.SaveProgress:F2}% save progress."
                )
                .LogError();
        }

        var completedFilePath = legacyPath ?? downloadFilePath.RemoveReapTempSuffix();
        var partialPath = legacyPath is null
            ? downloadFilePath
            : legacyPath + FilePathExtensions.TempDownloadFileSuffix;
        var completedExists = _file.Exists(completedFilePath);
        var partialExists = _file.Exists(partialPath);
        // The move job consumes the temporary path first. Never verify one file and hand off another.
        if ((completedExists && partialExists) || (legacyPath is not null && _file.Exists(downloadFilePath)))
            return Result
                .Fail<long>($"Both completed and partial files exist for {_filename}; refusing to move either.")
                .LogError();

        if (!completedExists && !partialExists)
        {
            return Result
                .Fail<long>(
                    $"Download completion for {_filename} could not be verified because no completed file exists at '{completedFilePath}' or '{partialPath}'. Expected {expectedFileSize} bytes. Package reported {package.ReceivedBytesSize} received bytes, {package.TotalFileSize} total bytes and {package.SaveProgress:F2}% save progress."
                )
                .LogError();
        }

        var existingPath = completedExists ? completedFilePath : partialPath;
        var actualFileSize = _fileInfoFactory.New(existingPath).Length;
        if (actualFileSize != expectedFileSize)
        {
            return Result
                .Fail<long>(
                    $"Download completion for {_filename} was rejected because the file is incomplete. Expected {expectedFileSize} bytes but found {actualFileSize} bytes at '{existingPath}'. Package reported {package.ReceivedBytesSize} received bytes, {package.TotalFileSize} total bytes and {package.SaveProgress:F2}% save progress."
                )
                .LogError();
        }

        if (legacyPath is not null)
        {
            var finalPath = downloadFilePath.RemoveReapTempSuffix();
            var move = Result.Try(() => _file.Move(existingPath, finalPath));
            if (move.IsCancelledOrFailed)
                return move.LogIfFailed().ToResult<long>();
            package.FileName = finalPath;
        }

        return Result.Ok(actualFileSize);
    }

    private Task<Result> EndDownloadAsync(Domain.DownloadStatus status, Result result) =>
        DownloadJob.EndDownloadAsync(
            _dbContext,
            _downloadTaskUpdateDispatcher,
            _downloadTaskKey!,
            _expectedStatus,
            _revision,
            status,
            result
        );

    private async Task SendDownloadClientLog(NotificationLevel logLevel, Domain.DownloadStatus status, string message)
    {
        using var dbContext = await _dbContextFactory.CreateAsync();
        await dbContext.CreateDownloadClientLog(_downloadTaskKey!, logLevel, status, message);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_disposeLock)
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
        }

        // signals completion to all streams
        _destroy.OnNext(Unit.Default);
        _destroy.OnCompleted();
        _subscriptions.Dispose();
        _destroy.Dispose();

        try
        {
            if (_downloader is IAsyncDisposable asyncDisposableDownloader)
                await asyncDisposableDownloader.DisposeAsync();
            else if (_downloader is IDisposable disposableDownloader)
                disposableDownloader.Dispose();
        }
        finally
        {
            _reservation?.Dispose();
            _dbContext.Dispose();
        }
    }
}
