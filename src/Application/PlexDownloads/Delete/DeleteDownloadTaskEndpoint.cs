namespace Reaparr.Application;

public record DeleteDownloadTaskEndpointRequest
{
    [FromBody]
    public required List<Guid> DownloadTaskIds { get; init; }
}

public class DeleteDownloadTaskEndpointRequestValidator : Validator<DeleteDownloadTaskEndpointRequest>
{
    public DeleteDownloadTaskEndpointRequestValidator()
    {
        RuleFor(x => x.DownloadTaskIds).NotEmpty();
    }
}

public class DeleteDownloadTaskEndpoint : Endpoint<DeleteDownloadTaskEndpointRequest, BaseResultDTO>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public DeleteDownloadTaskEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<DeleteDownloadTaskEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Delete(ApiRoutes.DownloadController + "/delete");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(DeleteDownloadTaskEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);

        // Resolve keys upfront for stop handling and to avoid sending an empty delete command.
        var keys = await _dbContext.GetDownloadTaskKeysAsync(req.DownloadTaskIds, ct);
        if (keys.Count == 0)
        {
            var noOpResult = Result.Ok();
            _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, noOpResult);
            await Send.FluentResult(noOpResult, ct);
            return;
        }

        HashSet<Guid>? photoIds = null;
        foreach (var key in keys)
        {
            var photo = key.Type is DownloadTaskType.PhotoFolder or DownloadTaskType.PhotoAsset;
            if (photo)
            {
                photoIds ??= [];
                if (key.Type == DownloadTaskType.PhotoAsset)
                    photoIds.Add(key.Id);
                else
                    photoIds.UnionWith((await _dbContext.GetDownloadableChildTaskKeys(key, ct)).Select(x => x.Id));
            }

            // Pause also settles waiting folder children and keeps their resume data if file cleanup fails.
            var stopResult = photo
                ? await _commandExecutor.Send(new PauseDownloadTaskCommand(key.Id), ct)
                : await _commandExecutor.Send(new StopDownloadTaskCommand(key), ct);
            if (stopResult.IsCancelledOrFailed)
            {
                _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, stopResult);
                await Send.FluentResult(stopResult, ct);
                return;
            }
        }

        // Different destinations can share a staging path. Clean them together after all stops have settled.
        if (photoIds is { Count: > 0 })
        {
            var photos = await _dbContext
                .DownloadTaskPhotoImageFiles.IgnoreQueryFilters(["IsEnabled"])
                .Where(x => photoIds.Contains(x.Id))
                .Select(x => new
                {
                    x.DownloadStatus,
                    Key = new DownloadTaskKey
                    {
                        Id = x.Id,
                        Type = DownloadTaskType.PhotoAsset,
                        PlexServerId = x.PlexServerId,
                        PlexLibraryId = x.PlexLibraryId,
                    },
                })
                .ToListAsync(ct);
            if (
                photos.Count != photoIds.Count
                || photos.Exists(x =>
                    x.DownloadStatus
                        is not (
                            DownloadStatus.Completed
                            or DownloadStatus.MoveFinished
                            or DownloadStatus.Paused
                            or DownloadStatus.MovePaused
                        )
                )
            )
            {
                var failure = Result.Fail("Not all selected photos could be paused for deletion.").LogError();
                _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, failure);
                await Send.FluentResult(failure, ct);
                return;
            }
            var cleanup = photos
                .Where(x => x.DownloadStatus is DownloadStatus.Paused or DownloadStatus.MovePaused)
                .Select(x => x.Key)
                .ToList();
            if (cleanup.Count > 0)
            {
                var cleanupResult = await _commandExecutor.Send(new DeleteDownloadTaskFilesCommand(cleanup), ct);
                if (cleanupResult.IsCancelledOrFailed)
                {
                    _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, cleanupResult);
                    await Send.FluentResult(cleanupResult, ct);
                    return;
                }
            }
        }

        var deleteResult = await _commandExecutor.Send(new DeleteDownloadTasksByKeyCommand(keys), ct);

        _telemetry.DownloadDeletionProcessed(req.DownloadTaskIds, keys, deleteResult);
        await Send.FluentResult(deleteResult, ct);
    }
}
