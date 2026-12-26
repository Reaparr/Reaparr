namespace Reaparr.Application;

/// <summary>
/// Reset download tasks left in active download, move, or restart states from a previous run before the scheduler starts.
/// </summary>
public record RecoverInterruptedDownloadsCommand : ICommand<Result>;

public class RecoverInterruptedDownloadsCommandValidator : AbstractValidator<RecoverInterruptedDownloadsCommand>
{
    public RecoverInterruptedDownloadsCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class RecoverInterruptedDownloadsCommandHandler : ICommandHandler<RecoverInterruptedDownloadsCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IDownloadTaskUpdateDispatcher _downloadTaskUpdateDispatcher;

    public RecoverInterruptedDownloadsCommandHandler(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IDownloadTaskUpdateDispatcher downloadTaskUpdateDispatcher
    )
    {
        _log = log.ForContext<RecoverInterruptedDownloadsCommandHandler>();
        _dbContextFactory = dbContextFactory;
        _downloadTaskUpdateDispatcher = downloadTaskUpdateDispatcher;
    }

    public async Task<Result> ExecuteAsync(
        RecoverInterruptedDownloadsCommand command,
        CancellationToken cancellationToken
    )
    {
        using var dbContext = await _dbContextFactory.CreateAsync();

        DownloadStatus[] interrupted =
        [
            DownloadStatus.Downloading,
            DownloadStatus.Moving,
            DownloadStatus.MoveFinished,
            DownloadStatus.Restarting,
        ];
        var fileTasks = await dbContext.GetDownloadTaskFilesByStatusAsync(interrupted, cancellationToken);
        if (fileTasks.Count == 0)
            return Result.Ok();

        var attempted = new List<DownloadTaskKey>(fileTasks.Count);
        foreach (var zombie in fileTasks)
        {
            var resetStatus = zombie.DownloadStatus switch
            {
                DownloadStatus.Moving => DownloadStatus.AutoMovePaused,
                DownloadStatus.MoveFinished => DownloadStatus.Completed,
                // An interrupted restart may not have finished refreshing source metadata; require an explicit restart.
                DownloadStatus.Restarting => DownloadStatus.Stopped,
                _ => DownloadStatus.AutoPaused,
            };
            _log.Here()
                .Warning(
                    "Recovering interrupted download task {DownloadTaskId} ({FullTitle}) on PlexServer {PlexServerId} — was left in {DownloadStatus} across a restart, resetting to {ResetStatus}",
                    zombie.Id,
                    zombie.FullTitle,
                    zombie.PlexServerId,
                    zombie.DownloadStatus,
                    resetStatus
                );
            var key = zombie.ToKey();
            // Only non-pause transitions need explicit rate cleanup.
            if (
                resetStatus is DownloadStatus.Completed or DownloadStatus.Stopped
                && (zombie.DownloadSpeed != 0 || zombie.FileTransferSpeed != 0 || zombie.TimeRemaining != 0)
            )
                await dbContext.ClearDownloadSpeed(key, cancellationToken);

            await _downloadTaskUpdateDispatcher.OnStatusChangedAsync(key, resetStatus, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(RecoverInterruptedDownloadsCommand));

            attempted.Add(key);
        }

        // Status dispatch logs failures internally. Only count resets that actually left the interrupted state.
        var stillInterrupted = await dbContext.GetDownloadTaskKeysByStatusAsync(
            attempted,
            interrupted,
            cancellationToken
        );
        if (stillInterrupted.Count > 0)
            return Result.Fail($"Failed to recover {stillInterrupted.Count} interrupted download task(s)").LogError();

        _log.Here()
            .Information(
                "Recovered {Count} interrupted active download or move task(s) from a previous run",
                attempted.Count
            );

        return Result.Ok();
    }
}
