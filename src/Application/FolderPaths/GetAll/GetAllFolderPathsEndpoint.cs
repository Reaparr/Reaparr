namespace Reaparr.Application;

public class GetAllFolderPathsEndpoint : EndpointWithoutRequest<List<FolderPathDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetAllFolderPathsEndpoint(ILogger log, IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _log = log.ForContext<GetAllFolderPathsEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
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

        await Send.FluentResult(Result.Ok(folderPathResults.Value.Select(x => x.ToDTO()).ToList()), ct);
    }
}
