using Microsoft.Extensions.Hosting;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class MoveDownloadFileJobRetryUnitTests : BaseUnitTest<MoveDownloadFileJob>
{
    private void ExpectTerminalAlert(DownloadTaskKey key) =>
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n =>
                        n.DownloadTask == key && n.FailureStatus == DownloadStatus.MoveError && n.Result.IsFailed
                    ),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

    private static Mock<IJobExecutionContext> CreateContext(
        DownloadTaskKey key,
        IScheduler scheduler,
        CancellationToken cancellationToken,
        string fireInstanceId,
        int? retryCount = null
    )
    {
        var jobDataMap = new MoveDownloadFileJobPayload(key).ToJobDataMap();
        var mergedJobDataMap = new MoveDownloadFileJobPayload(key).ToJobDataMap();
        if (retryCount.HasValue)
            mergedJobDataMap[MoveDownloadFileJob.RetryCountKey] = retryCount.Value;

        var jobDetail = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(MoveDownloadFileJob.GetJobKey(key.Id))
            .UsingJobData(jobDataMap)
            .Build();
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail);
        context.SetupGet(x => x.MergedJobDataMap).Returns(mergedJobDataMap);
        context.SetupGet(x => x.CancellationToken).Returns(cancellationToken);
        context.SetupGet(x => x.FireInstanceId).Returns(fireInstanceId);
        context.SetupGet(x => x.Scheduler).Returns(scheduler);
        context.SetupProperty(x => x.Result);
        return context;
    }

    [Test]
    public async Task ShouldScheduleExactlyFiveDelayedRetriesWithIncrementingCounts_WhenMoveFails()
    {
        // Arrange
        await SetupDatabase(78181, config => config.MovieDownloadTasksCount = 1);
        MoveDownloadFileJob.MaxRetryCount.ShouldBe(5);
        var dbContext = IDbContext;
        var target = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await dbContext.SetDownloadStatus(target.ToKey(), DownloadStatus.MoveError);
        var key = target.ToKey();
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var scheduler = Mock.Mock<IScheduler>();
        var moveException = new IOException("retryable move failure");
        var moveFailure = Result.Fail<MovedDownloadFile>(new ExceptionalError(moveException));
        ExpectTerminalAlert(key);
        var pending = new List<ITrigger>();
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.MoveDownloadJob))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken))
            .ReturnsAsync(moveFailure)
            .Verifiable(Times.Exactly(MoveDownloadFileJob.MaxRetryCount + 1));
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(MoveDownloadFileJob.MaxRetryCount + 1));
        scheduler
            .Setup(x => x.Exists(It.Is<TriggerKey>(triggerKey => triggerKey.Group == jobKey.Group), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(MoveDownloadFileJob.MaxRetryCount));
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<ITrigger>(trigger => Equals(trigger.JobKey, jobKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Callback<ITrigger, ScheduleJobOptions, CancellationToken>((trigger, _, _) => pending.Add(trigger))
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Exactly(MoveDownloadFileJob.MaxRetryCount));

        var contexts = Enumerable
            .Range(0, MoveDownloadFileJob.MaxRetryCount + 1)
            .Select(attempt =>
                CreateContext(
                    key,
                    scheduler.Object,
                    CancellationToken,
                    $"move-job-attempt-{attempt}",
                    attempt == 0 ? null : attempt
                )
            )
            .ToArray();
        var before = DateTimeOffset.UtcNow;

        // Act
        foreach (var context in contexts)
            await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        foreach (var context in contexts)
        {
            var outcome = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
            outcome.Status.ShouldBe(JobStatus.Failed);
            outcome.ErrorSummary.ShouldBe(moveException.Message);
        }
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.CaptureErrors(It.Is<ResultBase>(r => r.IsFailed), TelemetryActivity.MoveDownloadJob),
                Times.Once()
            );

        pending.Count.ShouldBe(MoveDownloadFileJob.MaxRetryCount);
        pending
            .Select(trigger => trigger.JobDataMap.GetInt(MoveDownloadFileJob.RetryCountKey))
            .ShouldBe(Enumerable.Range(1, MoveDownloadFileJob.MaxRetryCount).ToArray());
        pending
            .Select(trigger => trigger.Key.Name)
            .ShouldBe(
                Enumerable
                    .Range(0, MoveDownloadFileJob.MaxRetryCount)
                    .Select(attempt => $"{jobKey.Name}_Retry_move-job-attempt-{attempt}")
                    .ToArray()
            );
        foreach (var trigger in pending)
        {
            trigger.JobKey.ShouldBe(jobKey);
            trigger.StartTimeUtc.ShouldBeInRange(before.AddMinutes(1), DateTimeOffset.UtcNow.AddMinutes(1));
            ((ISimpleTrigger)trigger).RepeatCount.ShouldBe(0);
            ((ISimpleTrigger)trigger).MisfireInstruction.ShouldBe(SimpleTriggerMisfireInstruction.FireNow);
        }

        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.MoveError);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        scheduler.Verify();
        scheduler.Verify(
            x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), It.IsAny<CancellationToken>()),
            Times.Exactly(MoveDownloadFileJob.MaxRetryCount)
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CleanUpDownloadTaskFoldersCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldCaptureSchedulingExceptionInsteadOfMoveFailure_WhenRetrySchedulingThrows(bool lookupFails)
    {
        // Arrange
        await SetupDatabase(78184, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var target = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await dbContext.SetDownloadStatus(target.ToKey(), DownloadStatus.MoveError);
        var key = target.ToKey();
        var scheduler = Mock.Mock<IScheduler>();
        var moveException = new IOException("retryable move failure");
        var schedulingException = new InvalidOperationException("retry scheduling failed");
        ExpectTerminalAlert(key);
        ResultBase? captured = null;
        var context = CreateContext(key, scheduler.Object, CancellationToken, "move-job-schedule-failure");
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var triggerKey = new TriggerKey($"{jobKey.Name}_Retry_{context.Object.FireInstanceId}", jobKey.Group);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken))
            .ReturnsAsync(Result.Fail<MovedDownloadFile>(new ExceptionalError(moveException)))
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var lookup = scheduler.Setup(x => x.Exists(triggerKey, CancellationToken));
        if (lookupFails)
            lookup.ThrowsAsync(schedulingException).Verifiable(Times.Once());
        else
        {
            lookup.ReturnsAsync(false).Verifiable(Times.Once());
            scheduler
                .Setup(x =>
                    x.ScheduleJob(
                        It.Is<ITrigger>(t => Equals(t.Key, triggerKey) && Equals(t.JobKey, jobKey)),
                        It.IsAny<ScheduleJobOptions>(),
                        CancellationToken
                    )
                )
                .ThrowsAsync(schedulingException)
                .Verifiable(Times.Once());
        }
        Mock.Mock<ITelemetry>()
            .Setup(x => x.CaptureErrors(It.IsAny<ResultBase>(), TelemetryActivity.MoveDownloadJob))
            .Callback<ResultBase, TelemetryActivity>((result, _) => captured = result)
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var outcome = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        outcome.Status.ShouldBe(JobStatus.Failed);
        outcome.ErrorSummary.ShouldBe(moveException.Message);
        captured.ShouldNotBeNull();
        captured!.Errors.Count.ShouldBe(1);
        captured.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(schedulingException);
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.MoveError);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLeaveMoveForManualRestartAndAdvanceQueue_WhenAccessIsDenied(bool wrapped)
    {
        await SetupDatabase(78184, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var key = (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        await dbContext.SetDownloadStatus(key, DownloadStatus.MoveError);
        var scheduler = Mock.Mock<IScheduler>();
        var context = CreateContext(key, scheduler.Object, CancellationToken, "move-denied");
        ExpectTerminalAlert(key);
        Exception failure = new UnauthorizedAccessException("Destination is not writable");
        if (wrapped)
            failure = new IOException("Could not create directory", failure);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken))
            .ReturnsAsync(Result.Fail<MovedDownloadFile>(new ExceptionalError(failure)))
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        await Sut.Execute(context.Object, CancellationToken);

        context.Object.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.MoveError);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        scheduler.Verify(
            x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    public async Task ShouldLeaveMoveErrorAndScheduleNothing_WhenRetryAllowanceIsExhausted()
    {
        // Arrange
        await SetupDatabase(78182, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var target = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var episode = await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        var key = target.ToKey();
        var next = episode.ToKey();
        ExpectTerminalAlert(key);
        await dbContext.SetDownloadStatus(key, DownloadStatus.MoveError);
        await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == next.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.DownloadFinished)
                        .SetProperty(x => x.CreatedAt, target.CreatedAt.AddMinutes(1)),
                CancellationToken
            );
        (await dbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MoveError);
        (await dbContext.GetDownloadStatusAsync(next)).ShouldBe(DownloadStatus.DownloadFinished);
        SetupDependencies(b => b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>());
        using var jobCancellation = new CancellationTokenSource();
        var jobToken = jobCancellation.Token;
        Mock.Mock<IHostApplicationLifetime>()
            .SetupGet(x => x.ApplicationStopping)
            .Callback(jobCancellation.Cancel)
            .Returns(CancellationToken.None);
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves.Setup(x => x.StartMoveDownloadFileJob(next, CancellationToken.None)).ReturnOk().Verifiable(Times.Once());
        var scheduler = Mock.Mock<IScheduler>();
        var context = CreateContext(
            key,
            scheduler.Object,
            jobToken,
            "move-job-exhausted",
            MoveDownloadFileJob.MaxRetryCount
        );

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), jobToken))
            .ReturnsAsync(Result.Fail<MovedDownloadFile>("move failed after retries"))
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context.Object, context.Object.CancellationToken);

        // Assert
        var outcome = context.Object.Result.ShouldBeOfType<BackgroundJobResult>();
        outcome.Status.ShouldBe(JobStatus.Failed);
        outcome.ErrorSummary.ShouldBe("move failed after retries");
        jobCancellation.IsCancellationRequested.ShouldBeTrue();
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.MoveError);
        (await dbContext.GetDownloadStatusAsync(next)).ShouldBe(DownloadStatus.DownloadFinished);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldStartWithFreshRetryAllowance_WhenNewJobHasNoRetryData()
    {
        // Arrange
        await SetupDatabase(78183, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var target = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await dbContext.SetDownloadStatus(target.ToKey(), DownloadStatus.MoveError);
        var key = target.ToKey();
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var scheduler = Mock.Mock<IScheduler>();
        var pending = new List<ITrigger>();

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken))
            .ReturnsAsync(Result.Fail<MovedDownloadFile>("move failed"))
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.Exists(It.IsAny<TriggerKey>(), CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<ITrigger>(trigger => Equals(trigger.JobKey, jobKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Callback<ITrigger, ScheduleJobOptions, CancellationToken>((trigger, _, _) => pending.Add(trigger))
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        ExpectTerminalAlert(key);
        var exhaustedContext = CreateContext(
            key,
            scheduler.Object,
            CancellationToken,
            "move-job-exhausted",
            MoveDownloadFileJob.MaxRetryCount
        );
        var restartContext = CreateContext(key, scheduler.Object, CancellationToken, "manual-restart");
        await Sut.Execute(exhaustedContext.Object, exhaustedContext.Object.CancellationToken);
        await Sut.Execute(restartContext.Object, restartContext.Object.CancellationToken);

        // Assert
        pending.ShouldHaveSingleItem();
        pending[0].JobDataMap[MoveDownloadFileJob.RetryCountKey].ShouldBe(1);
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.MoveError);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        scheduler.Verify();
    }
}
