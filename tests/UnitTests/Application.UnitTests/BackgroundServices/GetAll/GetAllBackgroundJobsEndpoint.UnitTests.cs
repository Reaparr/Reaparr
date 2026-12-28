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
            .Setup(x => x.Send(new GetRunningBackgroundJobsCommand(), CancellationToken))
            .ReturnsAsync(Result.Ok(updates.ToList()))
            .Verifiable(Times.Once());
    }

    private void SetupScheduler()
    {
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupGet(x => x.SchedulerName).Returns("Reaparr Scheduler");
        scheduler.Setup(x => x.GetSchedulerInstanceId(CancellationToken)).ReturnsAsync("test-scheduler");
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

        // Act
        var endpointResult = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());
        var resultDTO = endpointResult.Response;

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        resultDTO.ShouldNotBeNull();
        resultDTO.IsSuccess.ShouldBeTrue();
        resultDTO.Errors.ShouldBeEmpty();
        resultDTO.Value.ShouldNotBeNull().ShouldBeEmpty();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnFileTaskKeysWithoutQueryingQuartz_WhenMockDataIsRequested()
    {
        var result = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest(useMockData: true));

        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.ShouldBeEmpty();
        var updates = response.Value.ShouldNotBeNull();
        updates
            .Select(x => x.JobType)
            .ShouldBe([
                JobTypes.DownloadJob,
                JobTypes.InspectPlexServerJob,
                JobTypes.MoveDownloadFileJob,
                JobTypes.CheckAllConnectionsStatusByPlexServerJob,
            ]);
        updates.Select(x => x.Id).Distinct().Count().ShouldBe(4);
        foreach (var update in updates)
        {
            Guid.Parse(update.Id).ShouldNotBe(Guid.Empty);
            update.Status.ShouldBe(JobStatus.Started);
            update.JobStartTime.Kind.ShouldBe(DateTimeKind.Utc);
        }
        AssertFileKey(updates[0], DownloadTaskType.EpisodeData, 1, 1);
        updates[1].JsonString.ShouldBe("""{"plexServerIds":[1,2,3,4,5]}""");
        AssertFileKey(updates[2], DownloadTaskType.MovieData, 2, 3);
        updates[3].JsonString.ShouldBe("{}");
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();

        static void AssertFileKey(JobStatusUpdateDTO update, DownloadTaskType type, int serverId, int libraryId)
        {
            using var json = JsonDocument.Parse(update.JsonString);
            json.RootElement.EnumerateObject().Select(x => x.Name).ShouldBe(["downloadTaskKey"]);
            var key = json.RootElement.GetProperty("downloadTaskKey");
            key.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty);
            key.GetProperty("type").GetString().ShouldBe(type.ToString());
            key.GetProperty("plexServerId").GetInt32().ShouldBe(serverId);
            key.GetProperty("plexLibraryId").GetInt32().ShouldBe(libraryId);
        }
    }

    [Test]
    [Arguments(false, StatusCodes.Status503ServiceUnavailable)]
    [Arguments(true, StatusCodes.Status500InternalServerError)]
    public async Task ShouldReturnTheCommandErrorWithoutReadingHistory_WhenSnapshotFailsOrIsCancelled(
        bool cancelled,
        int expectedStatus
    )
    {
        var failure = cancelled
            ? ResultExtensions.TaskIsCancelled("running jobs")
            : Result.Fail(
                new Error("Scheduler unavailable").WithMetadata(ResultExtensions.StatusCodeName, expectedStatus)
            );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetRunningBackgroundJobsCommand(), CancellationToken))
            .ReturnsAsync(Result.Fail<List<JobStatusUpdate<string>>>(failure.Errors))
            .Verifiable(Times.Once());

        var result = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());

        result.StatusCode.ShouldBe(expectedStatus);
        var response = result.Response.ShouldNotBeNull();
        response.StatusCode.ShouldBe(expectedStatus);
        response.IsSuccess.ShouldBeFalse();
        response.Value.ShouldBeNull();
        response
            .Errors.Single()
            .Message.ShouldBe(cancelled ? "The task running jobs was cancelled" : "Scheduler unavailable");
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnJobStatusUpdate_WhenABackgroundJobIsRunning()
    {
        // Arrange
        await SetupDatabase(69101);
        var jobUpdate = new JobStatusUpdate<string>(
            JobTypes.DeletePlexServerJob,
            JobStatus.Started,
            """{"plexServerId":17,"deletedCount":1250,"totalCount":2048,"serverName":"Alpha","category":"Episodes"}""",
            "delete-17",
            new DateTime(2026, 11, 18, 11, 31, 19, DateTimeKind.Utc)
        );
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
        var value = responseValue.Single();
        value.Id.ShouldBe(jobUpdate.Id);
        value.JobType.ShouldBe(jobUpdate.JobType);
        value.Status.ShouldBe(jobUpdate.Status);
        value.JobStartTime.ShouldBe(jobUpdate.JobStartTime);
        value.JsonString.ShouldBe(jobUpdate.Data);
    }

    [Test]
    public async Task ShouldReturnTypedJobStatusUpdate_WhenABackgroundJobIsRunning()
    {
        // Arrange
        await SetupDatabase(69102);
        var started = new DateTime(2026, 11, 18, 11, 32, 0, DateTimeKind.Utc);

        var downloadJobUpdate = new JobStatusUpdate<string>(
            JobTypes.DownloadJob,
            JobStatus.Started,
            """{"downloadTaskKey":{"id":"00000000-0000-0000-0000-000000000001","type":"EpisodeData","plexServerId":1,"plexLibraryId":1}}""",
            "download-fire",
            started
        );

        var inspectPlexServerJobUpdate = new JobStatusUpdate<string>(
            JobTypes.InspectPlexServerJob,
            JobStatus.Started,
            "{\"plexServerIds\":[1,2,3,4,5]}",
            "inspect-fire",
            started.AddSeconds(1)
        );

        var moveDownloadJobUpdate = new JobStatusUpdate<string>(
            JobTypes.MoveDownloadFileJob,
            JobStatus.Started,
            """{"downloadTaskKey":{"id":"00000000-0000-0000-0000-000000000002","type":"MovieData","plexServerId":2,"plexLibraryId":3}}""",
            "move-fire",
            started.AddSeconds(2)
        );

        var checkAllConnectionsStatusJobUpdate = new JobStatusUpdate<string>(
            JobTypes.CheckAllConnectionsStatusByPlexServerJob,
            JobStatus.Started,
            "{}",
            "connections-fire",
            started.AddSeconds(3)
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
        var started = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        var finished = new JobStatusUpdate<string>(
            JobTypes.CheckForUpdateJob,
            JobStatus.Started,
            "{}",
            "finished",
            started
        );
        var active = new JobStatusUpdate<string>(
            JobTypes.CheckForUpdateJob,
            JobStatus.Started,
            "{}",
            "active",
            started
        );
        var otherScheduler = new JobStatusUpdate<string>(
            JobTypes.OptimizeDatabaseJob,
            JobStatus.Started,
            "{}",
            "other",
            started
        );
        const string comparison = """{"ownedPlexLibraryId":41,"remotePlexLibraryId":73}""";
        var previous = new JobStatusUpdate<string>(
            JobTypes.LibraryComparisonJob,
            JobStatus.Started,
            comparison,
            "comparison-old",
            started
        );
        var current = new JobStatusUpdate<string>(
            JobTypes.LibraryComparisonJob,
            JobStatus.Started,
            comparison,
            "comparison-new",
            started.AddMinutes(1)
        );
        SetupCommandExecutor([finished, active, previous, otherScheduler, current]);
        SetupScheduler();
        await IDbContext.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO QRTZ_EXECUTION_HISTORY
                (SCHED_NAME, ENTRY_ID, INSTANCE_NAME, FIRE_INSTANCE_ID, JOB_NAME, JOB_GROUP, TRIGGER_NAME, TRIGGER_GROUP, FIRED_TIME, RUN_TIME, SUCCEEDED)
            VALUES
                ('Reaparr Scheduler', 'old', 'previous', {active.Id}, 'job-active', 'CheckForUpdateJob', 'a', 'jobs', 1, 1, 1),
                ('Reaparr Scheduler', 'new', 'test-scheduler', {finished.Id}, 'job-finished', 'CheckForUpdateJob', 'b', 'jobs', 2, 1, 0),
                ('Other Scheduler', 'foreign', 'test-scheduler', {otherScheduler.Id}, 'optimize', 'OptimizeDatabaseJob', 'c', 'jobs', 3, 1, 1),
                ('Reaparr Scheduler', 'completed', 'test-scheduler', {previous.Id}, 'LibraryComparisonJob_41_73', 'LibraryComparisonJob', 'd', 'jobs', 4, 1, 1),
                ('Reaparr Scheduler', {active.Id}, 'test-scheduler', NULL, 'job-active', 'CheckForUpdateJob', 'e', 'jobs', 5, 1, 1)
            """,
            CancellationToken
        );

        var result = await TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());

        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeTrue();
        result.Response.Errors.ShouldBeEmpty();
        result.Response.Value.ShouldNotBeNull();
        result.Response.Value.Select(x => x.Id).ShouldBe([active.Id, otherScheduler.Id, current.Id]);
        var comparisonUpdate = result.Response.Value[2];
        comparisonUpdate.JobType.ShouldBe(JobTypes.LibraryComparisonJob);
        comparisonUpdate.Status.ShouldBe(JobStatus.Started);
        comparisonUpdate.JobStartTime.ShouldBe(current.JobStartTime);
        comparisonUpdate.JobStartTime.Kind.ShouldBe(DateTimeKind.Utc);
        comparisonUpdate.JsonString.ShouldBe(comparison);
    }
}
