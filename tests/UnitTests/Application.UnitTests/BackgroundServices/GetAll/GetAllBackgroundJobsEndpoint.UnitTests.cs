using Quartz;

namespace Reaparr.Application.UnitTests;

public class GetAllBackgroundJobsEndpointUnitTests
    : BaseEndpointUnitTest<
        GetAllBackgroundJobsEndpoint,
        GetAllBackgroundJobsEndpointRequest,
        ResultDTO<List<JobStatusUpdateDTO>>
    >
{
    private string ToJsonString<T>(T value) =>
        value is null ? string.Empty : JsonSerializer.Serialize(value, DefaultJsonSerializerOptions.ConfigStandard);

    private void SetupScheduler(IEnumerable<IJobExecutionContext> executingJobs)
    {
        var executionContexts = executingJobs.ToList();
        var scheduler = Mock.Mock<IScheduler>();
        scheduler.SetupGet(x => x.SchedulerName).Returns("Reaparr Scheduler");
        scheduler.Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>())).ReturnsAsync("test-scheduler");
        var firingItems = executionContexts
            .Select(context =>
            {
                var key = context.JobDetail.Key;
                return new FireInstance(
                    context.FireInstanceId,
                    new TriggerKey(key.Name, key.Group),
                    key,
                    "test-scheduler",
                    FireInstanceState.Executing,
                    context.FireTimeUtc,
                    context.ScheduledFireTimeUtc,
                    null
                );
            })
            .ToArray();
        scheduler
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
            .Returns(new ValueTask<PagedResult<FireInstance>>(new PagedResult<FireInstance>(firingItems, false)));
        var details = executionContexts.Select(context => context.JobDetail).ToList();
        scheduler
            .Setup(x =>
                x.GetJobDetails(
                    It.Is<IReadOnlyCollection<JobKey>>(keys =>
                        keys.SequenceEqual(details.Select(detail => detail.Key))
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(new ValueTask<List<IJobDetail>>(details));
    }

    private static IJobExecutionContext CreateExecutingJob(JobStatusUpdate<string> update)
    {
        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.Key).Returns(new JobKey($"job-{update.Id}", update.JobType.ToString()));
        jobDetail.SetupGet(x => x.JobDataMap).Returns(CreateJobDataMap(update));
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);
        context.SetupGet(x => x.FireInstanceId).Returns(update.Id);
        context.SetupGet(x => x.MergedJobDataMap).Returns(CreateJobDataMap(update));
        context
            .SetupGet(x => x.FireTimeUtc)
            .Returns(new DateTimeOffset(DateTime.SpecifyKind(update.JobStartTime, DateTimeKind.Utc)));
        return context.Object;
    }

    private static DownloadTaskKey GetDownloadTaskKey(string data)
    {
        if (Guid.TryParse(data, out var id))
        {
            return new DownloadTaskKey
            {
                Type = DownloadTaskType.TvShow,
                Id = id,
                PlexServerId = 1,
                PlexLibraryId = 1,
            };
        }

        return JsonSerializer.Deserialize<DownloadJobUpdateDTO>(data, DefaultJsonSerializerOptions.ConfigStandard)?.Id
            ?? throw new JsonException("Download job data did not contain a task key.");
    }

    private static JobDataMap CreateJobDataMap(JobStatusUpdate<string> update)
    {
        return update.JobType switch
        {
            JobTypes.DownloadJob => new DownloadJobPayload(GetDownloadTaskKey(update.Data)).ToJobDataMap(),
            JobTypes.MoveDownloadFileJob => new MoveDownloadFileJobPayload(
                JsonSerializer
                    .Deserialize<MoveDownloadFileJobUpdateDTO>(
                        update.Data,
                        DefaultJsonSerializerOptions.ConfigStandard
                    )!
                    .DownloadTaskId
            ).ToJobDataMap(),
            JobTypes.InspectPlexServerJob => new InspectPlexServerJobPayload(
                JsonSerializer
                    .Deserialize<InspectPlexServerJobUpdateDTO>(
                        update.Data,
                        DefaultJsonSerializerOptions.ConfigStandard
                    )!
                    .PlexServerIds
            ).ToJobDataMap(),
            _ => new JobDataMap(),
        };
    }

    private static string ExpectedPayloadJson(JobStatusUpdate<string> update) =>
        update.JobType switch
        {
            JobTypes.DownloadJob => JsonSerializer.Serialize(
                new DownloadJobPayload(Deserialize<DownloadJobUpdateDTO>(update.Data).Id),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.MoveDownloadFileJob => JsonSerializer.Serialize(
                new MoveDownloadFileJobPayload(Deserialize<MoveDownloadFileJobUpdateDTO>(update.Data).DownloadTaskId),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            JobTypes.InspectPlexServerJob => JsonSerializer.Serialize(
                new InspectPlexServerJobPayload(Deserialize<InspectPlexServerJobUpdateDTO>(update.Data).PlexServerIds),
                DefaultJsonSerializerOptions.ConfigStandard
            ),
            _ => "{}",
        };

    private static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, DefaultJsonSerializerOptions.ConfigStandard)!;

    [Test]
    public async Task ShouldWaitForSchedulerIdentity_WhenBackgroundJobsAreRequestedDuringStartup()
    {
        // Arrange
        SetupScheduler([]);
        var scheduler = Mock.Mock<IScheduler>();
        var identity = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<string>(identity.Task));

        // Act
        var request = TestEndpointHandleAsync(new GetAllBackgroundJobsEndpointRequest());
        request.IsCompleted.ShouldBeFalse();
        scheduler.Verify(
            x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        identity.SetResult("test-scheduler");
        var response = (await request).Response;

        // Assert
        response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Value.ShouldNotBeNull().ShouldBeEmpty();
        scheduler.Verify(
            x =>
                x.QueryFireInstances(
                    It.Is<FireInstanceQuery>(q => q.SchedulerInstanceId == "test-scheduler"),
                    It.IsAny<CancellationToken>()
                ),
            Times.Once()
        );
    }

    [Test]
    public async Task ShouldReturnEmptyList_WhenNoBackgroundJobIsRunning()
    {
        // Arrange
        SetupScheduler([]);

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
        SetupScheduler([CreateExecutingJob(jobUpdate)]);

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
        var downloadJobUpdatePayload = new DownloadJobUpdateDTO
        {
            Id = new DownloadTaskKey
            {
                Type = DownloadTaskType.TvShow,
                Id = Guid.NewGuid(),
                PlexServerId = 1,
                PlexLibraryId = 1,
            },
        };
        var downloadJobUpdate = new JobStatusUpdate<string>(
            JobTypes.DownloadJob,
            JobStatus.Started,
            ToJsonString(downloadJobUpdatePayload),
            Guid.NewGuid().ToString()
        );

        var inspectPlexServerJobUpdatePayload = new InspectPlexServerJobUpdateDTO { PlexServerIds = [1, 2, 3, 4, 5] };
        var inspectPlexServerJobUpdate = new JobStatusUpdate<string>(
            JobTypes.InspectPlexServerJob,
            JobStatus.Started,
            ToJsonString(inspectPlexServerJobUpdatePayload),
            Guid.NewGuid().ToString()
        );

        var moveDownloadJobUpdatePayload = new MoveDownloadFileJobUpdateDTO
        {
            DownloadTaskId = new DownloadTaskKey
            {
                Type = DownloadTaskType.TvShow,
                Id = Guid.NewGuid(),
                PlexServerId = 1,
                PlexLibraryId = 1,
            },
        };

        var moveDownloadJobUpdate = new JobStatusUpdate<string>(
            JobTypes.MoveDownloadFileJob,
            JobStatus.Started,
            ToJsonString(moveDownloadJobUpdatePayload),
            Guid.NewGuid().ToString()
        );

        var checkAllConnectionsStatusJobUpdatePayload = new CheckAllConnectionStatusUpdateDTO
        {
            PlexServersWithConnectionIds = new Dictionary<int, List<int>>(),
        };
        var checkAllConnectionsStatusJobUpdate = new JobStatusUpdate<string>(
            JobTypes.CheckAllConnectionsStatusByPlexServerJob,
            JobStatus.Started,
            ToJsonString(checkAllConnectionsStatusJobUpdatePayload),
            Guid.NewGuid().ToString()
        );

        var list = new List<JobStatusUpdate<string>>
        {
            downloadJobUpdate,
            inspectPlexServerJobUpdate,
            moveDownloadJobUpdate,
            checkAllConnectionsStatusJobUpdate,
        };

        SetupScheduler(list.Select(CreateExecutingJob));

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
            actual.JsonString.ShouldBe(ExpectedPayloadJson(expected));
        }
    }

    [Test]
    public async Task ShouldOmitFinishedFiresButIgnoreOutcomesFromAnEarlierSchedulerInstance()
    {
        await SetupDatabase(69103);
        var finished = new JobStatusUpdate<string>(JobTypes.CheckForUpdateJob, JobStatus.Started, "{}", "finished");
        var active = new JobStatusUpdate<string>(JobTypes.CheckForUpdateJob, JobStatus.Started, "{}", "active");
        SetupScheduler([CreateExecutingJob(finished), CreateExecutingJob(active)]);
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
