namespace Reaparr.Application;

public record CreateDownloadTasksEndpointRequest
{
    [FromBody]
    public required CreateDownloadTasksRequest Request { get; init; }
}

public class CreateDownloadTasksEndpointRequestValidator : Validator<CreateDownloadTasksEndpointRequest>
{
    public CreateDownloadTasksEndpointRequestValidator()
    {
        RuleFor(x => x.Request)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.Request.DownloadMedias).NotEmpty();
                RuleForEach(x => x.Request.DownloadMedias).NotNull().SetValidator(new DownloadMediaDTOValidator());
            });
    }
}

public class CreateDownloadTasksEndpoint : Endpoint<CreateDownloadTasksEndpointRequest>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public CreateDownloadTasksEndpoint(ILogger log, ICommandExecutor commandExecutor, ITelemetry telemetry)
    {
        _log = log.ForContext<CreateDownloadTasksEndpoint>();
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Post(ApiRoutes.DownloadController + "/create");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<DownloadTaskCreationReportDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(CreateDownloadTasksEndpointRequest req, CancellationToken ct)
    {
        _log.Here().Debug("Attempting to add download task orders: ");
        foreach (var downloadMediaDto in req.Request.DownloadMedias)
            _log.Here().Debug("DownloadMediaDTO: {@DownloadMediaDto} ", downloadMediaDto);

        var result = await _commandExecutor.Send(new CreateDownloadTasksCommand(req.Request), ct);

        _telemetry.DownloadCreationProcessed(
            req.Request,
            result,
            HttpContext.Request.Headers["X-Reaparr-Download-Origin"].ToString()
        );

        await Send.FluentResult(
            result,
            report => new DownloadTaskCreationReportDTO
            {
                Movies = report.Movies,
                TvShows = report.TvShows,
                Seasons = report.Seasons,
                Episodes = report.Episodes,
                PhotoFolders = report.PhotoFolders,
                PhotoImages = report.PhotoImages,
                MusicArtists = report.MusicArtists,
                MusicAlbums = report.MusicAlbums,
                MusicTracks = report.MusicTracks,
                OtherVideos = report.OtherVideos,
            },
            ct
        );
    }
}
