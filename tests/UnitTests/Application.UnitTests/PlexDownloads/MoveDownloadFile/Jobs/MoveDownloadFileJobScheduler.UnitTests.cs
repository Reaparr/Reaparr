using Quartz;

namespace Reaparr.Application.UnitTests;

public class MoveDownloadFileJobSchedulerUnitTests : BaseUnitTest<MoveDownloadFileJobScheduler>
{
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    public async Task ShouldSucceed_WhenJobCompletesBeforeInterrupt(int stalePolls)
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("f2fbaba3-9073-4294-8041-0b6d76a00e84"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.Key).Returns(jobKey);
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);
        var runningChecks = 0;

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(query =>
                        query.SchedulerInstanceId == "test-scheduler"
                        && query.State == FireInstanceState.Executing
                        && query.Skip == 0
                        && query.Take == PagedQuery.DefaultTake
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(
                (FireInstanceQuery _, CancellationToken _) =>
                    new ValueTask<PagedResult<FireInstance>>(
                        new PagedResult<FireInstance>(
                            runningChecks++ <= stalePolls
                                ?
                                [
                                    new FireInstance(
                                        "move-fire",
                                        new TriggerKey(jobKey.Name, jobKey.Group),
                                        jobKey,
                                        "test-scheduler",
                                        FireInstanceState.Executing,
                                        DateTimeOffset.UtcNow,
                                        null,
                                        null
                                    ),
                                ]
                                : [],
                            false
                        )
                    )
            )
            .Verifiable(Times.Exactly(2 + stalePolls));
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopMoveDownloadFileJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldFinishWaitingAfterDisconnect_OnlyWhenQuartzAcceptedMoveInterruption(bool interrupted)
    {
        // Arrange
        using var request = new CancellationTokenSource();
        var token = request.Token;
        Action cancel = request.Cancel;
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("c747b68a-83e1-4878-a6d2-70d908fc92fc"),
            PlexLibraryId = 1,
            PlexServerId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var fire = new FireInstance(
            "move-fire",
            new TriggerKey(jobKey.Name, jobKey.Group),
            jobKey,
            "test-scheduler",
            FireInstanceState.Executing,
            DateTimeOffset.UnixEpoch,
            null,
            null
        );
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler")
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x =>
                x.QueryFireInstances(It.Is<FireInstanceQuery>(q => q.State == FireInstanceState.Executing), token)
            )
            .ReturnsAsync(new PagedResult<FireInstance>([fire], false))
            .Verifiable(Times.Once());
        scheduler.Setup(x => x.Exists(jobKey, token)).ReturnsAsync(false).Verifiable(Times.Once());
        scheduler.Setup(x => x.Interrupt(jobKey, token)).ReturnsAsync(interrupted).Verifiable(Times.Once());
        bool? cancelledDuringWait = null;
        scheduler
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q => q.State == FireInstanceState.Executing),
                    It.Is<CancellationToken>(ct => ct != token && ct.CanBeCanceled)
                )
            )
            .Callback(
                (FireInstanceQuery _, CancellationToken completion) =>
                {
                    cancel();
                    cancelledDuringWait = completion.IsCancellationRequested;
                }
            )
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopMoveDownloadFileJob(key, token);

        // Assert
        request.IsCancellationRequested.ShouldBeTrue();
        cancelledDuringWait.ShouldBe(!interrupted);
        result.IsSuccess.ShouldBe(interrupted);
        result.IsCancelled.ShouldBe(!interrupted);
        result.Errors.Count.ShouldBe(interrupted ? 0 : 1);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldFail_WhenJobRemainsRunningAfterInterruptFails()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("3e280449-84b0-442a-84c5-d31e02b3cbd2"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.Key).Returns(jobKey);
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);

        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()))
            .Returns(
                new ValueTask<PagedResult<FireInstance>>(
                    new PagedResult<FireInstance>(
                        [
                            new FireInstance(
                                "move-fire",
                                new TriggerKey(jobKey.Name, jobKey.Group),
                                jobKey,
                                "test-scheduler",
                                FireInstanceState.Executing,
                                DateTimeOffset.UtcNow,
                                null,
                                null
                            ),
                        ],
                        false
                    )
                )
            )
            .Verifiable(Times.AtLeast(2));
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Interrupt(jobKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StopMoveDownloadFileJob(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Single().Message.ShouldBe($"Timed out waiting for Quartz job {jobKey} to complete");
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldDeleteQueuedJob_WhenStoppingQueuedMove()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("c66a179d-339a-4104-a4f9-993cee0f02ac"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var trigger = new Mock<ITrigger>();
        trigger.SetupGet(x => x.Key).Returns(new TriggerKey(jobKey.Name, jobKey.Group));

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken.None))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == jobKey), CancellationToken))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [
                            new TriggerHeader(
                                new TriggerKey(jobKey.Name, jobKey.Group),
                                jobKey,
                                null,
                                "SIMPLE",
                                TriggerState.Normal,
                                DateTimeOffset.UtcNow,
                                null,
                                DateTimeOffset.UtcNow,
                                null,
                                null,
                                5,
                                null,
                                null,
                                0
                            ),
                        ],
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
        var result = await Sut.StopMoveDownloadFileJob(key, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>()
            .Verify(x => x.Interrupt(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    public async Task ShouldReportMoving_WhenMoveJobIsQueued()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("077ce4a7-77c0-446b-866c-ea449476676a"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var trigger = new Mock<ITrigger>();
        trigger.SetupGet(x => x.Key).Returns(new TriggerKey(jobKey.Name, jobKey.Group));

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == jobKey), CancellationToken))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [
                            new TriggerHeader(
                                new TriggerKey(jobKey.Name, jobKey.Group),
                                jobKey,
                                null,
                                "SIMPLE",
                                TriggerState.Normal,
                                DateTimeOffset.UtcNow,
                                null,
                                DateTimeOffset.UtcNow,
                                null,
                                null,
                                5,
                                null,
                                null,
                                0
                            ),
                        ],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var isMoving = await Sut.IsDownloadFileMoving(key, CancellationToken);

        // Assert
        isMoving.ShouldBeTrue();
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    [Arguments(null)]
    [Arguments(0L)]
    [Arguments(long.MaxValue)]
    public async Task ShouldReplaceInactiveJob_WhenStartingMove(long? resumeRevision)
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("1c017050-9d26-421d-9e8e-10dfaeed3f25"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);

        IJobDetail? scheduledDetail = null;

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .SetupSequence(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .ReturnsAsync(true)
            .ReturnsAsync(false);
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == jobKey), CancellationToken))
            .Returns(new ValueTask<PagedResult<TriggerHeader>>(new PagedResult<TriggerHeader>([], false)))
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
            .Callback<IJobDetail, ITrigger, ScheduleJobOptions, CancellationToken>(
                (detail, _, _, _) => scheduledDetail = detail
            )
            .Returns(new ValueTask<DateTimeOffset>(DateTimeOffset.UtcNow))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken, resumeRevision);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IScheduler>().Verify();
        scheduledDetail.ShouldNotBeNull();
        scheduledDetail.Key.ShouldBe(jobKey);
        scheduledDetail
            .JobDataMap.GetPayload<MoveDownloadFileJobPayload>()
            .ShouldBe(new MoveDownloadFileJobPayload(key, resumeRevision));
        scheduledDetail.JobDataMap.ContainsKey(MoveDownloadFileJob.RetryCountKey).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldReturnQueuedKeyForRequestedServer()
    {
        // Arrange
        var targetKey = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("1f4864c4-c2e7-42ed-a40e-79e109a960ca"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var otherKey = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("1b5117f1-da02-4112-8fad-efca54e83885"),
            PlexServerId = 2,
            PlexLibraryId = 2,
        };
        var targetJobKey = MoveDownloadFileJob.GetJobKey(targetKey.Id);
        var otherJobKey = MoveDownloadFileJob.GetJobKey(otherKey.Id);
        var targetTrigger = new Mock<ITrigger>();
        targetTrigger.SetupGet(x => x.Key).Returns(new TriggerKey(targetJobKey.Name, targetJobKey.Group));
        var otherTrigger = new Mock<ITrigger>();
        otherTrigger.SetupGet(x => x.Key).Returns(new TriggerKey(otherJobKey.Name, otherJobKey.Group));
        var targetJob = new Mock<IJobDetail>();
        targetJob.SetupGet(x => x.JobDataMap).Returns(new MoveDownloadFileJobPayload(targetKey).ToJobDataMap());
        var otherJob = new Mock<IJobDetail>();
        otherJob.SetupGet(x => x.JobDataMap).Returns(new MoveDownloadFileJobPayload(otherKey).ToJobDataMap());

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken.None))
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.GetJobDetails(It.Is<IReadOnlyCollection<JobKey>>(keys => keys.Count == 0), CancellationToken.None)
            )
            .ReturnsAsync([])
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken.None))
            .Returns(
                new ValueTask<PagedResult<JobHeader>>(
                    new PagedResult<JobHeader>(
                        [
                            new JobHeader(
                                targetJobKey,
                                null,
                                typeof(MoveDownloadFileJob).FullName!,
                                false,
                                true,
                                false,
                                true
                            ),
                            new JobHeader(
                                otherJobKey,
                                null,
                                typeof(MoveDownloadFileJob).FullName!,
                                false,
                                true,
                                false,
                                true
                            ),
                        ],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.Exists(targetJobKey, CancellationToken.None))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == targetJobKey), CancellationToken.None)
            )
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [
                            new TriggerHeader(
                                new TriggerKey(targetJobKey.Name, targetJobKey.Group),
                                targetJobKey,
                                null,
                                "SIMPLE",
                                TriggerState.Normal,
                                DateTimeOffset.UtcNow,
                                null,
                                DateTimeOffset.UtcNow,
                                null,
                                null,
                                5,
                                null,
                                null,
                                0
                            ),
                        ],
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
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == otherJobKey), CancellationToken.None))
            .Returns(
                new ValueTask<PagedResult<TriggerHeader>>(
                    new PagedResult<TriggerHeader>(
                        [
                            new TriggerHeader(
                                new TriggerKey(otherJobKey.Name, otherJobKey.Group),
                                otherJobKey,
                                null,
                                "SIMPLE",
                                TriggerState.Paused,
                                DateTimeOffset.UtcNow,
                                null,
                                DateTimeOffset.UtcNow,
                                null,
                                null,
                                5,
                                null,
                                null,
                                0
                            ),
                        ],
                        false
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetJobDetail(targetJobKey, CancellationToken.None))
            .ReturnsAsync(targetJob.Object)
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetJobDetail(otherJobKey, CancellationToken.None))
            .ReturnsAsync(otherJob.Object)
            .Verifiable(Times.Never());

        // Act
        var keys = await Sut.GetCurrentlyMovingKeysByServer(targetKey.PlexServerId);

        // Assert
        keys.ShouldHaveSingleItem();
        keys.Single().Id.ShouldBe(targetKey.Id);
        keys.Single().PlexServerId.ShouldBe(targetKey.PlexServerId);
        keys.Single().PlexLibraryId.ShouldBe(targetKey.PlexLibraryId);
        Mock.Mock<IScheduler>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnOriginalFailureWithoutScheduling_WhenJobInspectionThrows(bool cancelled)
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("12ca27ec-ed7c-4159-8e51-a456ee103178"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        Exception failure = cancelled
            ? new OperationCanceledException(CancellationToken)
            : new IOException("Quartz store unavailable");
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.Exists(jobKey, CancellationToken)).ThrowsAsync(failure);

        // Act
        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        scheduler.Verify(x => x.Exists(jobKey, CancellationToken), Times.Once());
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldFail_WhenStaleJobDeletionFails()
    {
        // Arrange — the stale job exists with a completed trigger, but Quartz refuses to delete it.
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("d2f0f4e2-6d0b-4a5a-9f3a-1c2b3a4b5c6d"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);

        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .SetupSequence(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(true)
            .ReturnsAsync(true)
            .ReturnsAsync(true);
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == jobKey), CancellationToken))
            .Returns(new ValueTask<PagedResult<TriggerHeader>>(new PagedResult<TriggerHeader>([], false)))
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.DeleteJob(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken);

        // Assert — the failed deletion must surface instead of silently returning success with nothing scheduled
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Single().Message.ShouldBe($"Failed to delete stale Quartz job {jobKey}");
        Mock.Mock<IScheduler>().Verify();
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
    }

    [Test]
    [Arguments(TriggerState.None, true)]
    [Arguments(TriggerState.Complete, true)]
    [Arguments(TriggerState.Normal, false)]
    [Arguments(TriggerState.Blocked, false)]
    [Arguments(TriggerState.Executing, false)]
    public async Task ShouldResumeOnceUnlessInitialFiringIsActive_WhenRetrySharesRevision(
        TriggerState initialState,
        bool needsResume
    )
    {
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("af2d752a-5168-41ec-ae39-39607b39354a"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var payload = new MoveDownloadFileJobPayload(key, 17);
        var detail = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(jobKey)
            .UsingJobData(payload.ToJobDataMap())
            .Build();
        var next = DateTimeOffset.UtcNow.AddMinutes(1);
        var retry = new TriggerHeader(
            new TriggerKey($"{jobKey.Name}_Retry_previousFire", jobKey.Group),
            jobKey,
            null,
            "SIMPLE",
            TriggerState.Normal,
            next,
            null,
            next,
            null,
            null,
            5,
            null,
            null,
            0
        );
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.Setup(x => x.Exists(jobKey, CancellationToken)).ReturnsAsync(true);
        scheduler
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(q => q.Job == jobKey), CancellationToken))
            .ReturnsAsync(new PagedResult<TriggerHeader>([retry], false));
        scheduler.Setup(x => x.GetJobDetail(jobKey, CancellationToken)).ReturnsAsync(detail);
        scheduler
            .Setup(x => x.GetTriggerState(new TriggerKey(jobKey.Name, jobKey.Group), CancellationToken))
            .ReturnsAsync(initialState)
            .Verifiable(Times.Once());
        ITrigger? resume = null;
        scheduler
            .Setup(x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), CancellationToken))
            .Callback<ITrigger, ScheduleJobOptions, CancellationToken>((trigger, _, _) => resume = trigger)
            .ReturnsAsync(DateTimeOffset.UtcNow)
            .Verifiable(needsResume ? Times.Once() : Times.Never());

        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken, 17);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        detail.JobDataMap.GetPayload<MoveDownloadFileJobPayload>().ShouldBe(payload);
        if (needsResume)
        {
            resume.ShouldNotBeNull();
            resume.JobKey.ShouldBe(jobKey);
            resume.Key.ShouldBe(new TriggerKey($"{jobKey.Name}_Resume_17", jobKey.Group));
            resume.StartTimeUtc.ShouldBeLessThanOrEqualTo(DateTimeOffset.UtcNow);
            resume.JobDataMap.GetPayload<MoveDownloadFileJobPayload>().ShouldBe(payload);
            resume.JobDataMap.ContainsKey(MoveDownloadFileJob.RetryCountKey).ShouldBeFalse();
        }
        else
            resume.ShouldBeNull();
        scheduler.Verify();
        scheduler.Verify(x => x.DeleteJob(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()), Times.Never());
        scheduler.Verify(
            x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    It.IsAny<CancellationToken>()
                ),
            Times.Never()
        );
    }

    [Test]
    [Arguments(true, true, false)]
    [Arguments(true, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, true, true)]
    [Arguments(true, false, true)]
    [Arguments(true, true, true, true)]
    [Arguments(true, true, false, true)]
    public async Task ShouldOnlyAcceptDuplicateSchedule_WhenCompetingJobIsActive(
        bool duplicate,
        bool active,
        bool skipped,
        bool manual = false
    )
    {
        // Arrange — a competing request schedules the job after the guard but before the schedule call.
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.Parse("4a9b6c3d-1e2f-4b8a-9c7d-5e6f7a8b9c0d"),
            PlexServerId = 1,
            PlexLibraryId = 1,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        Exception failure = duplicate
            ? new ObjectAlreadyExistsException("already exists")
            : new IOException("scheduler unavailable");
        var trigger = new TriggerHeader(
            new TriggerKey(jobKey.Name, jobKey.Group),
            jobKey,
            null,
            "SIMPLE",
            active ? TriggerState.Normal : TriggerState.Complete,
            DateTimeOffset.UtcNow,
            null,
            DateTimeOffset.UtcNow,
            null,
            null,
            5,
            null,
            null,
            0
        );
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([], false))
            .Verifiable(Times.Exactly(duplicate && !active ? 2 : 1));
        Mock.Mock<IScheduler>()
            .SetupSequence(x => x.Exists(jobKey, CancellationToken))
            .ReturnsAsync(false)
            .ReturnsAsync(false)
            .ReturnsAsync(skipped)
            .ReturnsAsync(true);
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryTriggers(It.Is<TriggerQuery>(query => query.Job == jobKey), CancellationToken))
            .ReturnsAsync(new PagedResult<TriggerHeader>([trigger], false))
            .Verifiable(duplicate ? Times.Once() : Times.Never());
        Mock.Mock<IScheduler>()
            .Setup(x =>
                x.ScheduleJob(
                    It.IsAny<IJobDetail>(),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Throws(failure)
            .Verifiable(skipped ? Times.Never() : Times.Once());
        var automatic = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(jobKey)
            .UsingJobData(new MoveDownloadFileJobPayload(key).ToJobDataMap())
            .Build();
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetJobDetail(jobKey, CancellationToken))
            .ReturnsAsync(automatic)
            .Verifiable(manual ? Times.Once() : Times.Never());
        ITrigger? resume = null;
        Mock.Mock<IScheduler>()
            .Setup(x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), CancellationToken))
            .Callback<ITrigger, ScheduleJobOptions, CancellationToken>((t, _, _) => resume = t)
            .ReturnsAsync(DateTimeOffset.UtcNow)
            .Verifiable(manual ? Times.Once() : Times.Never());

        // Act
        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken, manual ? 17L : null);

        // Assert
        result.IsSuccess.ShouldBe(duplicate && active);
        if (manual)
        {
            resume.ShouldNotBeNull();
            resume.JobKey.ShouldBe(jobKey);
            resume
                .JobDataMap.GetPayload<MoveDownloadFileJobPayload>()
                .ShouldBe(new MoveDownloadFileJobPayload(key, 17));
            automatic.JobDataMap.GetPayload<MoveDownloadFileJobPayload>().ShouldBe(new MoveDownloadFileJobPayload(key));
        }
        if (duplicate && active)
            result.Errors.ShouldBeEmpty();
        else if (skipped)
            result
                .Errors.ShouldHaveSingleItem()
                .Message.ShouldBe($"Quartz job {jobKey} exists but is not queued or executing");
        else
            result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        Mock.Mock<IScheduler>().Verify();
        Mock.Mock<IScheduler>().Verify(x => x.DeleteJob(jobKey, It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldScheduleFreshJob_WhenNonDurableJobVanishesDuringManualResume(bool detailMissing)
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 2,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var automatic = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(jobKey)
            .UsingJobData(new MoveDownloadFileJobPayload(key).ToJobDataMap())
            .Build();
        var scheduler = Mock.Mock<IScheduler>();
        if (detailMissing)
        {
            scheduler.SetupSequence(x => x.Exists(jobKey, CancellationToken)).ReturnsAsync(true).ReturnsAsync(false);
        }
        else
        {
            scheduler
                .SetupSequence(x => x.Exists(jobKey, CancellationToken))
                .ReturnsAsync(true)
                .ReturnsAsync(false)
                .ReturnsAsync(false);
        }
        var fire = new FireInstance(
            "fire-1",
            new TriggerKey(jobKey.Name, jobKey.Group),
            jobKey,
            "test-scheduler",
            FireInstanceState.Executing,
            DateTimeOffset.UtcNow,
            null,
            null
        );
        scheduler.Setup(x => x.GetSchedulerInstanceId(CancellationToken)).ReturnsAsync("test-scheduler");
        scheduler
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q => q.State == FireInstanceState.Executing),
                    CancellationToken
                )
            )
            .ReturnsAsync(new PagedResult<FireInstance>([fire], false));
        scheduler
            .Setup(x => x.GetJobDetail(jobKey, CancellationToken))
            .ReturnsAsync(detailMissing ? null : automatic)
            .Verifiable(Times.Once());
        if (!detailMissing)
        {
            scheduler
                .Setup(x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), CancellationToken))
                .ThrowsAsync(new JobPersistenceException("Job no longer exists"))
                .Verifiable(Times.Once());
        }
        IJobDetail? freshJob = null;
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(j => j.Key == jobKey),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .Callback<IJobDetail, ITrigger, ScheduleJobOptions, CancellationToken>((job, _, _, _) => freshJob = job)
            .ReturnsAsync(DateTimeOffset.UtcNow)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken, resumeRevision: 9L);

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        freshJob.ShouldNotBeNull();
        freshJob.JobDataMap.GetPayload<MoveDownloadFileJobPayload>().ShouldBe(new MoveDownloadFileJobPayload(key, 9L));
        scheduler.Verify();
    }

    [Test]
    public async Task ShouldAttachResumeTrigger_WhenFreshScheduleRacesAutomaticJobRecreation()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.MovieData,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 2,
        };
        var jobKey = MoveDownloadFileJob.GetJobKey(key.Id);
        var automatic = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(jobKey)
            .UsingJobData(new MoveDownloadFileJobPayload(key).ToJobDataMap())
            .Build();
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupSequence(x => x.Exists(jobKey, CancellationToken)).ReturnsAsync(true).ReturnsAsync(false);
        var fire = new FireInstance(
            "fire-1",
            new TriggerKey(jobKey.Name, jobKey.Group),
            jobKey,
            "test-scheduler",
            FireInstanceState.Executing,
            DateTimeOffset.UtcNow,
            null,
            null
        );
        scheduler.Setup(x => x.GetSchedulerInstanceId(CancellationToken)).ReturnsAsync("test-scheduler");
        scheduler
            .Setup(x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q => q.State == FireInstanceState.Executing),
                    CancellationToken
                )
            )
            .ReturnsAsync(new PagedResult<FireInstance>([fire], false));
        scheduler
            .SetupSequence(x => x.GetJobDetail(jobKey, CancellationToken))
            .ReturnsAsync((IJobDetail?)null)
            .ReturnsAsync(automatic);
        scheduler
            .Setup(x =>
                x.ScheduleJob(
                    It.Is<IJobDetail>(j => j.Key == jobKey),
                    It.IsAny<ITrigger>(),
                    It.IsAny<ScheduleJobOptions>(),
                    CancellationToken
                )
            )
            .ThrowsAsync(new ObjectAlreadyExistsException("Automatic job recreated"))
            .Verifiable(Times.Once());
        ITrigger? resumeTrigger = null;
        scheduler
            .Setup(x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), CancellationToken))
            .Callback<ITrigger, ScheduleJobOptions, CancellationToken>((trigger, _, _) => resumeTrigger = trigger)
            .ReturnsAsync(DateTimeOffset.UtcNow)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.StartMoveDownloadFileJob(key, CancellationToken, resumeRevision: 12L);

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        resumeTrigger.ShouldNotBeNull();
        resumeTrigger
            .JobDataMap.GetPayload<MoveDownloadFileJobPayload>()
            .ShouldBe(new MoveDownloadFileJobPayload(key, 12L));
        scheduler.Verify();
    }
}
