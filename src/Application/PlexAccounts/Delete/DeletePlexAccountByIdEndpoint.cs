namespace Reaparr.Application;

public record DeletePlexAccountByIdRequest(int PlexAccountId);

public class DeletePlexAccountByIdRequestValidator : Validator<DeletePlexAccountByIdRequest>
{
    public DeletePlexAccountByIdRequestValidator()
    {
        RuleFor(x => x.PlexAccountId).GreaterThan(0);
    }
}

public class DeletePlexAccountByIdEndpoint : Endpoint<DeletePlexAccountByIdRequest, BaseResultDTO>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly INotificationHubService _notificationHubService;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public DeletePlexAccountByIdEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        INotificationHubService notificationHubService,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<DeletePlexAccountByIdEndpoint>();
        _dbContext = dbContext;
        _notificationHubService = notificationHubService;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Delete(ApiRoutes.PlexAccountController + "/{PlexAccountId}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(DeletePlexAccountByIdRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var deletion = await _dbContext.ExecuteTransactionAsync(
            async (db, token) =>
            {
                var accounts = db.PlexAccounts.Where(x => x.Id == req.PlexAccountId);
                var account = await accounts.SingleOrDefaultAsync(token);
                if (account is null)
                    return (Account: account, Servers: 0, Libraries: 0);

                // The account delete cascades its grants. Use them to scope cleanup before they disappear.
                var servers = await db
                    .PlexServers.IgnoreIsEnabledFilter()
                    .Where(x =>
                        x.PlexAccountServers.Any(a => a.PlexAccountId == req.PlexAccountId)
                        && !x.PlexAccountServers.Any(a => a.PlexAccountId != req.PlexAccountId)
                        && !db.PlexAccountLibraries.Any(a =>
                            a.PlexServerId == x.Id && a.PlexAccountId != req.PlexAccountId
                        )
                    )
                    .ExecuteDeleteAsync(token);
                var libraries = await db
                    .PlexLibraries.IgnoreIsEnabledFilter()
                    .Where(x =>
                        x.PlexAccountLibraries.Any(a => a.PlexAccountId == req.PlexAccountId)
                        && !x.PlexAccountLibraries.Any(a => a.PlexAccountId != req.PlexAccountId)
                    )
                    .ExecuteDeleteAsync(token);
                await accounts.ExecuteDeleteAsync(token);
                return (Account: account, Servers: servers, Libraries: libraries);
            },
            ct
        );
        if (deletion.IsCancelledOrFailed)
        {
            await Send.FluentResult(deletion.LogIfFailed().ToResult(), ct);
            return;
        }

        var (accountBefore, deletedServersCount, deletedLibrariesCount) = deletion.Value;
        if (accountBefore is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexAccount), req.PlexAccountId), ct);
            return;
        }

        _log.Here()
            .Debug(
                "Deleted {PlexAccount} with Id: {CommandId} from the database, and cleaned up {DeletedServersCount} PlexServers and {DeletedLibrariesCount} PlexLibraries",
                nameof(PlexAccount),
                req.PlexAccountId,
                deletedServersCount,
                deletedLibrariesCount
            );

        _telemetry.PlexAccountChanged(TelemetryAction.Delete, req.PlexAccountId, accountBefore);
        await _notificationHubService.SendRefreshNotificationAsync([
            RefreshDataType.PlexAccount,
            RefreshDataType.PlexServer,
            RefreshDataType.PlexServerConnection,
            RefreshDataType.PlexLibrary,
        ]);

        var rebuildResult = await _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(), ct);
        rebuildResult.LogIfFailed();

        await Send.FluentResult(Result.Ok(), ct);
    }
}
