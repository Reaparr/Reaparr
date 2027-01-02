namespace Reaparr.Application;

public class GetAllFolderPathsEndpoint : EndpointWithoutRequest<List<FolderPathDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly INotificationIntegration _notificationIntegration;

    public GetAllFolderPathsEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        INotificationIntegration notificationIntegration
    )
    {
        _log = log.ForContext<GetAllFolderPathsEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _notificationIntegration = notificationIntegration;
    }

    public override void Configure()
    {
        Get(ApiRoutes.FolderPathController + "/");

        Description(x => x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<List<FolderPathDTO>>)));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext);
        var folderPathResults = await _commandExecutor.Send(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = await _dbContext.FolderPaths.ToListAsync(ct) },
            ct
        );

        if (folderPathResults.IsCancelledOrFailed)
        {
            await Send.FluentResult(folderPathResults.LogIfFailed(), ct);
            return;
        }
        foreach (var observation in folderPathResults.Value)
            await _notificationIntegration.TrackStorageObservationAsync(observation);

        await Send.FluentResult(
            Result.Ok(
                folderPathResults.Value.ConvertAll(x => x.FolderPath.ToDTO(x.DirectoryExists, x.Health, x.HealthReason))
            ),
            ct
        );
    }
}
