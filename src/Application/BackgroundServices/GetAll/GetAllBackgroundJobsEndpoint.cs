namespace Reaparr.Application;

public record GetAllBackgroundJobsEndpointRequest
{
    /// <summary>
    /// NOTE: This constructor is needed to make the query param optional in the front-end typescript-api generation.
    /// </summary>
    [SetsRequiredMembers]
    public GetAllBackgroundJobsEndpointRequest(bool useMockData = false)
    {
        UseMockData = useMockData;
    }

    [QueryParam, BindFrom("UseMockData")]
    public required bool UseMockData { get; init; }
}

public class GetAllBackgroundJobsEndpoint
    : Endpoint<GetAllBackgroundJobsEndpointRequest, ResultDTO<List<JobStatusUpdateDTO>>>
{
    private readonly IScheduler _schedulerService;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetAllBackgroundJobsEndpoint(
        IScheduler schedulerService,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor
    )
    {
        _schedulerService = schedulerService;
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public override void Configure()
    {
        Get(ApiRoutes.BackgroundJobsController);
        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<List<JobStatusUpdateDTO>>))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetAllBackgroundJobsEndpointRequest req, CancellationToken ct)
    {
        if (req.UseMockData)
        {
            await Send.FluentResult(Result.Ok(MockData()), ct);
        }
        else
        {
            var result = await _commandExecutor.Send(new GetRunningBackgroundJobsCommand(), ct);
            if (result.IsCancelledOrFailed)
            {
                await Send.FluentResult(result.ToResult().LogIfFailed(), ct);
                return;
            }
            var updates = result.Value;
            if (updates.Count > 0)
            {
                // Quartz can record the outcome before releasing the running fire. Match only this scheduler boot.
                var instanceId = await _schedulerService.GetSchedulerInstanceId(ct);
                var ids = updates.Select(x => x.Id).ToArray();
                var finished = await _dbContext
                    .SqlQuery<string>(
                        $"""
                        SELECT FIRE_INSTANCE_ID AS Value FROM QRTZ_EXECUTION_HISTORY
                        WHERE SCHED_NAME = {_schedulerService.SchedulerName}
                          AND INSTANCE_NAME = {instanceId}
                        """
                    )
                    .Where(id => ids.Contains(id))
                    .ToHashSetAsync(ct);
                updates.RemoveAll(job => finished.Contains(job.Id));
            }

            await Send.FluentResult(Result.Ok(updates), x => x.ToDTO(), ct);
        }
    }

    private List<JobStatusUpdateDTO> MockData()
    {
        var downloadJobUpdate = new JobStatusUpdate<DownloadJobUpdateDTO>(
            JobTypes.DownloadJob,
            JobStatus.Started,
            new DownloadJobUpdateDTO
            {
                Id = new DownloadTaskKey
                {
                    Type = DownloadTaskType.TvShow,
                    Id = Guid.NewGuid(),
                    PlexServerId = 1,
                    PlexLibraryId = 1,
                },
            },
            Guid.NewGuid().ToString()
        );

        var inspectPlexServerJobUpdate = new JobStatusUpdate<InspectPlexServerJobUpdateDTO>(
            JobTypes.InspectPlexServerJob,
            JobStatus.Started,
            new InspectPlexServerJobUpdateDTO { PlexServerIds = [1, 2, 3, 4, 5] },
            Guid.NewGuid().ToString()
        );

        var moveDownloadJobUpdate = new JobStatusUpdate<MoveDownloadFileJobUpdateDTO>(
            JobTypes.MoveDownloadFileJob,
            JobStatus.Started,
            new MoveDownloadFileJobUpdateDTO
            {
                DownloadTaskId = new DownloadTaskKey
                {
                    Type = DownloadTaskType.Movie,
                    Id = Guid.NewGuid(),
                    PlexServerId = 2,
                    PlexLibraryId = 3,
                },
            },
            Guid.NewGuid().ToString()
        );

        var checkAllConnectionsStatusJobUpdate = new JobStatusUpdate<CheckAllConnectionStatusUpdateDTO>(
            JobTypes.CheckAllConnectionsStatusByPlexServerJob,
            JobStatus.Started,
            new CheckAllConnectionStatusUpdateDTO { PlexServersWithConnectionIds = new Dictionary<int, List<int>>() },
            Guid.NewGuid().ToString()
        );

        return
        [
            downloadJobUpdate.ToDTO(),
            inspectPlexServerJobUpdate.ToDTO(),
            moveDownloadJobUpdate.ToDTO(),
            checkAllConnectionsStatusJobUpdate.ToDTO(),
        ];
    }
}
