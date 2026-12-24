using Quartz;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class QueueDeletePlexServerJobCommandUnitTests : BaseCommandUnitTest<QueueDeletePlexServerJobCommand>
{
    private readonly PlexServerDeletionProgressStore _snapshots = new();

    public QueueDeletePlexServerJobCommandUnitTests()
    {
        SetupDependencies(builder => builder.RegisterInstance(_snapshots));
    }

    [Test]
    public async Task ShouldDeleteServerAndDirectRelatedData_WhenServerExists()
    {
        // Arrange
        await SetupDatabase(91301, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
            config.MovieCount = 1;
        });

        var dbContext = IDbContext;
        var servers = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var targetServerId = servers[0].Id;
        var otherServerId = servers[1].Id;
        var jobs = CaptureJobs(targetServerId);

        var targetConnectionIds = await dbContext
            .PlexServerConnections.Where(x => x.PlexServerId == targetServerId)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        var targetLibraryIds = await dbContext
            .PlexLibraries.Where(x => x.PlexServerId == targetServerId)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        var otherLibraryIds = await dbContext
            .PlexLibraries.Where(x => x.PlexServerId == otherServerId)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        var targetMovieDownloadId = Guid.Parse("91301000-0000-0000-0000-000000000001");
        var targetMovieFileDownloadId = Guid.Parse("91301000-0000-0000-0000-000000000002");
        var otherMovieDownloadId = Guid.Parse("91301000-0000-0000-0000-000000000003");
        var otherMovieFileDownloadId = Guid.Parse("91301000-0000-0000-0000-000000000004");
        var targetLibraryId = targetLibraryIds[0];
        var otherLibraryId = otherLibraryIds[0];

        dbContext.DownloadTaskMovie.Add(
            new DownloadTaskMovie
            {
                Id = targetMovieDownloadId,
                PlexApiRatingKey = 913011,
                Title = "Target server movie",
                FullTitle = "Target server movie",
                DownloadStatus = DownloadStatus.Queued,
                CreatedAt = DateTime.UtcNow,
                PlexServerId = targetServerId,
                PlexLibraryId = targetLibraryId,
                Year = 2026,
                DataReceived = 0,
                FileDataTransferred = 0,
                DataTotal = 0,
                DownloadSpeed = 0,
                FileTransferSpeed = 0,
                Children =
                [
                    new DownloadTaskMovieFile
                    {
                        Id = targetMovieFileDownloadId,
                        PlexApiRatingKey = 913011,
                        Title = "Target server movie file",
                        FullTitle = "Target server movie file",
                        DownloadStatus = DownloadStatus.Queued,
                        CreatedAt = DateTime.UtcNow,
                        PlexServerId = targetServerId,
                        PlexLibraryId = targetLibraryId,
                        PlexApiMediaId = 913012,
                        PlexApiPartId = 913013,
                        FileName = "target-server-movie.mkv",
                        FileLocationUrl = "/library/parts/913013/file.mkv",
                        HashId = "target-server-movie-hash",
                        VideoQuality = VideoQuality.FullHD,
                        DirectoryMeta = CreateDownloadTaskDirectory(),
                        DataReceived = 0,
                        DataTotal = 10,
                        DownloadSpeed = 0,
                        DirectDownloadSnapshot = null,
                        DownloadClientType = PlexDownloadClientType.Direct,
                        FileTransferSpeed = 0,
                        FileDataTransferred = 0,
                        TimeRemaining = 0,
                        DestinationFolderPathId = null,
                        Parent = null,
                        ParentId = targetMovieDownloadId,
                        Logs =
                        [
                            new DownloadTaskMovieFileLog
                            {
                                Status = DownloadStatus.Queued,
                                LogLevel = NotificationLevel.Information,
                                Message = "Target server download queued",
                                CreatedAt = DateTime.UtcNow,
                                DownloadTaskFileId = targetMovieFileDownloadId,
                                DownloadTaskMovieId = targetMovieDownloadId,
                            },
                        ],
                    },
                ],
            }
        );
        dbContext.DownloadTaskMovie.Add(
            new DownloadTaskMovie
            {
                Id = otherMovieDownloadId,
                PlexApiRatingKey = 913021,
                Title = "Other server movie",
                FullTitle = "Other server movie",
                DownloadStatus = DownloadStatus.Queued,
                CreatedAt = DateTime.UtcNow,
                PlexServerId = otherServerId,
                PlexLibraryId = otherLibraryId,
                Year = 2026,
                DataReceived = 0,
                FileDataTransferred = 0,
                DataTotal = 0,
                DownloadSpeed = 0,
                FileTransferSpeed = 0,
                Children =
                [
                    new DownloadTaskMovieFile
                    {
                        Id = otherMovieFileDownloadId,
                        PlexApiRatingKey = 913021,
                        Title = "Other server movie file",
                        FullTitle = "Other server movie file",
                        DownloadStatus = DownloadStatus.Queued,
                        CreatedAt = DateTime.UtcNow,
                        PlexServerId = otherServerId,
                        PlexLibraryId = otherLibraryId,
                        PlexApiMediaId = 913022,
                        PlexApiPartId = 913023,
                        FileName = "other-server-movie.mkv",
                        FileLocationUrl = "/library/parts/913023/file.mkv",
                        HashId = "other-server-movie-hash",
                        VideoQuality = VideoQuality.FullHD,
                        DirectoryMeta = CreateDownloadTaskDirectory(),
                        DataReceived = 0,
                        DataTotal = 10,
                        DownloadSpeed = 0,
                        DirectDownloadSnapshot = null,
                        DownloadClientType = PlexDownloadClientType.Direct,
                        FileTransferSpeed = 0,
                        FileDataTransferred = 0,
                        TimeRemaining = 0,
                        DestinationFolderPathId = null,
                        Parent = null,
                        ParentId = otherMovieDownloadId,
                    },
                ],
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        targetConnectionIds.ShouldNotBeEmpty();
        targetLibraryIds.ShouldNotBeEmpty();
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexServerId == targetServerId, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.DownloadTaskMovie.AnyAsync(x => x.Id == targetMovieDownloadId, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.DownloadTaskMovieFile.AnyAsync(x => x.Id == targetMovieFileDownloadId, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.DownloadTaskMovieFileLogs.AnyAsync(
                x => x.DownloadTaskMovieId == targetMovieDownloadId,
                CancellationToken
            )
        ).ShouldBeTrue();

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(targetServerId));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (
            await dbContext.PlexServers.IgnoreIsEnabledFilter().AnyAsync(x => x.Id == targetServerId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexServers.IgnoreQueryFilters().SingleAsync(x => x.Id == targetServerId, CancellationToken)
        ).DeletionState.ShouldBe(PlexServerDeletionState.Pending);
        (
            await dbContext.DownloadTaskMovie.AnyAsync(x => x.Id == targetMovieDownloadId, CancellationToken)
        ).ShouldBeTrue();
        (await dbContext.GetDownloadSnapshotByServerAsync(cancellationToken: CancellationToken))
            .Select(x => x.Id)
            .ShouldBe([otherServerId]);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(DeletePlexServerJob.GetJobKey(targetServerId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var duplicate = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(targetServerId));
        duplicate.IsSuccess.ShouldBeTrue();
        duplicate.Errors.Count.ShouldBe(0);
        var job = jobs.Single();
        job.JobType.ShouldBe(typeof(DeletePlexServerJob));
        job.JobDataMap.GetPayload<DeletePlexServerJobUpdateDTO>()
            .ShouldBe(new DeletePlexServerJobUpdateDTO(targetServerId, ServerName: servers[0].Name));
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(u =>
                        u.Data.Category == PlexServerDeletionCategory.Finalizing
                    )
                )
            )
            .Returns(resume.Task);
        var running = RunJobAsync(job, CancellationToken);
        try
        {
            running.IsCompleted.ShouldBeFalse();
            (await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(otherServerId);
            (
                await dbContext
                    .DownloadTaskMovie.Where(x => x.Id == otherMovieDownloadId)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
                        CancellationToken
                    )
            ).ShouldBe(1);
            (await dbContext.GetDownloadSnapshotByServerAsync(cancellationToken: CancellationToken))
                .Select(x => x.Id)
                .ShouldBe([otherServerId]);
        }
        finally
        {
            resume.SetResult();
        }
        var outcome = await running;
        outcome.Status.ShouldBe(JobStatus.Completed);
        (
            await dbContext.PlexServers.IgnoreQueryFilters().AnyAsync(x => x.Id == targetServerId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexServerConnections.AnyAsync(x => x.PlexServerId == targetServerId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexServerStatuses.AnyAsync(x => x.PlexServerId == targetServerId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexServerId == targetServerId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexLibraries.AnyAsync(x => x.PlexServerId == targetServerId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.DownloadTaskMovie.AnyAsync(x => x.Id == targetMovieDownloadId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.DownloadTaskMovieFile.AnyAsync(x => x.Id == targetMovieFileDownloadId, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.DownloadTaskMovieFileLogs.AnyAsync(
                x => x.DownloadTaskMovieId == targetMovieDownloadId,
                CancellationToken
            )
        ).ShouldBeFalse();
        (
            await dbContext.PlexServers.IgnoreIsEnabledFilter().AnyAsync(x => x.Id == otherServerId, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.DownloadTaskMovie.AnyAsync(x => x.Id == otherMovieDownloadId, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.DownloadTaskMovieFile.AnyAsync(x => x.Id == otherMovieFileDownloadId, CancellationToken)
        ).ShouldBeTrue();
    }

    [Test]
    [Arguments(249)]
    [Arguments(250)]
    [Arguments(251)]
    public async Task ShouldReportExactCommittedRowsAcrossBatchBoundary(int count)
    {
        // Arrange
        await SetupDatabase(91310, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = count;
        });
        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var jobs = CaptureJobs(server.Id);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));
        var outcome = await RunJobAsync(jobs.Single(), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        outcome.Status.ShouldBe(JobStatus.Completed);
        var update = outcome.CronUpdate.ShouldBeOfType<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>();
        update.Data.ShouldBe(
            new DeletePlexServerJobUpdateDTO(
                server.Id,
                count,
                count,
                server.Name,
                PlexServerDeletionCategory.Finalizing
            )
        );
        (await dbContext.PlexMovies.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldResumeRemainingMediaAfterRestart_WhenInterruptedBetweenBatches()
    {
        // Arrange
        await SetupDatabase(91304, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 251;
        });

        var dbContext = IDbContext;
        var server = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        var jobs = CaptureJobs(server.Id);
        var key = DeletePlexServerJob.GetJobKey(server.Id);
        Mock.Mock<IScheduler>().Setup(x => x.DeleteJob(key, CancellationToken)).ReturnsAsync(false);
        using var shutdown = new CancellationTokenSource();
        var firstBatch = new DeletePlexServerJobUpdateDTO(
            server.Id,
            250,
            251,
            server.Name,
            PlexServerDeletionCategory.Movies
        );
        var hub = Mock.Mock<IProgressHubService>();
        hub.Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(u => u.Data == firstBatch)
                )
            )
            .Callback(shutdown.Cancel)
            .Returns(Task.CompletedTask);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await RunJobAsync(jobs.Single(), shutdown.Token)).Status.ShouldBe(JobStatus.Cancelled);
        hub.Verify(
            x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(u => u.Data == firstBatch)
                ),
            Times.Once()
        );
        (await dbContext.PlexMovies.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.PlexServers.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).DeletionState.ShouldBe(
            PlexServerDeletionState.Deleting
        );
        var recovery = await Mock.Create<RecoverInterruptedPlexServerDeletionsCommandHandler>()
            .ExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand(), CancellationToken);
        recovery.IsSuccess.ShouldBeTrue();
        jobs.Count.ShouldBe(2);
        var progress = new List<DeletePlexServerJobUpdateDTO>();
        hub.Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>()))
            .Callback<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(update => progress.Add(update.Data))
            .Returns(Task.CompletedTask);
        (await RunJobAsync(jobs[1], CancellationToken)).Status.ShouldBe(JobStatus.Completed);
        (await dbContext.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        progress.ShouldContain(
            new DeletePlexServerJobUpdateDTO(server.Id, 0, 1, server.Name, PlexServerDeletionCategory.Movies)
        );
        progress
            .Last()
            .ShouldBe(
                new DeletePlexServerJobUpdateDTO(server.Id, 1, 1, server.Name, PlexServerDeletionCategory.Finalizing)
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldDeleteServer_WhenServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(91302, config => config.PlexServerCount = 1);

        var dbContext = IDbContext;
        await dbContext.PlexServers.ExecuteUpdateAsync(x => x.SetProperty(s => s.IsEnabled, false), CancellationToken);
        var server = await dbContext.PlexServers.IgnoreIsEnabledFilter().SingleAsync(CancellationToken);
        server.IsEnabled.ShouldBeFalse();
        var jobs = CaptureJobs(server.Id);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await dbContext.PlexServers.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await RunJobAsync(jobs.Single(), CancellationToken)).Status.ShouldBe(JobStatus.Completed);
        (await dbContext.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldSucceedWithoutPublishingChanges_WhenServerIsAlreadyGone()
    {
        // Arrange
        await SetupDatabase(91303, config => config.PlexServerCount = 0);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(9999));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
    }

    [Test]
    public async Task ShouldRefreshClientsAndRebuild_WhenDisconnectedAfterClaimingServerWithoutLibraries()
    {
        // Arrange
        await SetupDatabase(91305, config => config.PlexServerCount = 1);
        var db = IDbContext;
        var server = await db.PlexServers.IgnoreIsEnabledFilter().SingleAsync(CancellationToken);
        await db.PlexLibraries.IgnoreIsEnabledFilter().ExecuteDeleteAsync(CancellationToken);
        using var request = new CancellationTokenSource();
        var jobs = CaptureJobs(server.Id, request.Cancel);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await Mock.Create<QueueDeletePlexServerJobCommandHandler>()
            .ExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id), request.Token);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        request.IsCancellationRequested.ShouldBeTrue();
        (await db.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).DeletionState.ShouldBe(
            PlexServerDeletionState.Pending
        );
        (await RunJobAsync(jobs.Single(), CancellationToken)).Status.ShouldBe(JobStatus.Completed);
        (await db.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<INotificationHubService>()
            .Verify(
                x =>
                    x.SendRefreshNotificationAsync(
                        It.Is<List<RefreshDataType>>(types =>
                            types.Contains(RefreshDataType.PlexServer)
                            && types.Contains(RefreshDataType.PlexLibrary)
                            && types.Contains(RefreshDataType.DownloadTasks)
                        )
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), CancellationToken.None), Times.Once());
    }

    [Test]
    public async Task ShouldKeepPartialCacheHiddenUntilRetrySucceeds_WhenServerDeleteFails()
    {
        // Arrange
        await SetupDatabase(91306, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var episodes = await db.PlexTvShowEpisodes.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        episodes.Count.ShouldBe(2);
        var jobs = CaptureJobs(serverId);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.Errors.Single().Message.Contains("delete failed")),
                    Mode.WaitForAll,
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var table = db.Model.FindEntityType(typeof(PlexTvShowSeason))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectDelete BEFORE DELETE ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'delete failed'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(serverId));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var outcome = await RunJobAsync(jobs.Single(), CancellationToken);
        outcome.Status.ShouldBe(JobStatus.Failed);
        outcome.ErrorSummary.ShouldNotBeNull().ShouldContain("delete failed");
        (await db.PlexServers.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).DeletionState.ShouldBe(
            PlexServerDeletionState.Failed
        );
        (await db.PlexTvShowEpisodes.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexTvShowSeason.AnyAsync(CancellationToken)).ShouldBeTrue();
        (await db.PlexLibraries.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexLibraries.IgnoreQueryFilters().SingleAsync(CancellationToken)).PlexServerId.ShouldBe(serverId);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Once());

        var recovery = await Mock.Create<RecoverInterruptedPlexServerDeletionsCommandHandler>()
            .ExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand(), CancellationToken);
        recovery.IsSuccess.ShouldBeTrue();
        jobs.Count.ShouldBe(1);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectDelete", CancellationToken);
        var retry = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(serverId));
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.Count.ShouldBe(0);
        (await db.PlexServers.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexLibraries.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await RunJobAsync(jobs[1], CancellationToken)).Status.ShouldBe(JobStatus.Completed);
        (await db.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexLibraries.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RefreshLibraryMediaCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldWaitForRunningSyncAndRejectNewAdmissionsBeforeDeletingMedia()
    {
        // Arrange
        await SetupDatabase(91311, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var db = IDbContext;
        var library = await db.PlexLibraries.WhereCanSync(db).SingleAsync(CancellationToken);
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexLibraryId = library.Id,
                PlexServerId = library.PlexServerId,
                Priority = 1,
                Status = LibrarySyncJobStatus.Processing,
                CreatedAt = DateTime.UtcNow,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var jobs = CaptureJobs(library.PlexServerId);
        var drained = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(library.Id)).Returns(drained.Task);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var queued = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(library.PlexServerId));
        var running = RunJobAsync(jobs.Single(), CancellationToken);

        // Assert
        queued.IsSuccess.ShouldBeTrue();
        queued.Errors.Count.ShouldBe(0);
        try
        {
            (await db.PlexLibraries.WhereCanSync(db).AnyAsync(CancellationToken)).ShouldBeFalse();
            (
                await db.LibrarySyncJobQueues.IgnoreIsEnabledFilter().WhereCanSync(db).AnyAsync(CancellationToken)
            ).ShouldBeFalse();
            (await db.PlexMovies.CountAsync(CancellationToken)).ShouldBe(1);
        }
        finally
        {
            drained.SetResult(Result.Ok());
        }
        (await running).Status.ShouldBe(JobStatus.Completed);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(new CancelLibrarySyncJobCommand(library.Id), CancellationToken), Times.Once());
        (await db.PlexMovies.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldKeepIndependentProgressAndReleaseWriterBetweenBatches_WhenDeletingLargeAndSmallServers()
    {
        // Arrange
        await SetupDatabase(91309, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var first = servers[0];
        var second = servers[1];
        var movie = db.Model.FindEntityType(typeof(PlexMovie))!;
        var columns = movie.GetProperties().Where(x => !x.IsPrimaryKey()).Select(x => $"\"{x.GetColumnName()}\"");
        var fields = string.Join(", ", columns);
        var seed = $$"""
            WITH RECURSIVE copies(n) AS (VALUES(1) UNION ALL SELECT n+1 FROM copies LIMIT 199999),
                original AS (SELECT {{fields}} FROM "{{movie.GetTableName()}}" WHERE PlexServerId = {0} LIMIT 1)
            INSERT INTO "{{movie.GetTableName()}}" ({{fields}}) SELECT original.* FROM original CROSS JOIN copies
            """;
        await db.Database.ExecuteSqlRawAsync(seed, [first.Id], CancellationToken);
        var large = CaptureJobs(first.Id);
        var small = CaptureJobs(second.Id);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(u =>
                        u.Data.PlexServerId == first.Id && u.Data.DeletedCount == 250
                    )
                )
            )
            .Returns(() =>
            {
                paused.TrySetResult();
                return resume.Task;
            });

        // Act
        var firstQueued = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(first.Id));
        var running = RunJobAsync(large.Single(), CancellationToken);

        // Assert
        firstQueued.IsSuccess.ShouldBeTrue();
        firstQueued.Errors.Count.ShouldBe(0);
        try
        {
            await Task.WhenAny(paused.Task, running);
            paused.Task.IsCompleted.ShouldBeTrue();
            var secondQueued = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(second.Id));
            secondQueued.IsSuccess.ShouldBeTrue();
            secondQueued.Errors.Count.ShouldBe(0);
            (await RunJobAsync(small.Single(), CancellationToken)).Status.ShouldBe(JobStatus.Completed);
            _snapshots
                .Get(large.Single().Key.Name)
                .ShouldBe(
                    new DeletePlexServerJobUpdateDTO(
                        first.Id,
                        250,
                        200000,
                        first.Name,
                        PlexServerDeletionCategory.Movies
                    )
                );
            (await db.PlexMovies.CountAsync(CancellationToken)).ShouldBe(199750);
        }
        finally
        {
            resume.SetResult();
        }
        var outcome = await running;
        outcome.Status.ShouldBe(JobStatus.Completed);
        var update = outcome.CronUpdate.ShouldBeOfType<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>();
        update.Data.DeletedCount.ShouldBe(200000);
        _snapshots.Get(large.Single().Key.Name).ShouldBeNull();
        (await db.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldNotConfirmAnotherRequestsTentativeClaimBeforeScheduling()
    {
        // Arrange
        await SetupDatabase(91311, config => config.PlexServerCount = 1);
        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var jobs = CaptureJobs(server.Id);
        await dbContext.PlexServers.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Pending),
            CancellationToken
        );

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.HasStatusCode(StatusCodes.Status409Conflict).ShouldBeTrue();
        jobs.ShouldBeEmpty();
        (await dbContext.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).DeletionState.ShouldBe(
            PlexServerDeletionState.Pending
        );
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldResumeOnlyMissingDeletionJobs_WhenRetryingDeletingServer(bool live, bool unavailable)
    {
        await SetupDatabase(91312, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var key = DeletePlexServerJob.GetJobKey(server.Id);
        var jobs = CaptureJobs(server.Id);
        var scheduler = Mock.Mock<IScheduler>();
        if (unavailable)
            scheduler
                .Setup(x => x.Exists(key, CancellationToken.None))
                .ThrowsAsync(new InvalidOperationException("scheduler unavailable"));
        else
            scheduler.Setup(x => x.Exists(key, CancellationToken.None)).ReturnsAsync(live);
        (
            await db.PlexServers.ExecuteUpdateAsync(
                s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Deleting),
                CancellationToken
            )
        ).ShouldBe(1);
        (await db.PlexServers.AnyAsync(CancellationToken)).ShouldBeFalse();

        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        result.IsSuccess.ShouldBe(!unavailable);
        scheduler.Verify(x => x.Exists(key, CancellationToken.None), Times.Once());
        (await db.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).DeletionState.ShouldBe(
            PlexServerDeletionState.Deleting
        );
        if (unavailable)
            result.Errors.Single().Message.ShouldContain("scheduler unavailable");
        else
            result.Errors.ShouldBeEmpty();
        if (live || unavailable)
        {
            jobs.ShouldBeEmpty();
            return;
        }
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        (await RunJobAsync(jobs.Single(), CancellationToken)).Status.ShouldBe(JobStatus.Completed);
        (await db.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldReleaseClaimAndReturnError_WhenSchedulerRejectsDeletion()
    {
        // Arrange
        await SetupDatabase(91307, config => config.PlexServerCount = 1);
        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(DeletePlexServerJob.GetJobKey(server.Id), CancellationToken.None))
            .ThrowsAsync(new InvalidOperationException("scheduler unavailable"))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].Message.ShouldContain("scheduler unavailable");
        (await dbContext.PlexServers.SingleAsync(CancellationToken)).Id.ShouldBe(server.Id);
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldRejectInvalidPlexServerId_WhenValidatingCommand()
    {
        // Arrange
        var command = new QueueDeletePlexServerJobCommand(0);

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<IScheduler>().Verify(x => x.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    private static DownloadTaskDirectory CreateDownloadTaskDirectory() =>
        new()
        {
            DownloadRootPath = "/downloads",
            DestinationRootPath = "/media/movies",
            MovieFolder = "Movie",
            TvShowFolder = string.Empty,
            SeasonFolder = string.Empty,
            MusicArtistFolder = string.Empty,
            MusicAlbumFolder = string.Empty,
            PhotoFolder = string.Empty,
            OtherVideoFolder = string.Empty,
            KeepCompletedInDownloadFolder = false,
        };

    private List<IJobDetail> CaptureJobs(int serverId, Action? accepted = null)
    {
        var jobs = new List<IJobDetail>();
        var key = DeletePlexServerJob.GetJobKey(serverId);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.Exists(key, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job => job.Key.Equals(key)),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(key)),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<IJobDetail, ITrigger, ScheduleJobOptions, CancellationToken>(
                (job, _, _, _) =>
                {
                    jobs.Add(job);
                    accepted?.Invoke();
                }
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow));
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>()))
            .Returns(Task.CompletedTask);
        return jobs;
    }

    private async Task<BackgroundJobResult> RunJobAsync(IJobDetail job, CancellationToken token)
    {
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(job);
        context.SetupGet(x => x.MergedJobDataMap).Returns(job.JobDataMap);
        context.SetupGet(x => x.FireInstanceId).Returns(job.Key.Name);
        context.SetupGet(x => x.FireTimeUtc).Returns(DateTimeOffset.UtcNow);
        context.SetupProperty(x => x.Result);
        await Mock.Create<DeletePlexServerJob>().Execute(context.Object, token);
        return context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
    }
}
