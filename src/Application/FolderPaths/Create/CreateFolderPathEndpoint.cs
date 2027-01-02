namespace Reaparr.Application;

public record CreateFolderPathEndpointRequest
{
    [FromBody]
    public FolderPathDTO? FolderPathDto { get; init; }
}

public class CreateFolderPathEndpointRequestValidator : Validator<CreateFolderPathEndpointRequest>
{
    public CreateFolderPathEndpointRequestValidator()
    {
        RuleFor(x => x.FolderPathDto)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.FolderPathDto!.Id).Equal(0);
                RuleFor(x => x.FolderPathDto!.DisplayName).NotEmpty();
                RuleFor(x => x.FolderPathDto!.Directory).NotEmpty();
                RuleFor(x => x.FolderPathDto!.FolderType)
                    .IsInEnum()
                    .NotEqual(FolderType.None)
                    .NotEqual(FolderType.Unknown)
                    .DependentRules(() =>
                    {
                        RuleFor(x => x.FolderPathDto!.MediaType)
                            .Cascade(CascadeMode.Stop)
                            .IsInEnum()
                            .NotEqual(PlexMediaType.Unknown)
                            .Must(
                                (request, mediaType) =>
                                    request.FolderPathDto!.FolderType == FolderType.DownloadFolder
                                    || mediaType.IsDestinationFolderType(request.FolderPathDto.FolderType)
                            )
                            .WithMessage("The media type must match the destination folder type.");
                    });
            });
    }
}

public class CreateFolderPathEndpoint : Endpoint<CreateFolderPathEndpointRequest, ResultDTO<FolderPathDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public CreateFolderPathEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<CreateFolderPathEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Post(ApiRoutes.FolderPathController + "/");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<FolderPathDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(CreateFolderPathEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var folderPath = req.FolderPathDto!.ToModel();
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
        await _dbContext.FolderPaths.AddAsync(observation.FolderPath, ct);
        await _dbContext.SaveChangesAsync(ct);

        _telemetry.FolderPathChanged(observation.FolderPath, TelemetryAction.Create);
        await Send.FluentResult(
            Result.Ok(
                observation.FolderPath.ToDTO(observation.DirectoryExists, observation.Health, observation.HealthReason)
            ),
            ct
        );
    }
}
