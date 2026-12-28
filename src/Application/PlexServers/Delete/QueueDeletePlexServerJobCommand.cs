namespace Reaparr.Application;

public record QueueDeletePlexServerJobCommand(int PlexServerId) : ICommand<Result>;

public class QueueDeletePlexServerJobCommandValidator : AbstractValidator<QueueDeletePlexServerJobCommand>
{
    public QueueDeletePlexServerJobCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

public class QueueDeletePlexServerJobCommandHandler : ICommandHandler<QueueDeletePlexServerJobCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IScheduler _scheduler;

    public QueueDeletePlexServerJobCommandHandler(ILogger log, IReaparrDbContext dbContext, IScheduler scheduler)
    {
        _log = log.ForContext<QueueDeletePlexServerJobCommandHandler>();
        _dbContext = dbContext;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(QueueDeletePlexServerJobCommand command, CancellationToken cancellationToken)
    {
        var serverId = command.PlexServerId;
        var target = _dbContext.PlexServers.IgnoreIsEnabledAndDeletionStateFilters().Where(x => x.Id == serverId);
        var server = await target.Select(x => new { x.Name, x.DeletionState }).SingleOrDefaultAsync(cancellationToken);
        if (server is null)
            return Result.Ok();
        if (server.DeletionState == PlexServerDeletionState.Deleting)
            return await CheckDeletingAsync();
        if (server.DeletionState == PlexServerDeletionState.Pending)
            return await CheckPendingAsync();

        var previous = server.DeletionState;
        if (previous is not (PlexServerDeletionState.Active or PlexServerDeletionState.Failed))
            return Conflict();

        // Once claimed, finish scheduling or release the claim even if the client disconnects.
        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(QueueDeletePlexServerJobCommandHandler)).LogIfFailed();
        var claimed = await target
            .Where(x => x.DeletionState == previous)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.DeletionState, PlexServerDeletionState.Pending),
                CancellationToken.None
            );
        if (claimed == 0)
        {
            var current = await target
                .Select(x => (PlexServerDeletionState?)x.DeletionState)
                .SingleOrDefaultAsync(cancellationToken);
            return current switch
            {
                null => Result.Ok(),
                PlexServerDeletionState.Deleting => await CheckDeletingAsync(),
                PlexServerDeletionState.Pending => await CheckPendingAsync(),
                _ => Conflict(),
            };
        }

        var scheduled = await ScheduleAsync();
        // A retry can arrive while the previous failed firing is still returning to Quartz.
        if (scheduled.IsCancelledOrFailed || scheduled.Value == DateTimeOffset.MinValue)
        {
            await target
                .Where(x => x.DeletionState == PlexServerDeletionState.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletionState, previous), CancellationToken.None);
            return scheduled.IsCancelledOrFailed
                ? scheduled.ToResult().LogIfFailed()
                : Result.Fail("The previous server deletion is still finishing. Try again shortly.").LogError();
        }

        _log.Here()
            .Information("Accepted deletion for Plex server {PlexServerId} from {PreviousState}", serverId, previous);
        return Result.Ok();

        // A previous failed firing can still own the key while a retry holds a tentative claim.
        async Task<Result> CheckPendingAsync() =>
            await _scheduler.IsQueued(DeletePlexServerJob.GetJobKey(serverId), cancellationToken)
                ? Result.Ok()
                : Conflict();

        // ExecuteJob leaves a live job alone and recreates an interrupted one-shot deletion.
        async Task<Result> CheckDeletingAsync()
        {
            var resumed = await ScheduleAsync();
            return resumed.IsCancelledOrFailed ? resumed.ToResult().LogIfFailed() : Result.Ok();
        }

        Task<Result<DateTimeOffset>> ScheduleAsync() =>
            Result.Try(() =>
                _scheduler.ExecuteJob<DeletePlexServerJob, DeletePlexServerJobUpdateDTO>(
                    DeletePlexServerJob.GetJobKey(serverId),
                    new DeletePlexServerJobUpdateDTO(serverId, ServerName: server.Name),
                    CancellationToken.None
                )
            );

        static Result Conflict() =>
            Result
                .Fail(
                    new Error("Server state changed. Refresh background activity and try again.").WithMetadata(
                        ResultExtensions.StatusCodeName,
                        StatusCodes.Status409Conflict
                    )
                )
                .LogIfFailed();
    }
}
