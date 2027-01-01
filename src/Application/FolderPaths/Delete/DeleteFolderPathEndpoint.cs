namespace Reaparr.Application;

public record DeleteFolderPathEndpointRequest(int Id);

public class DeleteFolderPathEndpointRequestValidator : Validator<DeleteFolderPathEndpointRequest>
{
    public DeleteFolderPathEndpointRequestValidator()
    {
        RuleFor(x => x.Id).GreaterThan(10).WithMessage("Cannot delete reserved folder paths with an Id of 10 or less");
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
                        db
                            .PlexLibraries.IgnoreIsEnabledAndDeletionStateFilters()
                            .Any(library => library.DefaultDestinationId == x.Id)
                            ? "a Plex library"
                        : db.SonarrIntegrations.Any(integration => integration.DownloadFolderId == x.Id)
                            ? "a Sonarr integration"
                        : db.RadarrIntegrations.Any(integration => integration.DownloadFolderId == x.Id)
                            ? "a Radarr integration"
                        : null
                    )
                    .SingleOrDefaultAsync(token);
                if (owner is null && await HasUnresolvedDestinationAsync(db, req.Id, token))
                    owner = "a pending download";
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

    private static async Task<bool> HasUnresolvedDestinationAsync(IReaparrDbContext db, int id, CancellationToken ct)
    {
        // DownloadJob re-resolves SavedFolder targets on start/resume and pins legacy targets at startup.
        // DirectoryMeta is a JSON-converted value.
        var directories = Candidates(db.DownloadTaskMovieFile)
            .Concat(Candidates(db.DownloadTaskTvShowEpisodeFile))
            .Concat(Candidates(db.DownloadTaskMusicTrackFiles))
            .Concat(Candidates(db.DownloadTaskPhotoImageFiles))
            .Concat(Candidates(db.DownloadTaskOtherVideoFiles));
        await foreach (var directory in directories.AsAsyncEnumerable().WithCancellation(ct))
            if (
                !directory.KeepCompletedInDownloadFolder
                && (
                    directory.DestinationSource == DownloadDestinationSource.SavedFolder
                    || string.IsNullOrEmpty(directory.DestinationRootPath)
                )
            )
                return true;
        return false;

        IQueryable<DownloadTaskDirectory> Candidates<T>(IQueryable<T> files)
            where T : DownloadTaskFileBase =>
            files
                .IgnoreQueryFilters()
                .Where(x => x.DestinationFolderPathId == id && x.DownloadStatus != DownloadStatus.Completed)
                .Select(x => x.DirectoryMeta);
    }
}
