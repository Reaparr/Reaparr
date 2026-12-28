using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Quartz;
using Reaparr.Application;
using Reaparr.Application.Contracts;
using Reaparr.FileSystem.Contracts;

namespace Reaparr.AppHost.UnitTests;

public class BootUnitTests : BaseUnitTest<Boot>
{
    [Test]
    public async Task ShouldRunGenreTypeRecalculationAfterLegacyIntegrationMigration()
    {
        // Arrange
        using var applicationStarted = new CancellationTokenSource();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sequence = new MockSequence();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(applicationStarted.Token);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<INotificationIntegration>()
            .InSequence(sequence)
            .Setup(x => x.TrackInstanceReady())
            .Returns(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<MigrateLegacyArrSettingsCommand>(), CancellationToken.None))
            .ReturnsAsync(Result.Fail("Import failed"))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecalculatePlexGenreTypesCommand>(), CancellationToken.None))
            .ReturnsAsync(Result.Ok(new PlexGenreTypeRecalculationResult(0, 0)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<NotifyArrAppsOnStartupCommand>(), CancellationToken.None))
            .ReturnsAsync(Result.Fail("Arr check failed"))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .InSequence(sequence)
            .Setup(x => x.CheckDestinationsOnStartupAsync(CancellationToken.None))
            .Callback(() => completed.SetResult())
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        _ = Sut;
        await applicationStarted.CancelAsync();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldCleanUpInterruptedLibrarySyncsBeforeStartingBackgroundJobs(bool newInstallation)
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = true);
        var sequence = new MockSequence();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(newInstallation))
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .InSequence(sequence)
            .Setup(x => x.InitializeAsync())
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .InSequence(sequence)
            .Setup(x => x.SetupAsync(CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .InSequence(sequence)
            .Setup(x => x.Setup(CancellationToken.None))
            .Returns(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IBackgroundJobsSetup>()
            .InSequence(sequence)
            .Setup(x => x.SetupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        if (newInstallation)
            Mock.Mock<ITelemetry>().InSequence(sequence).Setup(x => x.InstallationCompleted());

        // Act
        await Sut.StartAsync(CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().Verify(x => x.InstallationCompleted(), newInstallation ? Times.Once() : Times.Never());
        Mock.Mock<INotificationIntegration>().Verify(x => x.SetupAsync(CancellationToken), Times.Once());
        Mock.Mock<INotificationIntegration>().Verify(x => x.TrackInstanceReady(), Times.Never());
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<IBackgroundJobsSetup>().Verify();
        Mock.Mock<IHostApplicationLifetime>().Verify(x => x.StopApplication(), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadQueue>()
            .Verify(x => x.CheckDownloadQueueForAllServers(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldCompleteStartupWithoutStoppingApplication_WhenRunningAsDefaultLinuxServerAccount911And1001()
    {
        // Arrange
        SetAppRuntimeInfo(x =>
        {
            x.IsIntegrationTestMode = true;
            // The LinuxServer image ships abc with these IDs before any runtime remapping.
            x.PUID = 911;
            x.PGID = 1001;
        });

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(false))
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Setup(x => x.InitializeAsync()).Returns(Task.CompletedTask).Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.SetupAsync(CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .Setup(x => x.Setup(CancellationToken.None))
            .Returns(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IBackgroundJobsSetup>()
            .Setup(x => x.SetupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(CancellationToken);

        // Assert
        Mock.Mock<IHostApplicationLifetime>().Verify(x => x.StopApplication(), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<IBackgroundJobsSetup>().Verify();
    }

    [Test]
    public async Task ShouldStopBeforeInitializingServices_WhenDefaultUserSetupFails()
    {
        // Arrange
        using var started = new CancellationTokenSource();
        var lifetime = Mock.Mock<IHostApplicationLifetime>();
        lifetime.SetupGet(x => x.ApplicationStarted).Returns(started.Token);
        lifetime.SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        lifetime.SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        lifetime.Setup(x => x.StopApplication()).Verifiable(Times.Once());
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<bool>("Unable to create the app user"))
            .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(CancellationToken);
        await started.CancelAsync();

        // Assert
        lifetime.Verify();
        commands.Verify();
        commands.VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify(x => x.InitializeAsync(), Times.Never());
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadQueue>().VerifyNoOtherCalls();
        Mock.Mock<IBackgroundJobsSetup>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldStopBeforeStartingQueues_WhenInterruptedDownloadRecoveryFails(bool cancelled)
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);
        using var started = new CancellationTokenSource();
        using var stopping = new CancellationTokenSource();
        var stoppingToken = stopping.Token;
        var startupToken = CancellationToken;
        var recovery = cancelled
            ? ResultExtensions.TaskIsCancelled(nameof(RecoverInterruptedDownloadsCommand))
            : Result.Fail("An interrupted move was not reset");
        var lifetime = Mock.Mock<IHostApplicationLifetime>();
        lifetime.SetupGet(x => x.ApplicationStarted).Returns(started.Token);
        lifetime.SetupGet(x => x.ApplicationStopping).Returns(stoppingToken);
        lifetime.SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        var sequence = new MockSequence();
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), startupToken))
            .ReturnsAsync(Result.Ok(true))
            .Verifiable(Times.Once());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .InSequence(sequence)
            .Setup(x => x.SetupAsync(startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var queue = Mock.Mock<IDownloadQueue>();
        queue.InSequence(sequence).Setup(x => x.Setup(stoppingToken)).Returns(Result.Ok()).Verifiable(Times.Once());
        commands
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), startupToken))
            .ReturnsAsync(recovery)
            .Verifiable(Times.Once());
        lifetime
            .InSequence(sequence)
            .Setup(x => x.StopApplication())
            .Callback(stopping.Cancel)
            .Verifiable(Times.Once());
        notifications.Setup(x => x.TrackInstanceShutdownStarted(true)).Returns(true).Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(startupToken);
        await started.CancelAsync();

        // Assert
        stopping.IsCancellationRequested.ShouldBeTrue();
        lifetime.Verify(x => x.StopApplication(), Times.Once());
        commands.Verify(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), startupToken), Times.Once());
        Mock.Mock<ITelemetry>().Verify(x => x.InstallationCompleted(), Times.Never());
        commands.Verify(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), startupToken), Times.Once());
        commands.VerifyNoOtherCalls();
        queue.Verify(x => x.Setup(stoppingToken), Times.Once());
        queue.VerifyNoOtherCalls();
        notifications.Verify(x => x.SetupAsync(startupToken), Times.Once());
        notifications.Verify(x => x.TrackInstanceShutdownStarted(true), Times.Once());
        notifications.VerifyNoOtherCalls();
        Mock.Mock<IBackgroundJobsSetup>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldStopApplicationBeforeStartingBackgroundJobs_WhenLibrarySyncCleanupFails(bool cancelled)
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);
        var cleanup = cancelled
            ? ResultExtensions.TaskIsCancelled(nameof(CleanupLibrarySyncJobQueueCommand))
            : Result.Fail("cleanup failed");
        var sequence = new MockSequence();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<INotificationIntegration>().Setup(x => x.SetupAsync(CancellationToken)).ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(false))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .InSequence(sequence)
            .Setup(x => x.Setup(CancellationToken.None))
            .Returns(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), CancellationToken))
            .ReturnsAsync(cleanup)
            .Verifiable(Times.Once());
        Mock.Mock<IHostApplicationLifetime>()
            .InSequence(sequence)
            .Setup(x => x.StopApplication())
            .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<IHostApplicationLifetime>().Verify();
        Mock.Mock<IBackgroundJobsSetup>().Verify(x => x.SetupAsync(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadQueue>()
            .Verify(x => x.CheckDownloadQueueForAllServers(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldStopApplicationBeforeStartingBackgroundJobs_WhenPlexServerDeletionRecoveryFails(
        bool cancelled
    )
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);
        var startupToken = CancellationToken;
        var recovery = cancelled
            ? ResultExtensions.TaskIsCancelled(nameof(RecoverInterruptedPlexServerDeletionsCommand))
            : Result.Fail("recovery failed");
        var sequence = new MockSequence();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<INotificationIntegration>().Setup(x => x.SetupAsync(startupToken)).ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), startupToken))
            .ReturnsAsync(Result.Ok(false))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .InSequence(sequence)
            .Setup(x => x.Setup(CancellationToken.None))
            .Returns(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), startupToken))
            .ReturnsAsync(recovery)
            .Verifiable(Times.Once());
        Mock.Mock<IHostApplicationLifetime>()
            .InSequence(sequence)
            .Setup(x => x.StopApplication())
            .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(startupToken);

        // Assert
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<IHostApplicationLifetime>().Verify();
        Mock.Mock<IBackgroundJobsSetup>().Verify(x => x.SetupAsync(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadQueue>()
            .Verify(x => x.CheckDownloadQueueForAllServers(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldKickQueuedLibrarySyncsAfterStartingBackgroundJobs()
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);
        var sequence = new MockSequence();

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<INotificationIntegration>().Setup(x => x.SetupAsync(CancellationToken)).ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(false));
        Mock.Mock<IDownloadQueue>()
            .InSequence(sequence)
            .Setup(x => x.Setup(CancellationToken.None))
            .Returns(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<IBackgroundJobsSetup>()
            .InSequence(sequence)
            .Setup(x => x.SetupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<IDownloadQueue>()
            .InSequence(sequence)
            .Setup(x => x.CheckDownloadQueueForAllServers(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<IMoveDownloadFileQueue>()
            .InSequence(sequence)
            .Setup(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Once
            );
        Mock.Mock<IDownloadQueue>()
            .Verify(x => x.CheckDownloadQueueForAllServers(It.IsAny<CancellationToken>()), Times.Once);
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished, true)]
    [Arguments(DownloadStatus.AutoMovePaused, true)]
    [Arguments(DownloadStatus.MovePaused, false)]
    [Arguments(DownloadStatus.MoveError, false)]
    public async Task ShouldReconcileReadyToMoveFilesAfterBackgroundJobsAreReady_OnNormalStartup(
        DownloadStatus status,
        bool shouldSchedule
    )
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);
        await SetupDatabase(58123, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
            config.MovieDownloadTasksCount = 3;
        });

        var dbContext = IDbContext;
        var files = await dbContext
            .DownloadTaskMovieFile.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(3);
        files[0].DownloadStatus = status;
        files[1].DownloadStatus = DownloadStatus.Completed;
        files[2].DownloadStatus = DownloadStatus.Paused;
        await dbContext.SaveChangesAsync(CancellationToken);
        var expected = files.Select(x => (x.Id, x.ParentId, x.DownloadStatus)).ToArray();
        var expectedKey = files[0].ToKey();
        var startupToken = CancellationToken;
        var sequence = new MockSequence();

        SetupDependencies(builder =>
            builder.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>().SingleInstance()
        );

        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<INotificationIntegration>().Setup(x => x.SetupAsync(startupToken)).ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), startupToken))
            .ReturnsAsync(Result.Ok(false))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .Setup(x => x.Setup(CancellationToken.None))
            .Returns(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .Setup(x => x.CheckDownloadQueueForAllServers(startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IBackgroundJobsSetup>()
            .InSequence(sequence)
            .Setup(x => x.SetupAsync(startupToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        if (shouldSchedule)
            moves
                .InSequence(sequence)
                .Setup(x => x.StartMoveDownloadFileJob(expectedKey, startupToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(startupToken);

        // Assert
        moves.Verify(
            x => x.StartMoveDownloadFileJob(expectedKey, startupToken),
            shouldSchedule ? Times.Once() : Times.Never()
        );
        moves.VerifyNoOtherCalls();
        var after = await dbContext.DownloadTaskMovieFile.AsNoTracking().OrderBy(x => x.Id).ToListAsync(startupToken);
        after.Select(x => (x.Id, x.ParentId, x.DownloadStatus)).ShouldBe(expected);
        Mock.Mock<IHostApplicationLifetime>().Verify(x => x.StopApplication(), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<IBackgroundJobsSetup>().Verify(x => x.SetupAsync(startupToken), Times.Once());
    }

    [Test]
    public async Task ShouldStopApplication_WhenBackgroundJobsSetupFails()
    {
        // Arrange
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);

        using var started = new CancellationTokenSource();
        using var stopping = new CancellationTokenSource();
        var stoppingToken = stopping.Token;
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStarted).Returns(started.Token);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(stopping.Token);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        Mock.Mock<IHostApplicationLifetime>()
            .Setup(x => x.StopApplication())
            .Callback(stopping.Cancel)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>().Setup(x => x.SetupAsync(CancellationToken)).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackInstanceShutdownStarted(true))
            .Returns(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CreateDefaultAppUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(false))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedDownloadsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CleanupLibrarySyncJobQueueCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<RecoverInterruptedPlexServerDeletionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>().Setup(x => x.Setup(stoppingToken)).Returns(Result.Ok()).Verifiable(Times.Once());
        Mock.Mock<IBackgroundJobsSetup>()
            .Setup(x => x.SetupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("Background jobs setup failed"))
            .Verifiable(Times.Once());

        // Act
        await Sut.StartAsync(CancellationToken);
        await started.CancelAsync();

        // Assert
        Mock.Mock<IHostApplicationLifetime>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().Verify(x => x.TrackInstanceReady(), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<IDownloadQueue>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
        Mock.Mock<IBackgroundJobsSetup>().Verify();
    }

    [Test]
    public async Task ShouldWaitForInterruptedMovesBeforePausingDownloads_WhenHostStops()
    {
        // Arrange
        var token = CancellationToken;
        var lifetime = Mock.Mock<IHostApplicationLifetime>();
        lifetime.SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        lifetime.SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        lifetime.SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        var move = new JobKey("move", nameof(JobTypes.MoveDownloadFileJob));
        var download = new JobKey("download", nameof(JobTypes.DownloadJob));
        var moving = new FireInstance(
            "moving",
            new TriggerKey("move"),
            move,
            "local",
            FireInstanceState.Executing,
            DateTimeOffset.UnixEpoch,
            null,
            null
        );
        var downloading = new FireInstance(
            "downloading",
            new TriggerKey("download"),
            download,
            "local",
            FireInstanceState.Executing,
            DateTimeOffset.UnixEpoch,
            null,
            null
        );
        var drained = new TaskCompletionSource<PagedResult<FireInstance>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sequence = new MockSequence();
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .InSequence(sequence)
            .Setup(x => x.TrackInstanceShutdownStarted(false))
            .Returns(true)
            .Verifiable(Times.Once());
        var queue = Mock.Mock<IDownloadQueue>();
        queue
            .InSequence(sequence)
            .Setup(x => x.WaitForShutdownAsync(token))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .InSequence(sequence)
            .Setup(x => x.Standby(token))
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("local")
            .Verifiable(Times.Exactly(2));
        scheduler
            .InSequence(sequence)
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q =>
                        q.SchedulerInstanceId == "local" && q.State == FireInstanceState.Executing
                    ),
                    token
                )
            )
            .ReturnsAsync(new PagedResult<FireInstance>([downloading, moving], false))
            .Verifiable(Times.Once());
        scheduler
            .InSequence(sequence)
            .Setup(x => x.InterruptFireInstance(moving.FireInstanceId, token))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        scheduler
            .InSequence(sequence)
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q =>
                        q.SchedulerInstanceId == "local" && q.State == FireInstanceState.Executing
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(() =>
            {
                waiting.SetResult();
                return new ValueTask<PagedResult<FireInstance>>(drained.Task);
            })
            .Verifiable(Times.Once());
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .InSequence(sequence)
            .Setup(x => x.Send(It.IsAny<AutoPauseActiveDownloadsCommand>(), token))
            .ReturnsAsync(Result.Fail("pause failed"))
            .Verifiable(Times.Once());
        var jobs = Mock.Mock<IBackgroundJobsSetup>();
        jobs.InSequence(sequence).Setup(x => x.StopAsync(token)).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        notifications
            .InSequence(sequence)
            .Setup(x => x.StopAsync(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var stop = Sut.StopAsync(token);
        try
        {
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(2));
            commands.VerifyNoOtherCalls();
            jobs.VerifyNoOtherCalls();
            notifications.Verify(x => x.StopAsync(It.IsAny<CancellationToken>()), Times.Never());
        }
        finally
        {
            drained.TrySetResult(new PagedResult<FireInstance>([downloading], false));
        }
        await stop.WaitAsync(TimeSpan.FromSeconds(2));

        // Assert
        scheduler.Verify(x => x.InterruptFireInstance(moving.FireInstanceId, token), Times.Once());
        scheduler.Verify(
            x => x.InterruptFireInstance(downloading.FireInstanceId, It.IsAny<CancellationToken>()),
            Times.Never()
        );
        scheduler.Verify();
        scheduler.Verify(x => x.Standby(token), Times.Once());
        queue.Verify(x => x.WaitForShutdownAsync(token), Times.Once());
        commands.Verify(x => x.Send(It.IsAny<AutoPauseActiveDownloadsCommand>(), token), Times.Once());
        jobs.Verify(x => x.StopAsync(token), Times.Once());
        notifications.Verify(x => x.StopAsync(CancellationToken.None), Times.Once());
        notifications.Verify(x => x.TrackInstanceShutdownStarted(false), Times.Once());
    }

    [Test]
    public async Task ShouldFlushNotificationsOnce_WhenShutdownIsCancelledWhileDrainingTheQueue()
    {
        // Arrange
        using var shutdown = new CancellationTokenSource();
        var token = shutdown.Token;
        var lifetime = Mock.Mock<IHostApplicationLifetime>();
        lifetime.SetupGet(x => x.ApplicationStarted).Returns(CancellationToken.None);
        lifetime.SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        lifetime.SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications.Setup(x => x.TrackInstanceShutdownStarted(false)).Returns(true).Verifiable(Times.Once());
        notifications
            .Setup(x => x.StopAsync(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var queue = Mock.Mock<IDownloadQueue>();
        queue
            .Setup(x => x.WaitForShutdownAsync(token))
            .Callback(shutdown.Cancel)
            .Returns(() => Task.FromCanceled(token))
            .Verifiable(Times.Once());

        // Act
        var boot = Sut;
        var stop = boot.StopAsync(token);
        var error = await Should.ThrowAsync<OperationCanceledException>(() => stop);

        // Assert
        error.CancellationToken.ShouldBe(token);
        boot.StopAsync(CancellationToken.None).ShouldBeSameAs(stop);
        queue.Verify();
        notifications.Verify();
        notifications.VerifyNoOtherCalls();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IBackgroundJobsSetup>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRunShutdownPipelineOnce_WhenHostStopsConcurrently(bool hostSignalsFirst)
    {
        // Arrange
        var lifetime = Mock.Mock<IHostApplicationLifetime>();
        using var started = new CancellationTokenSource();
        using var stopping = new CancellationTokenSource();
        var stoppingToken = stopping.Token;
        lifetime.SetupGet(x => x.ApplicationStarted).Returns(started.Token);
        lifetime.SetupGet(x => x.ApplicationStopping).Returns(stopping.Token);
        lifetime.SetupGet(x => x.ApplicationStopped).Returns(CancellationToken.None);
        var startupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStartup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(It.IsAny<MigrateLegacyArrSettingsCommand>(), stoppingToken))
            .Returns(async () =>
            {
                startupEntered.SetResult();
                await releaseStartup.Task;
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        commands
            .Setup(x => x.Send(It.IsAny<RecalculatePlexGenreTypesCommand>(), stoppingToken))
            .ReturnsAsync(Result.Ok(new PlexGenreTypeRecalculationResult(0, 0)))
            .Verifiable(Times.Once());
        commands
            .Setup(x => x.Send(It.IsAny<NotifyArrAppsOnStartupCommand>(), stoppingToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var queueStopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseQueue = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = Mock.Mock<IDownloadQueue>();
        queue
            .Setup(x => x.WaitForShutdownAsync(CancellationToken.None))
            .Returns(() =>
            {
                queueStopping.SetResult();
                return releaseQueue.Task;
            })
            .Verifiable(Times.Once());
        var standbyStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStandby = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.Standby(CancellationToken.None))
            .Returns(() =>
            {
                standbyStarted.SetResult();
                return new ValueTask(releaseStandby.Task);
            })
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("boot-shutdown-test");
        scheduler
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken.None))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<AutoPauseActiveDownloadsCommand>(), CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        var notifications = Mock.Mock<INotificationIntegration>();
        notifications.Setup(x => x.TrackInstanceReady()).Returns(true).Verifiable(Times.Once());
        notifications
            .Setup(x => x.CheckDestinationsOnStartupAsync(stoppingToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var shutdown = new MockSequence();
        notifications
            .InSequence(shutdown)
            .Setup(x => x.TrackInstanceShutdownStarted(false))
            .Returns(true)
            .Verifiable(Times.Once());
        Mock.Mock<IBackgroundJobsSetup>()
            .InSequence(shutdown)
            .Setup(x => x.StopAsync(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        notifications
            .InSequence(shutdown)
            .Setup(x => x.StopAsync(CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var boot = Sut;
        await started.CancelAsync();
        await startupEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (hostSignalsFirst)
        {
            await stopping.CancelAsync();
            notifications.Verify(x => x.TrackInstanceShutdownStarted(false), Times.Once());
        }
        var firstStop = boot.StopAsync(CancellationToken.None);
        if (!hostSignalsFirst)
            await stopping.CancelAsync();
        try
        {
            scheduler.Verify(x => x.Standby(CancellationToken.None), Times.Never());
        }
        finally
        {
            releaseStartup.TrySetResult();
        }
        try
        {
            await queueStopping.Task.WaitAsync(TimeSpan.FromSeconds(2));
            scheduler.Verify(x => x.Standby(CancellationToken.None), Times.Never());
        }
        finally
        {
            releaseQueue.TrySetResult();
        }

        await standbyStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var secondStop = boot.StopAsync(CancellationToken.None);
        secondStop.ShouldBeSameAs(firstStop);
        releaseStandby.SetResult();
        await Task.WhenAll(firstStop, secondStop);

        // Assert
        scheduler.Verify();
        queue.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IBackgroundJobsSetup>().Verify();
        notifications.Verify();
    }
}
