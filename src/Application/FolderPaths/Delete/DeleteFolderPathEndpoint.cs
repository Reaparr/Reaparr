namespace Reaparr.Application;

public record DeleteFolderPathEndpointRequest(int Id);

public class DeleteFolderPathEndpointRequestValidator : Validator<DeleteFolderPathEndpointRequest>
{
    public DeleteFolderPathEndpointRequestValidator()
    {
        RuleFor(x => x.Id)
            .GreaterThanOrEqualTo(10)
            .WithMessage("Cannot delete reserved folder paths with an Id less than 10");
    }
}

public class DeleteFolderPathEndpoint : Endpoint<DeleteFolderPathEndpointRequest, BaseResultDTO>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ITelemetry _telemetry;

    public DeleteFolderPathEndpoint(ILogger log, IReaparrDbContext dbContext, ITelemetry telemetry)
    {
        _log = log.ForContext<DeleteFolderPathEndpoint>();
        _dbContext = dbContext;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Delete(ApiRoutes.FolderPathController + "/{Id}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(DeleteFolderPathEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        // Keep the ownership decision and deletion together: an assignment must not slip between them.
        var deletion = await _dbContext.ExecuteTransactionAsync(
            async (db, token) =>
            {
                var folder = db.FolderPaths.Where(x => x.Id == req.Id);
                var owner = await folder
                    .Select(x =>
                        db.PlexLibraries.IgnoreIsEnabledFilter().Any(library => library.DefaultDestinationId == x.Id)
                            ? "a Plex library"
                        : db.SonarrIntegrations.Any(integration => integration.DownloadFolderId == x.Id)
                            ? "a Sonarr integration"
                        : db.RadarrIntegrations.Any(integration => integration.DownloadFolderId == x.Id)
                            ? "a Radarr integration"
                        : null
                    )
                    .SingleOrDefaultAsync(token);
                return (Owner: owner, Count: owner is null ? await folder.ExecuteDeleteAsync(token) : 0);
            },
            ct
        );
        if (deletion.IsCancelledOrFailed)
        {
            await Send.FluentResult(deletion.LogIfFailed().ToResult(), ct);
            return;
        }
        var (blockingOwner, deletedCount) = deletion.Value;
        if (blockingOwner is not null)
        {
            await Send.FluentResult(
                ResultExtensions.Create400BadRequestResult(
                    $"This folder is assigned to {blockingOwner}. Choose another folder there before deleting it."
                ),
                ct
            );
            return;
        }

        _log.Here()
            .Debug("Deleted {FolderPathName} with Id: {CommandId} from the database", nameof(FolderPath), req.Id);

        _telemetry.FolderPathDeleted(req.Id, deletedCount);

        await Send.FluentResult(Result.Ok(), ct);
    }
}
