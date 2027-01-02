namespace Reaparr.Application;

public class UpdateFolderPathEndpointRequest
{
    [FromBody]
    public required FolderPathDTO FolderPathDTO { get; init; }
}

public class UpdateFolderPathEndpointRequestValidator : Validator<UpdateFolderPathEndpointRequest>
{
    public UpdateFolderPathEndpointRequestValidator()
    {
        RuleFor(x => x.FolderPathDTO)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.FolderPathDTO.DisplayName).NotEmpty();
                RuleFor(x => x.FolderPathDTO.Directory).NotEmpty();
                RuleFor(x => x.FolderPathDTO.FolderType)
                    .IsInEnum()
                    .NotEqual(FolderType.None)
                    .NotEqual(FolderType.Unknown)
                    .DependentRules(() =>
                    {
                        RuleFor(x => x.FolderPathDTO.MediaType)
                            .Cascade(CascadeMode.Stop)
                            .IsInEnum()
                            .NotEqual(PlexMediaType.Unknown)
                            .Must(
                                (request, mediaType) =>
                                    request.FolderPathDTO.FolderType == FolderType.DownloadFolder
                                    || mediaType.IsDestinationFolderType(request.FolderPathDTO.FolderType)
                            )
                            .WithMessage("The media type must match the destination folder type.");
                    });
            });
    }
}

public class UpdateFolderPathEndpoint : Endpoint<UpdateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public UpdateFolderPathEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<UpdateFolderPathEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Put(ApiRoutes.FolderPathController + "/");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<FolderPathDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(UpdateFolderPathEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var folderPath = req.FolderPathDTO.ToModel();
        var target = _dbContext.FolderPaths.Where(x => x.Id == folderPath.Id);
        var folderPathDb = await target.SingleOrDefaultAsync(ct);

        if (folderPathDb is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(FolderPath), folderPath.Id), ct);
            return;
        }

        const string roleError = "The folder role is required by a default or assigned owner.";
        var editable = target.Where(x =>
            x.FolderType == folderPathDb.FolderType && x.MediaType == folderPathDb.MediaType
        );
        if (!folderPathDb.HasSameRole(folderPath))
        {
            // Owners may be hidden during a server deletion that can still be rolled back.
            var libraries = _dbContext.PlexLibraries.IgnoreIsEnabledAndDeletionStateFilters();
            editable = editable.Where(x => !libraries.Any(library => library.DefaultDestinationId == x.Id));
            if (folderPath.FolderType != FolderType.DownloadFolder)
                editable = editable.Where(x =>
                    !_dbContext.SonarrIntegrations.Any(owner => owner.DownloadFolderId == x.Id)
                    && !_dbContext.RadarrIntegrations.Any(owner => owner.DownloadFolderId == x.Id)
                );

            // Default resolvers use IDs 1–7 regardless of the stored role; reserved IDs 8–10 remain editable.
            if (folderPath.Id <= PlexMediaType.Games.ToDefaultDestinationFolderId() || !await editable.AnyAsync(ct))
            {
                await Send.FluentResult(ResultExtensions.Create400BadRequestResult(roleError), ct);
                return;
            }
        }

        var folderPathResults = await _commandExecutor.Send(
            new EnrichFolderPathDirectoryStatsCommand { FolderPaths = [folderPath] },
            ct
        );

        if (folderPathResults.IsCancelledOrFailed)
        {
            await Send.FluentResult(folderPathResults.LogIfFailed(), ct);
            return;
        }

        var observation = folderPathResults.Value.Single();
        if (!folderPathDb.Equals(folderPath))
        {
            // Recheck the role and ownership in the write itself, without locking SQLite during filesystem I/O.
            var updated = await editable.ExecuteUpdateAsync(
                setters =>
                {
                    if (folderPath.DisplayName != folderPathDb.DisplayName)
                        setters.SetProperty(x => x.DisplayName, folderPath.DisplayName);
                    if (folderPath.DirectoryPath != folderPathDb.DirectoryPath)
                        setters.SetProperty(x => x.DirectoryPath, folderPath.DirectoryPath);
                    if (folderPath.FolderType != folderPathDb.FolderType)
                        setters.SetProperty(x => x.FolderType, folderPath.FolderType);
                    if (folderPath.MediaType != folderPathDb.MediaType)
                        setters.SetProperty(x => x.MediaType, folderPath.MediaType);
                },
                ct
            );
            if (updated == 0)
            {
                var error = await target.AnyAsync(ct)
                    ? ResultExtensions.Create400BadRequestResult(roleError)
                    : ResultExtensions.EntityNotFound(nameof(FolderPath), folderPath.Id);
                await Send.FluentResult(error, ct);
                return;
            }
            _telemetry.FolderPathChanged(folderPath, TelemetryAction.Update);
        }

        await Send.FluentResult(
            Result.Ok(
                observation.FolderPath.ToDTO(observation.DirectoryExists, observation.Health, observation.HealthReason)
            ),
            ct
        );
    }
}
