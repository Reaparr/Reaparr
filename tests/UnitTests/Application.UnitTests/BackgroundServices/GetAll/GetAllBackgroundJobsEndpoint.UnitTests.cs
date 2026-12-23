using Quartz;

namespace Reaparr.Application.UnitTests;

public class GetAllBackgroundJobsEndpointUnitTests
    : BaseEndpointUnitTest<
        GetAllBackgroundJobsEndpoint,
        GetAllBackgroundJobsEndpointRequest,
        ResultDTO<List<JobStatusUpdateDTO>>
    >
{
    private void SetupCommandExecutor(IEnumerable<JobStatusUpdate<string>> updates)
    {
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<GetRunningBackgroundJobsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(updates.ToList()))
            .Verifiable(Times.Once());
    }

    private void SetupScheduler()
    {
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupGet(x => x.SchedulerName).Returns("Reaparr Scheduler");
        scheduler.Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>())).ReturnsAsync("test-scheduler");
    }

    [Test]
    public async Task ShouldWaitForSchedulerIdentity_WhenFinishedFiresAreFilteredDuringStartup()
    {
        // Arrange
        await SetupDatabase(69100);
        var running = new JobStatusUpdate<string>(JobTypes.CheckForUpdateJob, JobStatus.Started, "{}", "running");
        SetupCommandExecutor([running]);
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupGet(x => x.SchedulerName).Returns("Reaparr Scheduler");
        var identity = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<string>(identity.Task));

        // Act
        var request = TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());
        request.IsCompleted.ShouldBeFalse();
        identity.SetResult("test-scheduler");
        var response = (await request).Response;

        // Assert
        response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Value.ShouldNotBeNull();
        response.Value.Select(x => x.Id).ShouldBe([running.Id]);
    }

    [Test]
    public async Task ShouldReturnEmptyList_WhenNoBackgroundJobIsRunning()
    {
        // Arrange
        SetupCommandExecutor([]);
        SetupScheduler();

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());
        var resultDTO = endpointResult.Response;

        // Assert
        resultDTO.ShouldNotBeNull();
        resultDTO.IsSuccess.ShouldBeTrue();
        var responseValue = resultDTO.Value;
        responseValue.ShouldNotBeNull();
        responseValue.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldReturnJobStatusUpdate_WhenABackgroundJobIsRunning()
    {
        // Arrange
        await SetupDatabase(69101);
        var jobUpdate = new JobStatusUpdate<string>(JobTypes.DownloadJob, JobStatus.Started, Guid.NewGuid().ToString());
        SetupCommandExecutor([jobUpdate]);
        SetupScheduler();

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());
        var resultDTO = endpointResult.Response;

        // Assert
        resultDTO.ShouldNotBeNull();
        resultDTO.IsSuccess.ShouldBeTrue();
        var responseValue = resultDTO.Value;
        responseValue.ShouldNotBeNull();
        responseValue.Count.ShouldBe(1);

        foreach (var value in responseValue)
        {
            value.Id.ShouldBe(jobUpdate.Id);
            value.JobType.ShouldBe(jobUpdate.JobType);
            value.Status.ShouldBe(jobUpdate.Status);
            value.JobStartTime.ShouldBe(jobUpdate.JobStartTime);
        }
    }

    [Test]
    public async Task ShouldReturnTypedJobStatusUpdate_WhenABackgroundJobIsRunning()
    {
        // Arrange
        await SetupDatabase(69102);

        var downloadJobUpdate = new JobStatusUpdate<string>(
            JobTypes.DownloadJob,
            JobStatus.Started,
            "{\"downloadTaskKey\":{\"id\":\"00000000-0000-0000-0000-000000000001\",\"type\":\"TvShow\",\"plexServerId\":1,\"plexLibraryId\":1}}",
            Guid.NewGuid().ToString()
        );

        var inspectPlexServerJobUpdate = new JobStatusUpdate<string>(
            JobTypes.InspectPlexServerJob,
            JobStatus.Started,
            "{\"plexServerIds\":[1,2,3,4,5]}",
            Guid.NewGuid().ToString()
        );

        var moveDownloadJobUpdate = new JobStatusUpdate<string>(
            JobTypes.MoveDownloadFileJob,
            JobStatus.Started,
            "{\"downloadTaskKey\":{\"id\":\"00000000-0000-0000-0000-000000000002\",\"type\":\"TvShow\",\"plexServerId\":1,\"plexLibraryId\":1}}",
            Guid.NewGuid().ToString()
        );

        var checkAllConnectionsStatusJobUpdate = new JobStatusUpdate<string>(
            JobTypes.CheckAllConnectionsStatusByPlexServerJob,
            JobStatus.Started,
            "{\"plexServersWithConnectionIds\":{}}",
            Guid.NewGuid().ToString()
        );

        var list = new List<JobStatusUpdate<string>>
        {
            downloadJobUpdate,
            inspectPlexServerJobUpdate,
            moveDownloadJobUpdate,
            checkAllConnectionsStatusJobUpdate,
        };

        SetupCommandExecutor(list);
        SetupScheduler();

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());
        var resultDTO = endpointResult.Response;

        // Assert
        resultDTO.ShouldNotBeNull();
        resultDTO.IsSuccess.ShouldBeTrue();
        var responseValue = resultDTO.Value;
        responseValue.ShouldNotBeNull();
        responseValue.Count.ShouldBe(list.Count);

        // Validate each job type
        ValidateJobStatusUpdate(responseValue[0], downloadJobUpdate);
        ValidateJobStatusUpdate(responseValue[1], inspectPlexServerJobUpdate);
        ValidateJobStatusUpdate(responseValue[2], moveDownloadJobUpdate);
        ValidateJobStatusUpdate(responseValue[3], checkAllConnectionsStatusJobUpdate);

        static void ValidateJobStatusUpdate(JobStatusUpdateDTO actual, JobStatusUpdate<string> expected)
        {
            actual.ShouldNotBeNull();
            actual.Id.ShouldBe(expected.Id);
            actual.JobType.ShouldBe(expected.JobType);
            actual.Status.ShouldBe(expected.Status);
            actual.JobStartTime.ShouldBe(expected.JobStartTime);
            actual.JsonString.ShouldBe(expected.Data);
        }
    }

    [Test]
    public async Task ShouldOmitFinishedFiresButIgnoreOutcomesFromAnEarlierSchedulerInstance()
    {
        await SetupDatabase(69103);
        var finished = new JobStatusUpdate<string>(JobTypes.CheckForUpdateJob, JobStatus.Started, "{}", "finished");
        var active = new JobStatusUpdate<string>(JobTypes.CheckForUpdateJob, JobStatus.Started, "{}", "active");
        SetupCommandExecutor([finished, active]);
        SetupScheduler();
        await IDbContext.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO QRTZ_EXECUTION_HISTORY
                (SCHED_NAME, ENTRY_ID, INSTANCE_NAME, FIRE_INSTANCE_ID, JOB_NAME, JOB_GROUP, TRIGGER_NAME, TRIGGER_GROUP, FIRED_TIME, RUN_TIME, SUCCEEDED)
            VALUES
                ('Reaparr Scheduler', 'old', 'previous', {active.Id}, 'job-active', 'CheckForUpdateJob', 'a', 'jobs', 1, 1, 1),
                ('Reaparr Scheduler', 'new', 'test-scheduler', {finished.Id}, 'job-finished', 'CheckForUpdateJob', 'b', 'jobs', 2, 1, 0)
            """,
            CancellationToken
        );

        var result = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());

        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeTrue();
        result.Response.Value.ShouldNotBeNull();
        result.Response.Value.Select(x => x.Id).ShouldBe([active.Id]);
    }
}
