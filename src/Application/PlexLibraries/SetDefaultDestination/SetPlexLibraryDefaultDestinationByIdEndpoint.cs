namespace Reaparr.Application;

/// <summary>
/// Set the default media destination where the media will be stored after the download process is finished.
/// </summary>
/// <param name="PlexLibraryId">The id of the <see cref="PlexLibrary"/> to update.</param>
/// <param name="FolderPathId">The id of the <see cref="FolderPath"/> to set as the default destination.</param>
public record SetPlexLibraryDefaultDestinationByIdEndpointRequest(int PlexLibraryId, int FolderPathId);

public class SetPlexLibraryDefaultDestinationByIdEndpointRequestValidator
    : Validator<SetPlexLibraryDefaultDestinationByIdEndpointRequest>
{
    public SetPlexLibraryDefaultDestinationByIdEndpointRequestValidator()
    {
        RuleFor(x => x.PlexLibraryId).GreaterThan(0);
        RuleFor(x => x.FolderPathId).GreaterThan(0);
    }
}

public class SetPlexLibraryDefaultDestinationByIdEndpoint
    : Endpoint<SetPlexLibraryDefaultDestinationByIdEndpointRequest, BaseResultDTO>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ITelemetry _telemetry;

    public SetPlexLibraryDefaultDestinationByIdEndpoint(IReaparrDbContext dbContext, ITelemetry telemetry)
    {
        _dbContext = dbContext;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexLibraryController + "/{PlexLibraryId}/default/destination/{FolderPathId}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(
        SetPlexLibraryDefaultDestinationByIdEndpointRequest req,
        CancellationToken ct
    )
    {
        var library = await _dbContext
            .PlexLibraries.Where(x => x.Id == req.PlexLibraryId)
            .Select(x => new
            {
                x.Type,
                x.PlexServerId,
                x.DefaultDestinationId,
            })
            .SingleOrDefaultAsync(ct);
        if (library is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexLibrary), req.PlexLibraryId), ct);
            return;
        }

        var folder = await _dbContext.FolderPaths.Where(x => x.Id == req.FolderPathId).SingleOrDefaultAsync(ct);
        if (folder is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(FolderPath), req.FolderPathId), ct);
            return;
        }

        const string incompatible = "The selected folder is not a compatible media destination.";
        if (folder.MediaType != library.Type || !library.Type.IsDestinationFolderType(folder.FolderType))
        {
            await Send.FluentResult(ResultExtensions.Create400BadRequestResult(incompatible), ct);
            return;
        }

        var defaultId = library.Type.ToDefaultDestinationFolderId();
        if ((library.DefaultDestinationId ?? defaultId) == req.FolderPathId)
        {
            await Send.FluentResult(Result.Ok(), ct);
            return;
        }

        // A concurrent edit can repurpose or delete the selected folder after the compatibility check.
        int? overrideId = req.FolderPathId == defaultId ? null : req.FolderPathId;
        var assigned = await _dbContext
            .PlexLibraries.Where(x => x.Id == req.PlexLibraryId && x.Type == library.Type)
            .Where(x =>
                _dbContext.FolderPaths.Any(f =>
                    f.Id == req.FolderPathId && f.MediaType == x.Type && f.FolderType == folder.FolderType
                )
            )
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.DefaultDestinationId, overrideId), ct);

        if (assigned == 0)
        {
            await Send.FluentResult(ResultExtensions.Create400BadRequestResult(incompatible), ct);
            return;
        }

        _telemetry.PlexLibraryChanged(library.PlexServerId, req.PlexLibraryId, library.Type, folder);
        await Send.FluentResult(Result.Ok(), ct);
    }
}
