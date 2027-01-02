namespace Reaparr.Application;

public record GetDownloadTaskByGuidRequest
{
    /// <summary>
    /// NOTE: This constructor is needed to make the query param optional in the front-end typescript-api generation.
    /// </summary>
    public GetDownloadTaskByGuidRequest(DownloadTaskType type = DownloadTaskType.None)
    {
        Type = type;
    }

    public required Guid DownloadTaskGuid { get; init; }

    [QueryParam, BindFrom("type")]
    public DownloadTaskType Type { get; init; }
}

public class GetDownloadTaskByGuidRequestValidator : Validator<GetDownloadTaskByGuidRequest>
{
    public GetDownloadTaskByGuidRequestValidator()
    {
        RuleFor(x => x.DownloadTaskGuid).NotEmpty();
    }
}

public class GetDownloadTaskByGuidEndpoint : Endpoint<GetDownloadTaskByGuidRequest, DownloadTaskDTO>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    public GetDownloadTaskByGuidEndpoint(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<GetDownloadTaskByGuidEndpoint>();
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Get(ApiRoutes.DownloadController + "/detail/{DownloadTaskGuid}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<DownloadTaskDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetDownloadTaskByGuidRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var downloadTask = await _dbContext.GetDownloadTaskAsync(req.DownloadTaskGuid, req.Type, ct);

        if (downloadTask is null)
        {
            await Send.FluentResult(
                ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), req.DownloadTaskGuid).LogError(),
                ct
            );
            return;
        }

        var integration = (downloadTask.SonarrIntegrationId, downloadTask.RadarrIntegrationId).ToIntegrationIdentity();
        var displayName = integration?.Type switch
        {
            null => null,
            IntegrationType.Radarr => await _dbContext
                .RadarrIntegrations.Where(x => x.Id == integration.Id)
                .Select(x => x.DisplayName)
                .SingleOrDefaultAsync(CancellationToken.None),
            IntegrationType.Sonarr => await _dbContext
                .SonarrIntegrations.Where(x => x.Id == integration.Id)
                .Select(x => x.DisplayName)
                .SingleOrDefaultAsync(CancellationToken.None),
            _ => throw new InvalidOperationException($"Unsupported download integration: {integration.Type}"),
        };
        var origin = new DownloadTaskOriginDTO(integration?.Type, displayName);

        // Add DownloadUrl to DownloadTaskDTO
        if (downloadTask.IsDownloadable)
        {
            var downloadUrl = await _dbContext.GetDownloadUrl(
                downloadTask.PlexServerId,
                downloadTask.PlexLibraryId,
                downloadTask.FileLocationUrl,
                ct
            );
            if (downloadUrl.IsFailed)
                downloadUrl.LogError();

            await Send.FluentResult(
                Result.Ok(downloadTask),
                x => x.ToDTO(origin, downloadUrl.ValueOrDefault.DownloadUrl ?? string.Empty),
                ct
            );
            return;
        }

        await Send.FluentResult(Result.Ok(downloadTask), x => x.ToDTO(origin), ct);
    }
}
