using Quartz;
using Reaparr.Application.Contracts;

namespace Reaparr.AppHost;

/// <summary>
/// The Boot class is used to sequentially start various processes needed to start Reaparr.
/// </summary>
public class Boot : IHostedService
{
    #region Fields

    private readonly Serilog.ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IAppRuntimeInfo _appRuntimeInfo;
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly IScheduler _scheduler;
    private readonly IBackgroundJobsSetup _backgroundJobsSetup;
    private readonly IDownloadQueue _downloadQueue;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;
    private readonly ITelemetry _telemetry;
    private readonly INotificationIntegration _notifications;
    private readonly Lock _stopGate = new();
    private Task? _postStartupTask;
    private Task? _stopTask;
    private bool _fatalStartupError;
    private bool _shutdownStarted;

    #endregion

    #region Constructor

    /// <summary>
    /// The Boot class is used to sequentially start various processes needed to start Reaparr.
    /// </summary>
    public Boot(
        Serilog.ILogger log,
        ICommandExecutor commandExecutor,
        IAppRuntimeInfo appRuntimeInfo,
        IHostApplicationLifetime appLifetime,
        IScheduler scheduler,
        IBackgroundJobsSetup backgroundJobsSetup,
        IDownloadQueue downloadQueue,
        IMoveDownloadFileQueue moveDownloadFileQueue,
        ITelemetry telemetry,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<Boot>();
        _commandExecutor = commandExecutor;
        _appRuntimeInfo = appRuntimeInfo;
        _appLifetime = appLifetime;
        _scheduler = scheduler;
        _backgroundJobsSetup = backgroundJobsSetup;
        _downloadQueue = downloadQueue;
        _moveDownloadFileQueue = moveDownloadFileQueue;
        _telemetry = telemetry;
        _notifications = notifications;
        appLifetime.ApplicationStarted.Register(() =>
        {
            lock (_stopGate)
            {
                if (!_fatalStartupError && !_shutdownStarted)
                    _postStartupTask = OnStartedAsync();
            }
        });
        appLifetime.ApplicationStopping.Register(OnStopping);
        appLifetime.ApplicationStopped.Register(OnStopped);
    }

    #endregion

    #region Public Methods

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var defaultUser = await _commandExecutor.Send(new CreateDefaultAppUserCommand(), cancellationToken);
        defaultUser.LogIfFailed();
        if (defaultUser.IsFailed)
        {
            TerminateApplication();
            return;
        }

        await _telemetry.InitializeAsync();

        var notificationSetup = await _notifications.SetupAsync(cancellationToken);
        notificationSetup.LogIfFailed();

        var downloadQueueSetup = _downloadQueue.Setup(_appLifetime.ApplicationStopping);
        downloadQueueSetup.LogIfFailed();
        if (downloadQueueSetup.IsFailed)
        {
            TerminateApplication();
            return;
        }

        var recoverResult = await _commandExecutor.Send(new RecoverInterruptedDownloadsCommand(), cancellationToken);
        if (recoverResult.IsCancelledOrFailed)
        {
            recoverResult.LogIfFailed();
            TerminateApplication();
            return;
        }

        var cleanupLibrarySyncJobQueueResult = await _commandExecutor.Send(
            new CleanupLibrarySyncJobQueueCommand(),
            cancellationToken
        );
        if (cleanupLibrarySyncJobQueueResult.IsFailed)
        {
            cleanupLibrarySyncJobQueueResult.LogIfFailed();
            TerminateApplication();
            return;
        }

        var recoverPlexServerDeletionsResult = await _commandExecutor.Send(
            new RecoverInterruptedPlexServerDeletionsCommand(),
            cancellationToken
        );
        if (recoverPlexServerDeletionsResult.IsCancelledOrFailed)
        {
            recoverPlexServerDeletionsResult.LogIfFailed();
            TerminateApplication();
            return;
        }

        var setupResult = await _backgroundJobsSetup.SetupAsync(cancellationToken);
        setupResult.LogIfFailed();
        if (setupResult.IsFailed)
        {
            TerminateApplication();
            return;
        }

        if (!_appRuntimeInfo.IsIntegrationTestMode)
        {
            var libraryQueueKickResult = await _commandExecutor.Send(
                new CheckQueuedPlexLibraryToSyncCommand(),
                cancellationToken
            );
            libraryQueueKickResult.LogIfFailed();

            var bootQueueKickResult = await _downloadQueue.CheckDownloadQueueForAllServers(cancellationToken);
            bootQueueKickResult.LogIfFailed();

            var moveQueueKickResult = await _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(cancellationToken);
            moveQueueKickResult.LogIfFailed();
        }

