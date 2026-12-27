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

    private int _lastObservedProgressPercentagePercent;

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

        _filename = downloadTask.FileName;
        using var clientActivity = _telemetry.StartDirectDownload(downloadTask, _configuration.ChunkCount);

        var directUrlStopwatch = Stopwatch.StartNew();
        var downloadUrlResult = await _commandExecutor.Send(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            cancellationToken
        );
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
            var failureStatus = GetFailureStatus(failedResult);

            await SendDownloadClientLog(NotificationLevel.Error, failureStatus, failedResult.ToString());

            await SetDownloadStatusAsync(failureStatus);
            return failedResult;
        }

        var downloadUrl = downloadUrlResult.Value.DownloadUrl;
        var downloadAccountId = downloadUrlResult.Value.PlexServerToken.PlexAccountId;
        var downloadAccountDisplayName = downloadUrlResult.Value.PlexServerToken.PlexAccountDisplayName;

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
            await SetDownloadStatusAsync(Domain.DownloadStatus.StorageError, conflict);
            return conflict;
        }

        await SetupDownloadListeners(downloadTaskKey);
        await SetDownloadStatusAsync(Domain.DownloadStatus.Downloading);

        var downloaderStartStopwatch = Stopwatch.StartNew();

        var retryAttempt = 0;
        DirectDownloadSnapshot? latestCallbackSnapshot = null;
        var retryPipeline = new ResiliencePipelineBuilder<Result> { TimeProvider = RetryTimeProvider }
            .AddRetry(
                new RetryStrategyOptions<Result>
                {
                    ShouldHandle = new PredicateBuilder<Result>().HandleResult(result =>
                        result.HasException<TaskCanceledException>() && !cancellationToken.IsCancellationRequested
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
                    if (attempt > 0)
                        await _downloader.Clear();

                    var progressState = (Gate: new Lock(), Completed: false);
                    var progressGate = progressState.Gate;
                    using var progressSubscription = Observable
                        .FromEventPattern<DownloadProgressChangedEventArgs>(
                            h => _downloader.DownloadProgressChanged += h,
                            h => _downloader.DownloadProgressChanged -= h
                        )
                        .Select(x => x.EventArgs)
                        .Sample(TimeSpan.FromMilliseconds(300), ProgressScheduler)
                        .Subscribe(args =>
                        {
                            lock (progressGate)
                            {
                                if (progressState.Completed)
                                    return;

                                var progress = new DownloadTaskProgress
                                {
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

                                var progressPercentagePercent = Math.Clamp(
                                    (int)Math.Round(progress.Percentage),
                                    0,
                                    100
                                );
                                Volatile.Write(ref _lastObservedProgressPercentagePercent, progressPercentagePercent);
                                // Chunk positions can include writes still queued behind this writer event.
                                var sampledSnapshot = _downloader.Package.ToSnapshot();
                                _downloadTaskUpdateDispatcher.OnProgressUpdated(
                                    downloadTaskKey,
                                    progress,
                                    sampledSnapshot.Chunks.Sum(chunk => chunk.Position) <= args.ReceivedBytesSize
                                        ? sampledSnapshot
                                        : null
                                );
                            }
                        });
                    var completionSource = new TaskCompletionSource<AsyncCompletedEventArgs>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    void OnDownloadCompleted(object? _, AsyncCompletedEventArgs args)
                    {
                        lock (progressGate)
                            progressState.Completed = true;

                        completionSource.TrySetResult(args);
                    }
                    _downloader.DownloadFileCompleted += OnDownloadCompleted;

                    try
                    {
                        var attemptDownloadUrl = downloadUrl;
                        if (attempt > 0)
                        {
                            var attemptUrlResult = await _commandExecutor.Send(
                                new GetDirectDownloadUrlCommand(
                                    downloadTask.PlexServerId,
                                    downloadTask.FileLocationUrl
                                ),
                                token
                            );
                            if (!attemptUrlResult.IsSuccess)
                                return attemptUrlResult.ToResult();

                            attemptDownloadUrl = attemptUrlResult.Value.DownloadUrl;
                            downloadAccountId = attemptUrlResult.Value.PlexServerToken.PlexAccountId;
                            downloadAccountDisplayName = attemptUrlResult.Value.PlexServerToken.PlexAccountDisplayName;
                        }
                        using var retryDbContext = await _dbContextFactory.CreateAsync();
                        var latestDownloadTask = await retryDbContext.GetDownloadTaskFileAsync(downloadTaskKey, token);
                        var persistedSnapshot = latestDownloadTask?.DirectDownloadSnapshot;
                        var snapshot =
                            latestCallbackSnapshot is not null
                            && (
                                persistedSnapshot is null
                                || latestCallbackSnapshot.SaveProgress >= persistedSnapshot.SaveProgress
                            )
                                ? latestCallbackSnapshot
                                : persistedSnapshot;
                        _log.Here()
                            .Debug(
                                "Starting direct download attempt {DownloadAttempt} for {DownloadTaskId} ({MediaFileName}) from {SnapshotProgress}% with {SnapshotChunkCount} chunks",
                                attempt + 1,
                                downloadTaskKey.Id,
                                _filename,
                                snapshot?.SaveProgress ?? 0,
                                snapshot?.Chunks.Count ?? 0
                            );
                        if (snapshot is { Chunks.Count: > 0 })
                        {
                            var artifact = GetResumeArtifactLength(snapshot);
                            if (artifact.IsFailed)
                            {
                                var failure = artifact.ToResult();
                                await SetDownloadStatusAsync(GetFailureStatus(failure), failure);
                                return failure;
                            }

                            // A shortened file can still cover the saved offsets, but Downloader restarts it.
                            var lostResumeSavings =
                                requiredBytes.Value < downloadTask.DataTotal && artifact.Value < downloadTask.DataTotal;
                            if (lostResumeSavings || (attempt > 0 && artifact.Value < 0))
                            {
                                var space = await EnsureDownloadDirectoryAsync(
                                    downloadTask,
                                    downloadTask.DataTotal,
                                    token
                                );
                                if (space.IsCancelledOrFailed)
                                    return await DirectoryFailureAsync(space);
                            }

                            if (artifact.Value < 0)
                            {
                                var reset = await _downloadTaskUpdateDispatcher.ResetProgressAsync(
                                    downloadTaskKey,
                                    downloadTask.DataTotal,
                                    token
                                );
                                if (reset.IsCancelledOrFailed)
                                    return reset.LogIfFailed();
                                latestCallbackSnapshot = null;
                                snapshot = null;
                            }
                        }

                        var downloadFilePath = downloadTask.DownloadFilePath;
                        var downloadResult = await DownloadAttemptAsync(
                            downloadFilePath,
                            snapshot,
                            attemptDownloadUrl,
                            token
                        );
                        lock (progressGate)
                            progressState.Completed = true;
                        if (downloadResult.IsCancelledOrFailed)
                            return downloadResult;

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
                            latestCallbackSnapshot =
                                completionArgs.Error is TaskCanceledException
                                    ? (completionArgs.UserState as DownloadPackage)?.ToSnapshot()
                                    : null;
                            return await ProcessDownloadCompletedAsync(
                                completionArgs,
                                downloadTaskKey,
                                downloadFilePath,
                                downloadTask.DataTotal,
                                legacyPath
                            );
                        }
                        return await ReconcileMissingCompletionCallbackAsync(
                            downloadTaskKey,
                            downloadFilePath,
                            downloadTask.DataTotal,
                            legacyPath
                        );
                    }
                    finally
                    {
                        _downloader.DownloadFileCompleted -= OnDownloadCompleted;
                    }
                },
                cancellationToken
            )
        );

        if (
            result.Errors.Any(error =>
                error is ExceptionalError { Exception: HttpRequestException { StatusCode: HttpStatusCode.NotFound } }
            )
        )
        {
            var missing = ResultExtensions.Create404NotFoundResult(
                "Plex no longer serves the requested download file."
            );
            await SetDownloadStatusAsync(Domain.DownloadStatus.SourceUnavailable, missing);
            return missing;
        }

        await PublishAccountInvalidatedFor401Async(
            result,
            downloadAccountId,
            downloadAccountDisplayName,
            cancellationToken
        );

        var transportCancellation = result
            .Errors.OfType<ExceptionalError>()
            .FirstOrDefault(error => error.Exception is TaskCanceledException);
        if (transportCancellation is not null && !cancellationToken.IsCancellationRequested)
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

            await SetDownloadStatusAsync(Domain.DownloadStatus.ServerUnreachable, result);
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
                await SetDownloadStatusAsync(status, failure);
            }
            return failure;
        }
    }

    private async Task PublishAccountInvalidatedFor401Async(
        Result result,
        int plexAccountId,
        string plexAccountDisplayName,
        CancellationToken cancellationToken
    )
    {
        if (!HasUnauthorizedTransfer(result))
            return;

        var publishResult = await Result.Try(() =>
            _eventPublisher.PublishAsync(
                new PlexAccountInvalidatedNotification(plexAccountId, plexAccountDisplayName),
                Mode.WaitForAll,
                cancellationToken
            )
        );
        publishResult.LogIfFailed();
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
            await _downloader.DownloadFileTaskAsync(progress, cancellationToken);
            return Result.Ok();
        }

        if (snapshot is not null)
            _log.Here()
                .Warning(
                    "Ignoring invalid resume snapshot without chunks for {MediaFileName}; starting a fresh download",
                    _filename
                );

        var downloaderTargetPath = downloadFilePath.RemoveReapTempSuffix();
        await _downloader.DownloadFileTaskAsync(downloadUrl, downloaderTargetPath, cancellationToken);
        return Result.Ok();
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

            return Result.Ok(lengthResult.Value < requiredLength ? -1L : lengthResult.Value);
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

            await SetDownloadStatusAsync(Domain.DownloadStatus.Error, failure);
            return failure;
        }

        var verifiedFileSize = completionResult.Value;

        _log.Here()
            .Warning(
                "Download completion callback was not received for {MediaFileName}; applying verified completion reconciliation",
                _filename
            );

        var progress = new DownloadTaskProgress
        {
            DataTotal = verifiedFileSize,
            Percentage = 100,
            DataReceived = verifiedFileSize,
            DownloadSpeed = 0,
            TimeRemaining = 0,
        };

        _downloadTaskUpdateDispatcher.OnProgressUpdated(key, progress, package?.ToSnapshot());

        await SetDownloadStatusAsync(Domain.DownloadStatus.DownloadFinished);
        return Result.Ok().WithSuccess(new VerifiedDownload(_filename, verifiedFileSize));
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
        if (args is { Cancelled: false, Error: not null })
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
        if (args.Cancelled)
        {
            await SetDownloadStatusAsync(
                _appLifetime.ApplicationStopping.IsCancellationRequested
                    ? Domain.DownloadStatus.AutoPaused
                    : Domain.DownloadStatus.Paused
            );
            return Result.Ok();
        }

        if (args.Error is not null)
        {
            var errorResult = Result.Fail(new ExceptionalError(args.Error));
            if (args.Error is TaskCanceledException or HttpRequestException { StatusCode: HttpStatusCode.NotFound })
                return errorResult;

            // Downloader closes storage before this callback and can hide a flush failure behind
            // the original transfer error. Never advance persisted offsets from the failed package.
            errorResult.LogError();
            await SetDownloadStatusAsync(GetFailureStatus(errorResult), errorResult);
            return errorResult;
        }

        var completionResult = VerifyCompletedDownload(package, downloadFilePath, expectedFileSize, legacyPath);
        if (completionResult.IsFailed)
        {
            var failure = completionResult.ToResult();
            await SetDownloadStatusAsync(Domain.DownloadStatus.Error, failure);
            return failure;
        }

        var verifiedFileSize = completionResult.Value;
        _downloadTaskUpdateDispatcher.OnProgressUpdated(
            key,
            new DownloadTaskProgress
            {
                DataTotal = verifiedFileSize,
                Percentage = 100,
                DataReceived = verifiedFileSize,
                DownloadSpeed = 0,
                TimeRemaining = 0,
            },
            package!.ToSnapshot()
        );
        await SetDownloadStatusAsync(Domain.DownloadStatus.DownloadFinished);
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

    private async Task SetDownloadStatusAsync(Domain.DownloadStatus status, Result? errorResult = null)
    {
        if (_downloadTaskKey is null)
        {
            _log.Here()
                .Error(
                    "Attempted to set download status to {Status} for a null DownloadTaskKey. This is likely a programming error",
                    status
                );
            return;
        }

        if (errorResult is null)
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(_downloadTaskKey, status, CancellationToken.None);
        else
            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(
                _downloadTaskKey,
                status,
                errorResult,
                CancellationToken.None
            );
    }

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
