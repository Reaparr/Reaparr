namespace Reaparr.Application;

public record RecoverInterruptedPlexServerDeletionsCommand : ICommand<Result>;

public class RecoverInterruptedPlexServerDeletionsCommandValidator
    : AbstractValidator<RecoverInterruptedPlexServerDeletionsCommand>
{
    public RecoverInterruptedPlexServerDeletionsCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class RecoverInterruptedPlexServerDeletionsCommandHandler
    : ICommandHandler<RecoverInterruptedPlexServerDeletionsCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IScheduler _scheduler;

    public RecoverInterruptedPlexServerDeletionsCommandHandler(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IScheduler scheduler
    )
    {
        _log = log.ForContext<RecoverInterruptedPlexServerDeletionsCommandHandler>();
        _dbContextFactory = dbContextFactory;
        _scheduler = scheduler;
    }

    public async Task<Result> ExecuteAsync(
        RecoverInterruptedPlexServerDeletionsCommand command,
        CancellationToken cancellationToken
    )
    {
        // Recreate one-shot triggers before Quartz starts, including claims interrupted before scheduling.
        using var db = await _dbContextFactory.CreateAsync();
        var claims = await db
            .PlexServers.IgnoreIsEnabledAndDeletionStateFilters()
            .Where(x =>
                x.DeletionState == PlexServerDeletionState.Pending
                || x.DeletionState == PlexServerDeletionState.Deleting
            )
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.DeletionState,
            })
            .ToListAsync(cancellationToken);
        foreach (var claim in claims)
        {
            var key = DeletePlexServerJob.GetJobKey(claim.Id);
            await _scheduler.DeleteJob(key, cancellationToken);
            var scheduled = await _scheduler.ExecuteJob<DeletePlexServerJob, DeletePlexServerJobUpdateDTO>(
                key,
                new DeletePlexServerJobUpdateDTO(claim.Id, ServerName: claim.Name),
                cancellationToken
            );
            if (scheduled.IsCancelledOrFailed)
                return scheduled.ToResult().LogIfFailed();
            if (scheduled.Value == DateTimeOffset.MinValue)
                return Result.Fail($"Could not replace the deletion job for server {claim.Id}.").LogError();

            _log.Here()
                .Information(
                    "Resumed {DeletionState} for Plex server {PlexServerId} after restart",
                    claim.DeletionState,
                    claim.Id
                );
        }

        return Result.Ok();
    }
}
