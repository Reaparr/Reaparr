namespace Reaparr.Application;

/// <summary>
/// Retrieves all <see cref="PlexAccount"/>s with the included <see cref="PlexServer"/>s and <see cref="PlexLibrary"/>s.
/// </summary>
/// <returns>A list of all <see cref="PlexAccount"/>s.</returns>
public record GetAllPlexAccountsEndpointRequest
{
    /// <summary>
    /// NOTE: This constructor is needed to make the query param optional in the front-end typescript-api generation.
    /// </summary>
    public GetAllPlexAccountsEndpointRequest(bool enabledOnly = false)
    {
        EnabledOnly = enabledOnly;
    }

    /// <summary>
    /// Should only return enabled <see cref="PlexAccount">PlexAccounts</see>.
    /// </summary>
    [QueryParam, BindFrom("enabledOnly")]
    public bool EnabledOnly { get; init; }
}

public class GetAllPlexAccountsEndpoint : Endpoint<GetAllPlexAccountsEndpointRequest, ResultDTO<List<PlexAccountDTO>>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetAllPlexAccountsEndpoint(ILogger log, IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _log = log.ForContext<GetAllPlexAccountsEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexAccountController);

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<List<PlexAccountDTO>>))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetAllPlexAccountsEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var query = _dbContext
            .PlexAccounts.Include(x => x.PlexAccountServers)
            .Include(x => x.PlexAccountLibraries)
            .AsQueryable();
        if (req.EnabledOnly)
            query = query.Where(x => x.IsEnabled);

        var plexAccounts = await query.ToListAsync(ct);

        var accounts = await Task.WhenAll(
            plexAccounts.Select(async account =>
            {
                var dto = account.ToDTO();
                if (string.IsNullOrWhiteSpace(account.GetAuthToken))
                    return dto;

                var result = await _commandExecutor.Send(new ValidatePlexTokenCommand(account.GetAuthToken), ct);
                if (result.IsCancelled)
                    return null;

                if (result.IsSuccess)
                {
                    dto.SubscriptionStatus = result.Value.SubscriptionStatus;
                    dto.HasPlexPass = result.Value.HasPlexPass;
                    dto.HasRemoteWatchPass = result.Value.HasRemoteWatchPass;
                    dto.SubscriptionDescription = result.Value.SubscriptionDescription;
                    dto.SubscriptionPlan = result.Value.SubscriptionPlan;
                    dto.SubscribedAt = result.Value.SubscribedAt;
                }
                else if (result.HasPlex401UnauthorizedError())
                {
                    dto.IsValidated = false;
                    dto.ValidatedAt = null;
                }

                return dto;
            })
        );

        if (accounts.Any(x => x is null))
        {
            await Send.FluentResult(ResultExtensions.TaskIsCancelled(nameof(ValidatePlexTokenCommand)), ct);
            return;
        }

        await Send.FluentResult(Result.Ok(accounts.ToList()), ct);
    }
}
