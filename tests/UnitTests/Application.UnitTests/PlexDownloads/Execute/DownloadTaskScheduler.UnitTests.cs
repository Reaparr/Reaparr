using Quartz;

namespace Reaparr.Application.UnitTests;

public class DownloadTaskSchedulerUnitTests : BaseUnitTest<DownloadTaskScheduler>
{
    private const string SCHEDULER_INSTANCE_ID = "test-scheduler";

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    public async Task ShouldSucceed_WhenJobCompletesBeforeInterrupt(int stalePolls)
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("cf0b8bdb-403d-4627-a015-42683fdd8c30"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var fire = CreateFireInstance(key);
        var runningChecks = 0;

        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(() =>
                new ValueTask<PagedResult<FireInstance>>(
                    new PagedResult<FireInstance>(runningChecks++ <= stalePolls ? [fire] : [], false)
                )
            )
            .Verifiable(Times.Exactly(2 + stalePolls));
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldFail_WhenJobRemainsRunningAfterInterruptFails()
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("94db012d-91d1-4546-b21a-2201f4e229a0"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var fire = CreateFireInstance(key);

        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([fire], false)))
            .Verifiable(Times.AtLeast(2));
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Single().Message.ShouldBe($"Timed out waiting for Quartz job {jobKey} to complete");
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldInterruptAndAwaitDownload_WhenJobStartsDuringTriggerLookup()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("b6514ca3-f6bc-40f1-9b65-46d404317810"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var scheduler = Mock.Mock<IScheduler>();
        var running = false;
        var interrupted = false;
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID)
            .Verifiable(Times.Exactly(3));
        scheduler
            .Setup(x => x.QueryFireInstances(It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)), CancellationToken))
            .ReturnsAsync(() => new PagedResult<FireInstance>(running ? [CreateFireInstance(key)] : [], false))
            .Verifiable(Times.Exactly(2));
        scheduler.Setup(x => x.Exists(jobKey, CancellationToken)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(q => IsTriggerQuery(q, jobKey)), CancellationToken))
            .Callback(() => running = true)
            .ReturnsAsync(new PagedResult<TriggerHeader>([], false))
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.Interrupt(jobKey, CancellationToken))
            .Callback(() => interrupted = true)
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)),
                    It.Is<CancellationToken>(token => token.CanBeCanceled && token != CancellationToken)
                )
            )
            .Callback(() => interrupted.ShouldBeTrue())
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        scheduler.Verify();
        scheduler.Verify(x => x.DeleteJob(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldDeleteQueuedJob_WhenStoppingQueuedDownload()
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("f6d4c3a8-4a8f-46f5-a897-7c60e7ea6118"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var triggerKey = new TriggerKey(jobKey.Name, jobKey.Group);

        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => IsTriggerQuery(query, jobKey)), CancellationToken))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [CreateTriggerHeader(triggerKey, jobKey, "SIMPLE", TriggerState.Normal)],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>()
            .Verify(x => x.Interrupt(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [Arguments(true, false)]
    public async Task ShouldConfirmQueuedJobRemoval_WhenCallerDisconnectsDuringDeletion(bool fired, bool interrupted)
    {
        // Arrange
        using var request = new CancellationTokenSource();
        var token = request.Token;
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("0191ef20-286f-723d-8ed2-849b28b58fe8"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var trigger = CreateTriggerHeader(
            new TriggerKey(jobKey.Name, jobKey.Group),
            jobKey,
            "SIMPLE",
            TriggerState.Normal
        );
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID)
            .Verifiable(Times.Exactly(fired ? 3 : 2));
        scheduler
            .Setup(x => x.QueryFireInstances(It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)), token))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.Exists(jobKey, token)).ReturnsAsync(true).Verifiable(Times.Once());
        scheduler
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(q => IsTriggerQuery(q, jobKey)), token))
            .ReturnsAsync(new PagedResult<TriggerHeader>([trigger], false))
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.DeleteJob(jobKey, token))
            .Callback(request.Cancel)
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x =>
                x.QueryFireInstances(It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)), CancellationToken.None)
            )
            .ReturnsAsync(new PagedResult<FireInstance>(fired ? [CreateFireInstance(key)] : [], false))
            .Verifiable(Times.Once());
        if (fired)
        {
            scheduler
                .Setup(x => x.Interrupt(jobKey, CancellationToken.None))
                .ReturnsAsync(interrupted)
                .Verifiable(Times.Once());
            scheduler
                .Setup(x =>
                    x.QueryFireInstances(
                        It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)),
                        It.Is<CancellationToken>(ct => ct.CanBeCanceled && !ct.IsCancellationRequested && ct != token)
                    )
                )
                .ReturnsAsync(new PagedResult<FireInstance>([], false))
                .Verifiable(Times.Once());
        }

        // Act
        var result = await Sut.StopDownloadTaskJob(key, token, completeAfterInterrupt: true);

        // Assert
        request.IsCancellationRequested.ShouldBeTrue();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldFinishPauseDespiteCallerCancellation_OnlyAfterConfirmedInterrupt(bool interrupted)
    {
        // Arrange
        using var request = new CancellationTokenSource();
        var token = request.Token;
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("e470c719-20ea-48e8-8e7a-5154d5a4d852"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID)
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.QueryFireInstances(It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)), token))
            .ReturnsAsync(new PagedResult<FireInstance>([CreateFireInstance(key)], false))
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.Exists(jobKey, token)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler.Setup(x => x.Interrupt(jobKey, token)).ReturnsAsync(interrupted).Verifiable(Times.Once());
        Action cancelRequest = request.Cancel;
        scheduler
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)),
                    It.Is<CancellationToken>(t => t.CanBeCanceled && t != token)
                )
            )
            .Callback(
                (FireInstanceQuery _, CancellationToken completion) =>
                {
                    cancelRequest();
                    completion.IsCancellationRequested.ShouldBe(!interrupted);
                }
            )
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopDownloadTaskJob(key, token, completeAfterInterrupt: true);

        // Assert
        request.IsCancellationRequested.ShouldBeTrue();
        result.IsSuccess.ShouldBe(interrupted);
        result.IsCancelled.ShouldBe(!interrupted);
        result.Errors.Count.ShouldBe(interrupted ? 0 : 1);
        scheduler.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnFailureWithoutPolling_WhenInterruptThrows(bool cancelled)
    {
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("c287bca5-8771-4673-b423-1d3d4c804574"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        Exception failure = cancelled ? new OperationCanceledException() : new SchedulerException("Interrupt failed");
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(CancellationToken))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID)
            .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.QueryFireInstances(It.Is<FireInstanceQuery>(q => IsRunningQuery(q, 0)), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([CreateFireInstance(key)], false))
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.Exists(jobKey, CancellationToken)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler.Setup(x => x.Interrupt(jobKey, CancellationToken)).ThrowsAsync(failure).Verifiable(Times.Once());

        var result = await Sut.StopDownloadTaskJob(key, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        var exception = result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception;
        if (cancelled)
            exception.ShouldBeOfType<OperationCanceledException>();
        else
            exception.ShouldBeSameAs(failure);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnCancelledResult_WhenCompletionWaitIsCancelled()
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("e470c719-20ea-48e8-8e7a-5154d5a4d852"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var fire = CreateFireInstance(key);
        var interrupted = false;

        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(() =>
                interrupted
                    ? throw new OperationCanceledException()
                    : new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([fire], false))
            );
        Mock.Mock<IScheduler>().Setup(x => x.Exists(jobKey, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .Callback(() => interrupted = true)
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldReportDownloading_WhenDownloadJobIsQueued()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("da50918e-134c-4bc4-a558-3d7a2ced0918"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var triggerKey = new TriggerKey(jobKey.Name, jobKey.Group);

        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => IsTriggerQuery(query, jobKey)), CancellationToken))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [CreateTriggerHeader(triggerKey, jobKey, "SIMPLE", TriggerState.Normal)],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var isDownloading = await Sut.IsDownloading(key, CancellationToken);

        // Assert
        isDownloading.ShouldBeTrue();
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldReplaceInactiveJob_WhenStartingDownload()
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("c3cafc22-45cc-4ea2-90fa-2ca42b550b39"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);

        Mock.Mock<IScheduler>()
            .SetupSequence(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .ReturnsAsync(true)
            .ReturnsAsync(false);
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => IsTriggerQuery(query, jobKey)), CancellationToken))
            .Returns(new ValueTask<PagedResult<TriggerHeader>>(new PagedResult<TriggerHeader>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Successes.OfType<DownloadJobAlreadyActive>().ShouldBeEmpty();
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>().Verify(x => x.Exists(jobKey, CancellationToken), Times.Exactly(3));
    }

    [Test]
    public async Task ShouldScheduleFreshJob_WhenNoDownloadJobExists()
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange — startup recovery against an in-memory scheduler that dropped every job.
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("2e3a0c6a-5e0c-4e0a-9c4e-4e3b8f1e2d0a"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);

        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(3));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(job =>
                        job.Key.Equals(jobKey)
                        && job.JobDataMap.GetPayload<DownloadJobPayload>()!.DownloadTaskKey == key
                    ),
                    It.Is<ITrigger>(trigger => trigger.JobKey.Equals(jobKey)),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UnixEpoch))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(x => x.DeleteJob(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(x => x.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldSkipScheduling_WhenDownloadJobIsAlreadyLive()
    {
        // Arrange — persistent scheduler retained a queued job across restart.
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("9f3b2c1d-6a7e-4b5c-8d9e-0f1a2b3c4d5e"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var triggerKey = new TriggerKey(jobKey.Name, jobKey.Group);

        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => IsTriggerQuery(query, jobKey)), CancellationToken))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [CreateTriggerHeader(triggerKey, jobKey, "SIMPLE", TriggerState.Normal)],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>()
            .Verify(x => x.DeleteJob(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>()
            .Verify(
                x =>
                    x.ScheduleJob(
                        It.IsAny<IJobDetail>(),
                        It.IsAny<ITrigger>(),
                        It.IsAny<ScheduleJobOptions>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IScheduler>().Verify(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(2, true)]
    [Arguments(3, true)]
    [Arguments(3, false)]
    [Arguments(4, true)]
    [Arguments(4, false)]
    public async Task ShouldOnlyAcceptLiveJob_WhenConcurrentStartAdmitsSameKey(int admittedAtCheck, bool active)
    {
        // Arrange — admission during the guard, during ExecuteJob's check, or at ScheduleJob itself.
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("c23cbfbe-bad6-4d9f-92b3-7ba1e438d6a4"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = DownloadJob.GetJobKey(key.Id);
        var triggerKey = new TriggerKey(jobKey.Name, jobKey.Group);
        var checks = 0;
        var conflict = new ObjectAlreadyExistsException("already exists");
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(() => ++checks >= admittedAtCheck);
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => IsTriggerQuery(query, jobKey)), CancellationToken))
            .Returns(() =>
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [
                            CreateTriggerHeader(
                                triggerKey,
                                jobKey,
                                "SIMPLE",
                                active ? TriggerState.Normal : TriggerState.Complete
                            ),
                        ],
                        false
                    )
                )
            );
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Throws(conflict)
            .Verifiable(admittedAtCheck == 4 ? Times.Once() : Times.Never());

        // Act
        var result = await Sut.StartDownloadTaskJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBe(active);
        if (active)
        {
            result.Errors.ShouldBeEmpty();
            result.Successes.ShouldHaveSingleItem().ShouldBeOfType<DownloadJobAlreadyActive>();
        }
        else if (admittedAtCheck == 4)
            result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(conflict);
        else
            result.Errors.ShouldHaveSingleItem().Message.ShouldContain(jobKey.ToString());
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>().Verify(x => x.DeleteJob(jobKey, It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldReturnQueuedKeyForRequestedServer()
    {
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SCHEDULER_INSTANCE_ID);
        // Arrange
        var targetKey = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("38f18e33-85f0-40b1-86c3-242cc141d75d"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var otherKey = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("7086bb55-d370-4281-93a7-14d69d6a4034"),
            PlexServerId = 2,
            PlexLibraryId = 2,
        };
        var targetJobKey = DownloadJob.GetJobKey(targetKey.Id);
        var otherJobKey = DownloadJob.GetJobKey(otherKey.Id);
        var targetTriggerKey = new TriggerKey(targetJobKey.Name, targetJobKey.Group);
        var otherTriggerKey = new TriggerKey(otherJobKey.Name, otherJobKey.Group);
        var targetJob = CreateJobDetail(targetKey);
        var otherJob = CreateJobDetail(otherKey);

        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query => IsRunningQuery(query, 0)),
                    CancellationToken.None
                )
            )
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.GetJobDetails(It.Is<IReadOnlyCollection<JobKey>>(keys => keys.Count == 0), CancellationToken.None)
            )
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryJobs(
                    It.Is<JobQuery>(query => IsJobQuery(query, JobTypes.DownloadJob, 0)),
                    CancellationToken.None
                )
            )
            .Returns(
                new ValueTask<PagedResult<JobHeader>>(
                    new PagedResult<JobHeader>([CreateJobHeader(targetJobKey), CreateJobHeader(otherJobKey)], false)
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(targetJobKey, CancellationToken.None))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryTriggers(
                    It.Is<TriggerQuery>(query => IsTriggerQuery(query, targetJobKey)),
                    CancellationToken.None
                )
            )
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [CreateTriggerHeader(targetTriggerKey, targetJobKey, "SIMPLE", TriggerState.Normal)],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(otherJobKey, CancellationToken.None))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryTriggers(
                    It.Is<TriggerQuery>(query => IsTriggerQuery(query, otherJobKey)),
                    CancellationToken.None
                )
            )
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [CreateTriggerHeader(otherTriggerKey, otherJobKey, "SIMPLE", TriggerState.Paused)],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetJobDetail(targetJobKey, CancellationToken.None))
            .ReturnsAsync(targetJob)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetJobDetail(otherJobKey, CancellationToken.None))
            .ReturnsAsync(otherJob)
            .Verifiable(Times.Never());

        // Act
        var keys = await Sut.GetCurrentlyDownloadingKeysByServer(targetKey.PlexServerId);

        // Assert
        keys.ShouldHaveSingleItem();
        keys.Single().Id.ShouldBe(targetKey.Id);
        keys.Single().PlexServerId.ShouldBe(targetKey.PlexServerId);
        keys.Single().PlexLibraryId.ShouldBe(targetKey.PlexLibraryId);
        Mock.Mock<IScheduler>().Verify();
    }

    private static bool IsRunningQuery(FireInstanceQuery query, int skip) =>
        query.SchedulerInstanceId == SCHEDULER_INSTANCE_ID
        && query.State == FireInstanceState.Executing
        && query.Skip == skip
        && query.Take == PagedQuery.DefaultTake;

    private static bool IsJobQuery(JobQuery query, JobTypes jobType, int skip) =>
        query.Group?.CompareToValue == jobType.ToString() && query.Skip == skip && query.Take == PagedQuery.DefaultTake;

    private static bool IsTriggerQuery(TriggerQuery query, JobKey jobKey) =>
        query.Job == jobKey && query.Skip == 0 && query.Take == PagedQuery.DefaultTake;

    private static TriggerHeader CreateTriggerHeader(
        TriggerKey triggerKey,
        JobKey jobKey,
        string triggerType,
        TriggerState state
    ) =>
        new(
            triggerKey,
            jobKey,
            null,
            triggerType,
            state,
            DateTimeOffset.UnixEpoch,
            null,
            DateTimeOffset.UnixEpoch,
            null,
            null,
            5,
            null,
            null,
            0
        );

    private static JobHeader CreateJobHeader(JobKey jobKey) =>
        new(jobKey, null, typeof(DownloadJob).FullName!, false, true, false, true);

    private static IJobDetail CreateJobDetail(DownloadTaskKey key, string? group = null)
    {
        var payload = new DownloadJobPayload(key).ToJobDataMap();
        var jobKey = group is null ? DownloadJob.GetJobKey(key.Id) : new JobKey(key.Id.ToString(), group);
        return JobBuilder.Create<DownloadJob>().WithIdentity(jobKey).UsingJobData(payload).Build();
    }

    private static FireInstance CreateFireInstance(DownloadTaskKey key, string? group = null)
    {
        var jobKey = group is null ? DownloadJob.GetJobKey(key.Id) : new JobKey(key.Id.ToString(), group);
        var now = DateTimeOffset.UnixEpoch;
        return new FireInstance(
            $"fire-{key.Id}",
            new TriggerKey(jobKey.Name, jobKey.Group),
            jobKey,
            SCHEDULER_INSTANCE_ID,
            FireInstanceState.Executing,
            now,
            now,
            null
        );
    }
}
