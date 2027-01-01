namespace Reaparr.Application;

public record PausePlexServerDownloadsCommand(int PlexServerId) : ICommand<Result>
{
    internal bool? IsCustomSchedule { get; init; }
}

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
    private readonly DownloadAdmission _admission;
    private readonly ITelemetry _telemetry;

    public PausePlexServerDownloadsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        IDownloadTaskScheduler downloadTaskScheduler,
        DownloadAdmission admission,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<PausePlexServerDownloadsCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _downloadTaskScheduler = downloadTaskScheduler;
        _admission = admission;
        _telemetry = telemetry;
    }

    public async Task<Result> ExecuteAsync(PausePlexServerDownloadsCommand command, CancellationToken cancellationToken)
    {
        // The schedule already blocks admission. Only a manual pause sets a persistent user hold.
        if (command.IsCustomSchedule is not null)
            return (await PauseActiveDownloadsAsync(command, cancellationToken)).LogIfFailed();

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

        // Wait for any in-flight automatic queue check to finish scheduling before snapshotting Quartz.
        var drained = await _admission.DrainQueueAdmissionAsync(command.PlexServerId, CancellationToken.None);
        drained.LogIfFailed();

        // The hold is committed. A disconnected browser must not leave the active transfer running.
        var result = await PauseActiveDownloadsAsync(command, CancellationToken.None);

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

    private async Task<Result> PauseActiveDownloadsAsync(
        PausePlexServerDownloadsCommand command,
        CancellationToken cancellationToken
    )
    {
        var result = Result.Ok();
        foreach (var key in await _downloadTaskScheduler.GetCurrentlyDownloadingKeysByServer(command.PlexServerId))
        {
            var pause = await _commandExecutor.Send(
                new PauseDownloadTaskCommand(key.Id, AutoPause: true)
                {
                    DownloadOnly = true,
                    IsCustomSchedule = command.IsCustomSchedule,
                },
                cancellationToken
            );
            if (!pause.IsCancelledOrFailed)
                continue;

            result.WithErrors(pause.Errors);
            if (pause.IsCancelled)
                break;
        }

        return result;
    }
}