        if (defaultUser.Value)
            _telemetry.InstallationCompleted();
        _log.Here().Information("Finished Initiating boot process");
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_stopGate)
            return _stopTask ??= StopCoreAsync(cancellationToken);
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        _log.Here().Information("Shutting down the container");
        try
        {
            // StopAsync may be called directly, without the host's ApplicationStopping callback.
            OnStopping();

            // Post-start commands observe ApplicationStopping but can still be unwinding.
            if (_postStartupTask is not null)
                await _postStartupTask.WaitAsync(cancellationToken);

            await _downloadQueue.WaitForShutdownAsync(cancellationToken);

            await _scheduler.Standby(cancellationToken);
            var activeMoveJobs = (await _scheduler.GetLocalExecutingFireInstances(cancellationToken))
                .Where(x => x.JobKey?.Group == nameof(JobTypes.MoveDownloadFileJob))
                .ToList();
            foreach (var firing in activeMoveJobs)
                await _scheduler.InterruptFireInstance(firing.FireInstanceId, cancellationToken);

            var moveJobsResult = await _scheduler.WaitForJobsToFinish(
                activeMoveJobs.Select(x => x.JobKey!).Distinct(),
                TimeSpan.FromSeconds(30),
                cancellationToken
            );
            if (moveJobsResult.IsFailed)
                moveJobsResult.LogError();

            var autoPauseResult = await _commandExecutor.Send(new AutoPauseActiveDownloadsCommand(), cancellationToken);
            if (autoPauseResult.IsFailed)
                autoPauseResult.LogError();

            var stopResult = await _backgroundJobsSetup.StopAsync(cancellationToken);
            stopResult.LogIfFailed();
        }
        finally
        {
            var notificationStop = await _notifications.StopAsync(CancellationToken.None);
            notificationStop.LogIfFailed();
        }
    }

    #endregion

    #region Private Methods

    private void TerminateApplication()
    {
        _log.Here().Fatal("An error occurred during the boot process, terminating application");
        lock (_stopGate)
            _fatalStartupError = true;
        _appLifetime.StopApplication();
    }

    private async Task OnStartedAsync()
    {
        _log.Here().Debug("Boot.OnStarted has been called");
        _notifications.TrackInstanceReady();

        var result = await Result.Try(
            async Task () =>
            {
                var migrationResult = await _commandExecutor.Send(
                    new MigrateLegacyArrSettingsCommand(),
                    _appLifetime.ApplicationStopping
                );
                migrationResult.LogIfFailed();

                var genreTypeRecalculationResult = await _commandExecutor.Send(
                    new RecalculatePlexGenreTypesCommand(),
                    _appLifetime.ApplicationStopping
                );
                genreTypeRecalculationResult.LogIfFailed();

                var integrationCheckResult = await _commandExecutor.Send(
                    new NotifyArrAppsOnStartupCommand(),
                    _appLifetime.ApplicationStopping
                );
                integrationCheckResult.LogIfFailed();

                await _notifications.CheckDestinationsOnStartupAsync(_appLifetime.ApplicationStopping);
            },
            exception =>
            {
                if (exception is OperationCanceledException && _appLifetime.ApplicationStopping.IsCancellationRequested)
                {
                    _log.Here().Debug("Boot.OnStarted was cancelled because application shutdown was requested");
                    return new ExceptionalError("Operation was cancelled", exception);
                }

                _log.Here().Error(exception, "Unexpected error while running post-startup tasks");
                return new ExceptionalError(exception);
            }
        );

        result.LogIfFailed();
    }

    private void OnStopping()
    {
        lock (_stopGate)
        {
            if (_shutdownStarted)
                return;

            _shutdownStarted = true;
            _notifications.TrackInstanceShutdownStarted(_fatalStartupError);
        }

        _log.Here().Debug("Boot.OnStopping has been called");

        // Perform on-stopping activities here
    }

    private void OnStopped()
    {
        _log.Here().Debug("Boot.OnStopped has been called");

        // Perform post-stopped activities here
        _log.Here().Information("Reaparr has been shutdown! R.I.P. ");
    }

    #endregion
}
