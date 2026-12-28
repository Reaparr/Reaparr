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
        var pendingKey = DeletePlexServerJob.GetJobKey(targetServerId);
        Mock.Mock<IScheduler>().Setup(x => x.Exists(pendingKey, CancellationToken)).ReturnsAsync(true);
        var trigger = new TriggerHeader(
            new TriggerKey(pendingKey.Name, pendingKey.Group),
            pendingKey,
            null,
            "SIMPLE",
            TriggerState.Normal,
            DateTimeOffset.UnixEpoch,
            null,
            null,
            null,
            null,
            5,
            null,
            null,
            0
        );
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(q => q.Job == pendingKey), CancellationToken))
            .ReturnsAsync(new PagedResult<TriggerHeader>([trigger], false));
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
    public async Task ShouldRollBackOnlyTheRejectedMovieBatchAndKeepSharedActors_WhenParentDeletionFails()
    {
        await SetupDatabase(91344, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 251;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var serverId = await db.PlexServers.MinAsync(x => x.Id, CancellationToken);
        var movies = await db.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = movies.Where(x => x.PlexServerId == serverId).ToList();
        target.Count.ShouldBe(251);
        var last = target[^1];
        var other = movies.First(x => x.PlexServerId != serverId);
        var actor = new PlexActor { Name = "Shared actor", Key = "shared-actor" };
        db.PlexActors.Add(actor);
        await db.SaveChangesAsync(CancellationToken);
        foreach (var movie in new[] { target[0], last, other })
            db.PlexMovieActors.Add(new PlexMovieActors(actor.Id, movie.PlexLibraryId, movie.Id));
        await db.SaveChangesAsync(CancellationToken);
        var table = db.Model.FindEntityType(typeof(PlexMovie))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectLast BEFORE DELETE ON \"{table}\" WHEN OLD.Id = {last.Id} BEGIN SELECT RAISE(ABORT, 'rejected movie'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        var jobs = CaptureJobs(serverId);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), Mode.WaitForAll, CancellationToken.None))
            .Returns(Task.CompletedTask);

        var accepted = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(serverId));
        accepted.IsSuccess.ShouldBeTrue();
        accepted.Errors.Count.ShouldBe(0);
        var outcome = await RunJobAsync(jobs.Single(), CancellationToken);
        outcome.Status.ShouldBe(JobStatus.Failed);
        outcome.ErrorSummary.ShouldNotBeNull().ShouldContain("rejected movie");
        outcome
            .CronUpdate.ShouldBeOfType<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>()
            .Data.DeletedCount.ShouldBe(250);
        (
            await db.PlexMovies.Where(x => x.PlexServerId == serverId).Select(x => x.Id).SingleAsync(CancellationToken)
        ).ShouldBe(last.Id);
        (await db.PlexMovieData.AnyAsync(x => x.PlexMovieId == last.Id, CancellationToken)).ShouldBeTrue();
        (await db.PlexMovieActors.Select(x => x.PlexMovieId).ToListAsync(CancellationToken)).ShouldBe(
            [last.Id, other.Id],
            ignoreOrder: true
        );

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectLast", CancellationToken);
        var retry = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(serverId));
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.Count.ShouldBe(0);
        (await RunJobAsync(jobs[1], CancellationToken)).Status.ShouldBe(JobStatus.Completed);
        var remaining = await db.PlexMovieActors.SingleAsync(CancellationToken);
        remaining.PlexActorId.ShouldBe(actor.Id);
        remaining.PlexMovieId.ShouldBe(other.Id);
        (await db.PlexMovieData.CountAsync(CancellationToken)).ShouldBe(251);
    }

    [Test]
    public async Task ShouldRecoverOnlyPendingClaims_WhenRestartingBeforeScheduling()
    {
        await SetupDatabase(91345, config => config.PlexServerCount = 3);
        var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers[1].DeletionState = PlexServerDeletionState.Failed;
        servers[2].DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        var pending = servers[2];
        var jobs = CaptureJobs(pending.Id);
        var key = DeletePlexServerJob.GetJobKey(pending.Id);
        Mock.Mock<IScheduler>().Setup(x => x.DeleteJob(key, CancellationToken)).ReturnsAsync(false);

        var recovery = await Mock.Create<RecoverInterruptedPlexServerDeletionsCommandHandler>()
            .ExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand(), CancellationToken);

        recovery.IsSuccess.ShouldBeTrue();
        recovery.Errors.Count.ShouldBe(0);
        jobs.Single()
            .JobDataMap.GetPayload<DeletePlexServerJobUpdateDTO>()
            .ShouldBe(new DeletePlexServerJobUpdateDTO(pending.Id, ServerName: pending.Name));
        (await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(servers[0].Id);
        (
            await IDbContext.PlexServers.IgnoreQueryFilters().SingleAsync(x => x.Id == servers[1].Id, CancellationToken)
        ).DeletionState.ShouldBe(PlexServerDeletionState.Failed);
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
        var movies = await dbContext.PlexMovies.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        movies.Count.ShouldBe(251);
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
        var lifecycle = new List<JobStatusUpdate<string>>();
        hub.Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<string>>()))
            .Callback<JobStatusUpdate<string>>(lifecycle.Add)
            .Returns(Task.CompletedTask);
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
        var job = jobs.Single();
        var firedAt = DateTimeOffset.UnixEpoch;
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(job);
        context.SetupGet(x => x.MergedJobDataMap).Returns(job.JobDataMap);
        context.SetupGet(x => x.FireInstanceId).Returns("interrupted-delete");
        context.SetupGet(x => x.FireTimeUtc).Returns(firedAt);
        context.SetupGet(x => x.CancellationToken).Returns(shutdown.Token);
        context.SetupProperty(x => x.Result);
        var listener = Mock.Create<AllJobListener>();
        await listener.JobToBeExecuted(context.Object, CancellationToken);
        await Mock.Create<DeletePlexServerJob>().Execute(context.Object, shutdown.Token);
        await listener.JobWasExecuted(context.Object, null, CancellationToken);

        lifecycle.Select(x => x.Status).ShouldBe([JobStatus.Started, JobStatus.Cancelled]);
        var terminal = lifecycle[1].ToDTO();
        terminal.JobType.ShouldBe(JobTypes.DeletePlexServerJob);
        terminal.Id.ShouldBe("interrupted-delete");
        terminal.JobStartTime.ShouldBe(firedAt.UtcDateTime);
        JsonSerializer
            .Deserialize<DeletePlexServerJobUpdateDTO>(terminal.JsonString, DefaultJsonSerializerOptions.ConfigStandard)
            .ShouldBe(firstBatch);
        _snapshots.Get(terminal.Id).ShouldBeNull();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.DeletePlexServer), Times.Never());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerChanged(TelemetryAction.Delete, It.IsAny<int>(), It.IsAny<PlexServer>()),
                Times.Never()
            );
        hub.Verify(
            x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(u => u.Data == firstBatch)
                ),
            Times.Once()
        );
        (await dbContext.PlexMovies.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(movies[^1]);
        (await dbContext.PlexServers.IgnoreIsEnabledFilter().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).DeletionState.ShouldBe(
            PlexServerDeletionState.Deleting
        );
        var recovery = await Mock.Create<RecoverInterruptedPlexServerDeletionsCommandHandler>()
            .ExecuteAsync(new RecoverInterruptedPlexServerDeletionsCommand(), CancellationToken);
        recovery.IsSuccess.ShouldBeTrue();
        recovery.Errors.Count.ShouldBe(0);
        jobs.Count.ShouldBe(2);
        jobs[1]
            .JobDataMap.GetPayload<DeletePlexServerJobUpdateDTO>()
            .ShouldBe(new DeletePlexServerJobUpdateDTO(server.Id, ServerName: server.Name));
        var progress = new List<DeletePlexServerJobUpdateDTO>();
        hub.Setup(x => x.SendJobStatusUpdateAsync(It.IsAny<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>()))
            .Callback<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(update => progress.Add(update.Data))
            .Returns(Task.CompletedTask);
        var resumed = await RunJobAsync(jobs[1], CancellationToken);
        resumed.Status.ShouldBe(JobStatus.Completed);
        resumed.ErrorSummary.ShouldBeNull();
        var completed = new DeletePlexServerJobUpdateDTO(
            server.Id,
            1,
            1,
            server.Name,
            PlexServerDeletionCategory.Finalizing
        );
        resumed.CronUpdate.ShouldBeOfType<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>().Data.ShouldBe(completed);
        (await dbContext.PlexServers.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.PlexMovies.AnyAsync(CancellationToken)).ShouldBeFalse();
        progress.ShouldContain(
            new DeletePlexServerJobUpdateDTO(server.Id, 0, 1, server.Name, PlexServerDeletionCategory.Movies)
        );
        progress.Last().ShouldBe(completed);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None), Times.Once());
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerChanged(TelemetryAction.Delete, server.Id, It.Is<PlexServer>(s => s.Id == server.Id)),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldResumeOnlyTheFinalCascade_WhenInterruptedAfterDeletingAllMedia()
    {
        // Arrange
        await SetupDatabase(91315, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = servers[0];
        var control = servers[1];
        control.DeletionState = PlexServerDeletionState.Deleting;
        await db.SaveChangesAsync(CancellationToken);
        var libraries = db
            .PlexLibraries.IgnoreQueryFilters()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexServerId });
        var before = await libraries.ToArrayAsync(CancellationToken);
        var movies = db
            .PlexMovies.IgnoreQueryFilters()
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
            });
        var retained = await movies.SingleAsync(x => x.PlexServerId == control.Id, CancellationToken);
        var jobs = CaptureJobs(target.Id);
        using var shutdown = new CancellationTokenSource();
        var finalizing = new DeletePlexServerJobUpdateDTO(
            target.Id,
            1,
            1,
            target.Name,
            PlexServerDeletionCategory.Finalizing
        );
        Mock.Mock<IProgressHubService>()
            .Setup(x =>
                x.SendJobStatusUpdateAsync(
                    It.Is<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>(u => u.Data == finalizing)
                )
            )
            .Callback(shutdown.Cancel)
            .Returns(Task.CompletedTask);
        RefreshDataType[] refresh =
        [
            RefreshDataType.PlexServer,
            RefreshDataType.PlexServerConnection,
            RefreshDataType.PlexLibrary,
            RefreshDataType.PlexLibrarySyncStatus,
            RefreshDataType.PlexAccount,
            RefreshDataType.DownloadTasks,
        ];
        var notifications = Mock.Mock<INotificationHubService>();
        notifications
            .Setup(x =>
                x.SendRefreshNotificationAsync(It.Is<List<RefreshDataType>>(types => types.SequenceEqual(refresh)))
            )
            .Returns(Task.CompletedTask);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());
        var command = new QueueDeletePlexServerJobCommand(target.Id);

        // Act
        (await TestHandlerExecuteAsync(command)).IsSuccess.ShouldBeTrue();
        var interrupted = await RunJobAsync(jobs.Single(), shutdown.Token);

        // Assert
        interrupted.Status.ShouldBe(JobStatus.Cancelled);
        interrupted
            .CronUpdate.ShouldBeOfType<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>()
            .Data.ShouldBe(finalizing);
        _snapshots.Get(jobs[0].Key.Name).ShouldBeNull();
        var claims = db.PlexServers.IgnoreQueryFilters().OrderBy(x => x.Id).Select(x => new { x.Id, x.DeletionState });
        (await claims.ToArrayAsync(CancellationToken))
            .Select(x => (x.Id, x.DeletionState))
            .ShouldBe([(target.Id, PlexServerDeletionState.Deleting), (control.Id, PlexServerDeletionState.Deleting)]);
        (await libraries.ToArrayAsync(CancellationToken)).ShouldBe(before);
        (await movies.SingleAsync(CancellationToken)).ShouldBe(retained);
        notifications.Verify(
            x => x.SendRefreshNotificationAsync(It.Is<List<RefreshDataType>>(types => types.SequenceEqual(refresh))),
            Times.Once()
        );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerChanged(TelemetryAction.Delete, It.IsAny<int>(), It.IsAny<PlexServer>()),
                Times.Never()
            );

        (await TestHandlerExecuteAsync(command)).IsSuccess.ShouldBeTrue();
        jobs.Count.ShouldBe(2);
        var resumed = await RunJobAsync(jobs[1], CancellationToken);
        resumed.Status.ShouldBe(JobStatus.Completed);
        resumed
            .CronUpdate.ShouldBeOfType<JobStatusUpdate<DeletePlexServerJobUpdateDTO>>()
            .Data.ShouldBe(finalizing with { DeletedCount = 0, TotalCount = 0 });
        _snapshots.Get(jobs[1].Key.Name).ShouldBeNull();
        (await claims.SingleAsync(CancellationToken)).ShouldBe(new { control.Id, control.DeletionState });
        (await libraries.SingleAsync(CancellationToken)).ShouldBe(before.Single(x => x.PlexServerId == control.Id));
        (await movies.SingleAsync(CancellationToken)).ShouldBe(retained);
        notifications.Verify(
            x => x.SendRefreshNotificationAsync(It.Is<List<RefreshDataType>>(types => types.SequenceEqual(refresh))),
            Times.Exactly(2)
        );
        notifications.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None), Times.Once());
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerChanged(TelemetryAction.Delete, target.Id, It.Is<PlexServer>(s => s.Id == target.Id)),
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
    [Arguments(LibrarySyncJobStatus.Queued)]
    [Arguments(LibrarySyncJobStatus.Processing)]
    public async Task ShouldKeepBothCatalogsIntact_WhenTargetSyncCannotDrain(LibrarySyncJobStatus status)
    {
        // Arrange
        await SetupDatabase(91322, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        using var db = IDbContext;
        var libraries = await db.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var target = libraries[1];
        var other = libraries[0];
        target.PlexServerId.ShouldNotBe(other.PlexServerId);
        var movies = await db
            .PlexMovies.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(CancellationToken);
        movies.Select(x => x.PlexLibraryId).Order().ShouldBe(libraries.Select(x => x.Id).Order());
        foreach (var library in libraries)
            db.LibrarySyncJobQueues.Add(
                new LibrarySyncJobQueue
                {
                    PlexServerId = library.PlexServerId,
                    PlexLibraryId = library.Id,
                    Priority = 1,
                    Status = status,
                    CreatedAt = DateTime.UnixEpoch,
                }
            );
        await db.SaveChangesAsync(CancellationToken);
        var jobs = CaptureJobs(target.PlexServerId);
        var failure = Result.Fail("sync did not stop");
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(new CancelLibrarySyncJobCommand(target.Id), CancellationToken))
            .ReturnsAsync(failure);
        commands
            .Setup(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        var events = Mock.Mock<IEventPublisher>();
        events
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), Mode.WaitForAll, CancellationToken.None))
            .Returns(Task.CompletedTask);

        // Act
        var queued = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(target.PlexServerId));
        var outcome = await RunJobAsync(jobs.Single(), CancellationToken);

        // Assert
        queued.IsSuccess.ShouldBeTrue();
        queued.Errors.Count.ShouldBe(0);
        outcome.Status.ShouldBe(JobStatus.Failed);
        outcome.ErrorSummary.ShouldBe("sync did not stop");
        commands.Verify(x => x.Send(new CancelLibrarySyncJobCommand(target.Id), CancellationToken), Times.Once());
        commands.Verify(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None), Times.Once());
        commands.VerifyNoOtherCalls();
        Mock.Mock<IProgressHubService>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify(x => x.CaptureErrors(failure, TelemetryActivity.DeletePlexServer), Times.Once());
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexServerChanged(TelemetryAction.Delete, It.IsAny<int>(), It.IsAny<PlexServer>()),
                Times.Never()
            );
        var message = $"Plex server {target.PlexServerId} deletion failed: sync did not stop";
        events.Verify(
            x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.Errors.Single().Message == message),
                    Mode.WaitForAll,
                    CancellationToken.None
                ),
            Times.Once()
        );
        events.VerifyNoOtherCalls();
        using var persisted = IDbContext;
        (await persisted.PlexServers.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.Id, x.DeletionState))
            .ShouldBe([
                (other.PlexServerId, PlexServerDeletionState.Active),
                (target.PlexServerId, PlexServerDeletionState.Failed),
            ]);
        (await persisted.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(other.Id);
        (
            await persisted
                .PlexMovies.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PlexServerId,
                    x.PlexLibraryId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(movies);
        (
            await persisted
                .LibrarySyncJobQueues.IgnoreQueryFilters()
                .OrderBy(x => x.PlexServerId)
                .ToListAsync(CancellationToken)
        )
            .Select(x => (x.PlexServerId, x.PlexLibraryId, x.Status))
            .ShouldBe(libraries.Select(x => (x.PlexServerId, x.Id, status)));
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
    public async Task ShouldRejectOverlappingRetry_WhenFailedFiringStillOwnsTheDeletionKey()
    {
        // Arrange
        await SetupDatabase(91314, config => config.PlexServerCount = 2);
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = servers[0];
        target.DeletionState = PlexServerDeletionState.Failed;
        await db.SaveChangesAsync(CancellationToken);
        var key = DeletePlexServerJob.GetJobKey(target.Id);
        var scheduler = Mock.Mock<IScheduler>();
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler
            .Setup(x => x.Exists(key, CancellationToken.None))
            .Callback(() => claimed.SetResult())
            .Returns(new ValueTask<bool>(release.Task));
        scheduler.Setup(x => x.Exists(key, CancellationToken)).ReturnsAsync(true);
        scheduler
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(q => q.Job == key), CancellationToken))
            .ReturnsAsync(new PagedResult<TriggerHeader>([], false));
        var command = new QueueDeletePlexServerJobCommand(target.Id);

        // Act
        var retry = TestHandlerExecuteAsync(command);
        try
        {
            await claimed.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            scheduler.Verify(x => x.Exists(key, CancellationToken.None), Times.Once());
            (
                await db
                    .PlexServers.IgnoreQueryFilters()
                    .Where(x => x.Id == target.Id)
                    .Select(x => x.DeletionState)
                    .SingleAsync(CancellationToken)
            ).ShouldBe(PlexServerDeletionState.Pending);
            var duplicate = await TestHandlerExecuteAsync(command);
            duplicate.HasStatusCode(StatusCodes.Status409Conflict).ShouldBeTrue();
            duplicate.Errors.Count.ShouldBe(1);
        }
        finally
        {
            release.SetResult(true);
        }

        // Assert
        var rejected = await retry;
        rejected.IsFailed.ShouldBeTrue();
        rejected
            .Errors.Single()
            .Message.ShouldBe("The previous server deletion is still finishing. Try again shortly.");
        scheduler.Verify(x => x.Exists(key, CancellationToken), Times.Once());
        scheduler.Verify(x => x.QueryTriggers(It.Is<TriggerQuery>(q => q.Job == key), CancellationToken), Times.Once());
        scheduler.VerifyNoOtherCalls();
        (await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(servers[1].Id);
        (
            await db
                .PlexServers.IgnoreQueryFilters()
                .OrderBy(x => x.Id)
                .Select(x => x.DeletionState)
                .ToArrayAsync(CancellationToken)
        ).ShouldBe([PlexServerDeletionState.Failed, PlexServerDeletionState.Active]);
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
    [Arguments(PlexServerDeletionState.Active, false)]
    [Arguments(PlexServerDeletionState.Failed, false)]
    [Arguments(PlexServerDeletionState.Active, true)]
    [Arguments(PlexServerDeletionState.Failed, true)]
    public async Task ShouldReleaseClaimAndReturnError_WhenSchedulerRejectsDeletion(
        PlexServerDeletionState previous,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(91307, config => config.PlexServerCount = 1);
        using var db = IDbContext;
        var server = await db.PlexServers.AsTracking().SingleAsync(CancellationToken);
        server.DeletionState = previous;
        await db.SaveChangesAsync(CancellationToken);
        var key = DeletePlexServerJob.GetJobKey(server.Id);
        Exception failure = cancelled
            ? new OperationCanceledException("scheduler cancelled")
            : new InvalidOperationException("scheduler unavailable");
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.Exists(key, CancellationToken.None)).ThrowsAsync(failure);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        using var persisted = IDbContext;
        var restored = await persisted.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken);
        (restored.Id, restored.DeletionState).ShouldBe((server.Id, previous));
        (await persisted.PlexServers.AnyAsync(CancellationToken)).ShouldBe(previous == PlexServerDeletionState.Active);
        scheduler.Verify(x => x.Exists(key, CancellationToken.None), Times.Once());
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexServerDeletionState.Failed)]
    [Arguments(PlexServerDeletionState.Active)]
    public async Task ShouldRestorePreviousStateAndRejectRetry_WhenPreviousDeletionJobStillExists(
        PlexServerDeletionState previous
    )
    {
        // Arrange
        await SetupDatabase(91313, config => config.PlexServerCount = 3);
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(3);
        var server = servers[1];
        server.DeletionState = previous;
        servers[2].DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        var expected = servers.Select(x => (x.Id, x.DeletionState)).ToArray();
        var key = DeletePlexServerJob.GetJobKey(server.Id);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.Exists(key, CancellationToken.None)).ReturnsAsync(true);

        // Act
        var result = await TestHandlerExecuteAsync(new QueueDeletePlexServerJobCommand(server.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Single().Message.ShouldBe("The previous server deletion is still finishing. Try again shortly.");
        using var persisted = IDbContext;
        (await persisted.PlexServers.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.Id, x.DeletionState))
            .ShouldBe(expected);
        scheduler.Verify(x => x.Exists(key, CancellationToken.None), Times.Once());
        scheduler.VerifyNoOtherCalls();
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
