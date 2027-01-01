using System.Diagnostics;
using System.Globalization;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace Reaparr.Application;

/// <summary>
/// Download client implementation that uses dash-mpd-cli for downloading DASH (MPEG-DASH) streaming content.
/// Unlike <see cref="DirectPlexDownloadClient"/>, this implementation delegates the entire download process
/// to the dash-mpd-cli binary, which handles multi-threading, segment downloading, and muxing internally.
/// </summary>
public class DashPlexDownloadClient : IPlexDownloadClient
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IDashMpdCliWrapper _dashWrapper;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;
    private readonly IDownloadSpeedLimitProvider _speedLimits;
    private readonly INotificationHubService _notificationHubService;
    private readonly IFileInfoFactory _fileInfoFactory;
    private readonly ITelemetry _telemetry;
    private readonly DownloadOutputPaths _outputs;
    private IDisposable? _reservation;
    private string? _dashOutputFilePath;
    private (long Length, DateTime LastWriteTimeUtc)? _outputBeforeRun;
    private long _effectiveSpeedLimitBytes;
    private long _attemptStarted;
    private long _attemptBytesReceived;
    private long _firstProgress;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly Subject<Unit> _destroy = new();
    private TaskCompletionSource<Result>? _terminalWorkCompletion;
    private int _completionObserved;
    private int _stopRequested;
    private bool _disposed;

    public DashPlexDownloadClient(
        IReaparrDbContextFactory dbContextFactory,
        IDashMpdCliWrapper dashWrapper,
        ICommandExecutor commandExecutor,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher,
        IDownloadSpeedLimitProvider speedLimits,
        INotificationHubService notificationHubService,
        IFileInfoFactory fileInfoFactory,
        ITelemetry telemetry,
        DownloadOutputPaths outputs
    )
    {
        _dashWrapper = dashWrapper;
        _commandExecutor = commandExecutor;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
        _speedLimits = speedLimits;
        _notificationHubService = notificationHubService;
        _fileInfoFactory = fileInfoFactory;
        _telemetry = telemetry;
        _outputs = outputs;
        _dbContext = dbContextFactory.Create();
    }

    public async Task<Result> Start(DownloadTaskKey downloadTaskKey, CancellationToken cancellationToken = default)
    {
        var downloadTask = await _dbContext.GetDownloadTaskFileAsync(downloadTaskKey, cancellationToken);
        if (downloadTask is null)
        {
            return ResultExtensions
                .EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.ToString())
                .LogWarning();
        }

        var expected = downloadTask.DownloadStatus;
        if (expected != DownloadStatus.Downloading && !DownloadJob.CanStartDownload(expected))
            return Result.Fail(new DownloadSupersededError());
        var revision = _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id);

        Task<Result> FailAsync(DownloadStatus status, Result failure) =>
            DownloadJob.EndDownloadAsync(
                _dbContext,
                _downloadTaskUpdateDispatcher,
                downloadTaskKey,
                expected,
                revision,
                status,
                failure
            );

        // Get transcoding download url
        var downloadUrlResult = await _commandExecutor.Send(
            new GetTranscodeUrlCommand
            {
                DownloadTaskKey = downloadTaskKey,
                DecisionRequest = new TranscodeDecisionRequest(downloadTask),
            },
            cancellationToken
        );

        if (downloadUrlResult.IsCancelled)
            return downloadUrlResult.ToResult();

        if (downloadUrlResult.IsFailed)
        {
            var failure = downloadUrlResult.ToResult();
            var status =
                failure.HasPlex401UnauthorizedError() ? DownloadStatus.AuthError
                : failure.IsServerUnreachable() ? DownloadStatus.ServerUnreachable
                : failure.HasException<JsonException>() ? DownloadStatus.Paused
                : DownloadStatus.SourceUnavailable;
            return await FailAsync(status, failure);
        }

        // Ensure the download directory exists and has enough disk space
        var ensureDirectoryResult = await _commandExecutor.Send(
            new EnsureDownloadDirectoryCommand(downloadTask.DownloadDirectory, Math.Max(0, downloadTask.DataTotal)),
            cancellationToken
        );
        if (ensureDirectoryResult.IsCancelled)
            return ensureDirectoryResult;

        if (ensureDirectoryResult.IsFailed)
        {
            var status =
                DownloadDirectoryAccessDeniedError.IsAccessDenied(ensureDirectoryResult)
                || ensureDirectoryResult.HasError<DownloadDirectoryInvalidPathError>()
                    ? DownloadStatus.Paused
                    : DownloadStatus.StorageError;
            return await FailAsync(status, ensureDirectoryResult);
        }

        var stream = downloadUrlResult.Value;
        var outputQuality = stream.TranscodedQuality;
        var normalizedFileName = downloadTask.FileName;
        if (
            !stream.VideoDecision.Equals("copy", StringComparison.OrdinalIgnoreCase)
            || !stream.AudioDecision.Equals("copy", StringComparison.OrdinalIgnoreCase)
        )
        {
            normalizedFileName = stream.Manifest?.Video?.Height is { } height
                ? DashOutputFileNameCleaner.NormalizeForDashOutput(downloadTask.FileName, height)
                : DashOutputFileNameCleaner.NormalizeForDashOutput(downloadTask.FileName, outputQuality);
        }
        using var clientActivity = _telemetry.StartDashDownload(downloadTask, outputQuality);
        var renamed = downloadTask.FileName != normalizedFileName;
        var originalPartial = renamed ? downloadTask.DownloadFilePath : null;
        downloadTask.FileName = normalizedFileName;

        _reservation = await _outputs.TryReserveAsync(_dbContext, downloadTask, cancellationToken, originalPartial);
        if (_reservation is null)
        {
            var conflict = Result.Fail(
                new ExceptionalError(new IOException("Another download owns this output file."))
            );
            return await FailAsync(DownloadStatus.StorageError, conflict);
        }

        // A DASH progress update clears the direct snapshot. A rename must not orphan its partial.
        var partialPath = downloadTask.DownloadFilePath;
        var savedPath = downloadTask.DirectDownloadSnapshot is { Chunks.Count: > 0 } snapshot
            ? snapshot.FileName + snapshot.DownloadingFileExtension
            : null;
        if (
            _fileInfoFactory.New(partialPath).Exists
            || (
                originalPartial is not null
                && originalPartial != partialPath
                && _fileInfoFactory.New(originalPartial).Exists
            )
            || (
                savedPath is not null
                && savedPath != partialPath
                && savedPath != originalPartial
                && _fileInfoFactory.New(savedPath).Exists
            )
        )
            return await FailAsync(
                DownloadStatus.IntegrityError,
                Result
                    .Fail(
                        "Cannot start DASH while a partial download exists. Resolve the partial file before restarting."
                    )
                    .LogError()
            );

        if (renamed)
        {
            if (
                _downloadTaskUpdateDispatcher.GetLifecycleRevision(downloadTaskKey.Id) != revision
                || await PersistDashOutputFileName(downloadTask, normalizedFileName, cancellationToken) != 1
            )
                return Result.Fail(new DownloadSupersededError());
            await _notificationHubService.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks);
        }

        var claim = await DownloadJob.BeginDownloadAsync(
            _dbContext,
            _downloadTaskUpdateDispatcher,
            downloadTask,
            revision
        );
        if (claim.IsCancelledOrFailed)
            return claim.ToResult();

        expected = DownloadStatus.Downloading;
        revision = claim.Value;
        SetupDownloadListeners(downloadTaskKey, revision);

        await LogStreamDetailsAsync(downloadTaskKey, downloadUrlResult.Value);
        var options = await CreateDashOptions(downloadTask, downloadUrlResult.Value.DownloadUrl);
        _dashOutputFilePath = options.Output;
        var capture = Result.Try(() =>
        {
            var output = _fileInfoFactory.New(options.Output);
            _outputBeforeRun = output.Exists ? (output.Length, output.LastWriteTimeUtc) : null;
        });
        if (capture.IsCancelledOrFailed)
        {
            return await FailAsync(DownloadStatus.DownloadClientError, capture.LogIfFailed());
        }
        using var attemptActivity = _telemetry.StartDashDownloadAttempt(downloadTask, _effectiveSpeedLimitBytes);
        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(Start));
        if (attemptActivity is not null)
            _attemptStarted = Stopwatch.GetTimestamp();

        var dashStartTask = _dashWrapper.StartAsync(options);
        try
        {
            var startResult = await dashStartTask.WaitAsync(cancellationToken);
            return await AwaitTerminalWorkAsync(startResult);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var stopResult = await StopRunnerAsync();
            if (stopResult.IsFailed)
                return stopResult.LogIfFailed();

            // The process can publish verified output before its runner task returns.
            if (stopResult.Reasons.Any(reason => reason is VerifiedDownload))
                return stopResult;

            return ResultExtensions.TaskIsCancelled(nameof(Start));
        }
        finally
        {
            if (attemptActivity is not null)
            {
                var first = Volatile.Read(ref _firstProgress);
                _telemetry.CompleteDownloadAttempt(
                    attemptActivity,
                    first == 0 ? null : Stopwatch.GetElapsedTime(_attemptStarted, first).TotalMilliseconds,
                    Volatile.Read(ref _attemptBytesReceived),
                    first == 0 ? 0 : Stopwatch.GetElapsedTime(first).TotalMilliseconds
                );
            }
        }
    }

    // DownloadJob owns interruption status. Only a destructive Stop resets the file to Stopped.
    public async Task<Result> StopAsync() => (await StopRunnerAsync()).LogIfFailed();

    private async Task<Result> StopRunnerAsync()
    {
        Interlocked.Exchange(ref _stopRequested, 1);

        var stopResult = await Result.Try(_dashWrapper.StopAsync);
        return await AwaitTerminalWorkAsync(stopResult.IsCancelled ? null : stopResult);
    }

    private async Task<Result> AwaitTerminalWorkAsync(Result? runner = null)
    {
        var terminalWorkCompletion = _terminalWorkCompletion;
        if (Volatile.Read(ref _completionObserved) == 0 || terminalWorkCompletion is null)
            return runner ?? Result.Ok();

        var terminal = await Result.Try(async Task<Result> () => await terminalWorkCompletion.Task);
        if (runner is null || runner.IsSuccess || terminal.HasError<DownloadSupersededError>())
            return terminal;
        if (terminal.IsFailed)
            return terminal.IsCancelled && !runner.IsCancelled ? runner : terminal;
        if (!terminal.Reasons.Any(reason => reason is VerifiedDownload))
            return runner;

        // A successful exit can commit the file before the runner finishes draining process events.
        runner.LogIfFailed();
        return terminal;
    }

    private async Task LogStreamDetailsAsync(DownloadTaskKey key, GetTranscodeUrlResult result)
    {
        static (string Label, bool Transcoded) Decision(string value) =>
            value.ToLowerInvariant() switch
            {
                "transcode" or "burn" => ("transcoding confirmed", true),
                "copy" => ("copy", false),
                "directplay" => ("direct play", false),
                _ => ("unknown", false),
            };

        static string Describe(DashRepresentation? stream) =>
            stream is null
                ? "unknown"
                : $"{stream.Codec ?? "unknown codec"}, {(stream.Bandwidth is { } rate ? $"{rate} bps" : "unknown bitrate")}";

        var video = result.Manifest?.Video;
        var resolution = video?.Height is { } height
            ? video.Width is { } width
                ? $"{width}x{height}"
                : $"{height}p"
            : result.TranscodedQuality is VideoQuality.None or VideoQuality.Unknown
                ? "unknown resolution"
                : $"{result.TranscodedQuality.ToResolutionLabel()} (Plex estimate)";
        var videoDecision = Decision(result.VideoDecision);
        var audioDecision = Decision(result.AudioDecision);
        var level =
            videoDecision.Transcoded || audioDecision.Transcoded
                ? NotificationLevel.Warning
                : NotificationLevel.Information;
        await _dbContext.CreateDownloadClientLog(
            key,
            level,
            DownloadStatus.Downloading,
            $"DASH stream: Video: {resolution}, {Describe(video)}. Audio: {Describe(result.Manifest?.Audio)}. "
                + $"Plex decisions: video {videoDecision.Label}, audio {audioDecision.Label}."
        );
    }

    private async Task<DashMpdCliOptions> CreateDashOptions(DownloadTaskFileBase downloadTask, string downloadUrl)
    {
        var serverMachineIdentifier = await _dbContext.GetPlexServerMachineIdentifierById(downloadTask.PlexServerId);
        var speedLimitBytes = _speedLimits.GetEffectiveDownloadSpeedLimit(serverMachineIdentifier);
        _effectiveSpeedLimitBytes = speedLimitBytes;
        return new DashMpdCliOptions
        {
            MpdUrl = downloadUrl,
            Output = downloadTask.DownloadFilePath.RemoveReapTempSuffix(),
            WorkingDirectory = downloadTask.DownloadDirectory,
            Quiet = false,
            Quality = "best",
            LimitRate = speedLimitBytes > 0 ? speedLimitBytes.ToString(CultureInfo.InvariantCulture) : null,
            EnvironmentVariables = new Dictionary<string, string>
            {
                ["TMPDIR"] = downloadTask.DownloadDirectory,
                ["TMP"] = downloadTask.DownloadDirectory,
            },
        };
    }

    private Task<int> PersistDashOutputFileName(
        DownloadTaskFileBase downloadTask,
        string normalizedFileName,
        CancellationToken cancellationToken
    )
    {
        return downloadTask.DownloadTaskType switch
        {
            DownloadTaskType.MovieData => UpdateAsync(_dbContext.DownloadTaskMovieFile),
            DownloadTaskType.EpisodeData => UpdateAsync(_dbContext.DownloadTaskTvShowEpisodeFile),
            DownloadTaskType.MusicTrackData => UpdateAsync(_dbContext.DownloadTaskMusicTrackFiles),
            DownloadTaskType.PhotoAsset => UpdateAsync(_dbContext.DownloadTaskPhotoImageFiles),
            DownloadTaskType.OtherVideoData => UpdateAsync(_dbContext.DownloadTaskOtherVideoFiles),
            _ => throw new ArgumentOutOfRangeException(nameof(downloadTask)),
        };

        Task<int> UpdateAsync<T>(DbSet<T> files)
            where T : DownloadTaskFileBase =>
            files
                .Where(x => x.Id == downloadTask.Id && x.DownloadStatus == downloadTask.DownloadStatus)
                .ExecuteUpdateAsync(
                    patch =>
                        patch
                            .SetProperty(x => x.Title, normalizedFileName)
                            .SetProperty(x => x.FileName, normalizedFileName),
                    cancellationToken
                );
    }

    private void SetupDownloadListeners(DownloadTaskKey key, long revision)
    {
        var terminalWorkCompletion = new TaskCompletionSource<Result>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        _terminalWorkCompletion = terminalWorkCompletion;
        Volatile.Write(ref _completionObserved, 0);
        Volatile.Write(ref _stopRequested, 0);

        _subscriptions.Add(
            _dashWrapper
                .Progress.TakeUntil(_destroy)
                .Subscribe(progress =>
                {
                    if (_attemptStarted != 0 && progress.DownloadedBytes > 0)
                    {
                        if (_firstProgress == 0)
                            _firstProgress = Stopwatch.GetTimestamp();
                        _attemptBytesReceived = Math.Max(_attemptBytesReceived, progress.DownloadedBytes);
                    }

                    var estimate = new DownloadTaskProgress
                    {
                        LifecycleRevision = revision,
                        DataTotal = progress.TotalBytes,
                        Percentage = Convert.ToDecimal(progress.Percent),
                        DataReceived = progress.DownloadedBytes,
                        DownloadSpeed = progress.DownloadSpeedInBytes,
                        TimeRemaining = progress.Eta,
                    };

                    _downloadTaskUpdateDispatcher.OnProgressUpdated(key, estimate);
                })
        );

        _subscriptions.Add(
            _dashWrapper
                .DownloadCompleted.Take(1)
                .TakeUntil(_destroy)
                .Do(_ => Volatile.Write(ref _completionObserved, 1))
                .Select(completed => Observable.FromAsync(_ => HandleDownloadCompleted(key, revision, completed)))
                .Concat()
                .Do(terminalResult => terminalWorkCompletion.TrySetResult(terminalResult))
                .Subscribe(
                    _ => { },
                    exception => terminalWorkCompletion.TrySetException(exception),
                    () => terminalWorkCompletion.TrySetResult(Result.Ok())
                )
        );
    }

    internal static bool IsStreamRejected(Result result) =>
        result.Has400BadRequestError()
        || result.Errors.Any(error => error is PlexError { Code: PlexErrorCodes.TooManyActiveStreams });

    private async Task<Result> HandleDownloadCompleted(
        DownloadTaskKey key,
        long revision,
        DashDownloadCompletedEventArgs completed
    )
    {
        if (Volatile.Read(ref _stopRequested) != 0 || Volatile.Read(ref _disposed))
            return Result.Ok();

        if (completed.Cancelled)
            return completed.Result.IsCancelled ? completed.Result : ResultExtensions.TaskIsCancelled(nameof(Start));

        Task<Result> FinishAsync(DownloadStatus status, Result result) =>
            DownloadJob.EndDownloadAsync(
                _dbContext,
                _downloadTaskUpdateDispatcher,
                key,
                DownloadStatus.Downloading,
                revision,
                status,
                result
            );

        if (!completed.IsSuccess)
        {
            var status =
                completed.Result.Has404NotFoundError() || IsStreamRejected(completed.Result)
                    ? DownloadStatus.SourceUnavailable
                : completed.Result.IsServerUnreachable() ? DownloadStatus.ServerUnreachable
                : DownloadDirectoryAccessDeniedError.IsAccessDenied(completed.Result) ? DownloadStatus.Paused
                : completed.Result.HasStorageError() ? DownloadStatus.StorageError
                : DownloadStatus.DownloadClientError;
            return await FinishAsync(status, completed.Result);
        }

        // The move worker would prefer this partial over the plain file verified by DASH.
        if (_fileInfoFactory.New(_dashOutputFilePath + FilePathExtensions.TempDownloadFileSuffix).Exists)
            return await FinishAsync(
                DownloadStatus.IntegrityError,
                Result
                    .Fail("A partial file appeared during the DASH download. Refusing to move either file.")
                    .LogError()
            );

        var outputFileLengthResult = GetDashOutputFileLength();
        if (outputFileLengthResult.IsCancelledOrFailed)
            return await FinishAsync(DownloadStatus.DownloadClientError, outputFileLengthResult.ToResult());

        // dash-mpd-cli reports an estimated total. The completed file is authoritative.
        var finalProgress = new DownloadTaskProgress
        {
            LifecycleRevision = revision,
            DataTotal = outputFileLengthResult.Value,
            DataReceived = outputFileLengthResult.Value,
            Percentage = 100m,
            DownloadSpeed = 0,
            TimeRemaining = 0,
        };
        var (committed, outcome) = await _downloadTaskUpdateDispatcher.PersistProgressAsync(
            key,
            finalProgress,
            cancellationToken: CancellationToken.None
        );
        outcome.LogIfFailed();
        if (!committed)
            return outcome.IsCancelledOrFailed
                ? await FinishAsync(DownloadStatus.DownloadClientError, outcome)
                : Result.Fail(new DownloadSupersededError());

        var verified = new VerifiedDownload(Path.GetFileName(_dashOutputFilePath!), outputFileLengthResult.Value);
        return await FinishAsync(DownloadStatus.DownloadFinished, Result.Ok().WithSuccess(verified));
    }

    private Result<long> GetDashOutputFileLength()
    {
        if (string.IsNullOrWhiteSpace(_dashOutputFilePath))
            return Result.Fail<long>("DASH output path was not configured.");

        var outputPath = _dashOutputFilePath!;
        return Result.Try(() =>
        {
            var fileInfo = _fileInfoFactory.New(outputPath);
            if (!fileInfo.Exists)
                throw new FileNotFoundException("DASH output file does not exist.", outputPath);

            var length = fileInfo.Length;
            if (length <= 0)
                throw new IOException("DASH output file is empty; the download produced no data.");

            // A retry can rewrite exactly the same number of bytes as a previous attempt.
            if (_outputBeforeRun == (length, fileInfo.LastWriteTimeUtc))
                throw new IOException(
                    "DASH output file was not rewritten by this run and may be stale from a previous attempt."
                );

            return length;
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        Volatile.Write(ref _disposed, true);
        Interlocked.Exchange(ref _stopRequested, 1);
        try
        {
            await _dashWrapper.DisposeAsync();
        }
        finally
        {
            await AwaitTerminalWorkAsync();
            _reservation?.Dispose();
            _destroy.OnNext(Unit.Default);
            _destroy.OnCompleted();
            _subscriptions.Dispose();
            _destroy.Dispose();
            _dbContext.Dispose();
        }
    }
}
