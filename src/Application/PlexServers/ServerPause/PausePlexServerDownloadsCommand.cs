namespace Reaparr.Application;

public record PausePlexServerDownloadsCommand(int PlexServerId) : ICommand<Result>;

public class PausePlexServerDownloadsCommandValidator : AbstractValidator<PausePlexServerDownloadsCommand>
{
    public PausePlexServerDownloadsCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

public class PausePlexServerDownloadsCommandHandler : ICommandHandler<PausePlexServerDownloadsCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IDownloadTaskScheduler _downloadTaskScheduler;
    private readonly ITelemetry _telemetry;

    public PausePlexServerDownloadsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IDownloadTaskScheduler downloadTaskScheduler,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<PausePlexServerDownloadsCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _downloadTaskScheduler = downloadTaskScheduler;
        _telemetry = telemetry;
    }

    public async Task<Result> ExecuteAsync(PausePlexServerDownloadsCommand command, CancellationToken cancellationToken)
    {
        var plexServer = await _dbContext.PlexServers.GetAsync(command.PlexServerId, cancellationToken);
        if (plexServer is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), command.PlexServerId).LogError();

        _log.Here()
            .Information(
                "Pausing PlexServer {PlexServerName} with id: {PlexServerId}",
                plexServer.Name,
                command.PlexServerId
            );

        var updated = await _dbContext
            .PlexServers.Where(x => x.Id == command.PlexServerId)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsDownloadsPausedByUser, true), cancellationToken);
        if (updated == 0)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), command.PlexServerId).LogError();

        var result = Result.Ok();
        var downloadingKeys = await _downloadTaskScheduler.GetCurrentlyDownloadingKeysByServer(command.PlexServerId);
        foreach (var downloadKey in downloadingKeys)
        {
            var pauseResult = await _commandExecutor.Send(
                new PauseDownloadTaskCommand(downloadKey.Id),
                cancellationToken
            );
            if (pauseResult.IsCancelledOrFailed)
            {
                result.WithErrors(pauseResult.Errors);
                if (pauseResult.IsCancelled)
                    break;
            }
        }

        // Keep the server paused so a failed stop cannot admit more downloads.
        if (result.IsCancelledOrFailed)
            return result.LogIfFailed();

        _telemetry.ServerDownloadControlProcessed(command.PlexServerId, TelemetryAction.Pause, true);
        _log.Here()
            .Information(
                "PlexServer {PlexServerName} with id: {PlexServerId} has been paused",
                plexServer.Name,
                command.PlexServerId
            );

        return result;
    }
}
