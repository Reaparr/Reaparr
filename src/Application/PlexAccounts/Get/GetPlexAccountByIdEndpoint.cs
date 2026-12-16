namespace Reaparr.Application;

public record GetPlexAccountByIdEndpointRequest(int PlexAccountId);

public class GetPlexAccountByIdEndpointRequestValidator : Validator<GetPlexAccountByIdEndpointRequest>
{
    public GetPlexAccountByIdEndpointRequestValidator()
    {
        RuleFor(x => x.PlexAccountId).GreaterThan(0);
    }
}

public class GetPlexAccountByIdEndpoint : Endpoint<GetPlexAccountByIdEndpointRequest, ResultDTO<PlexAccountDTO>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GetPlexAccountByIdEndpoint(ILogger log, IReaparrDbContext dbContext, ICommandExecutor commandExecutor)
    {
        _log = log.ForContext<GetPlexAccountByIdEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public override void Configure()
    {
        Get(ApiRoutes.PlexAccountController + "/{PlexAccountId}");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexAccountDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(GetPlexAccountByIdEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);
        var plexAccount = await _dbContext
            .PlexAccounts.Include(x => x.PlexAccountServers)
            .Include(x => x.PlexAccountLibraries)
            .GetAsync(req.PlexAccountId, ct);
        if (plexAccount is null)
        {
            await Send.FluentResult(
                ResultExtensions.EntityNotFound(nameof(PlexAccount), req.PlexAccountId).LogWarning(),
                ct
            );
            return;
        }

        _log.Here()
            .Debug("Found an {NameOfPlexAccount} with the id: {AccountId}", nameof(PlexAccount), req.PlexAccountId);

        var dto = plexAccount.ToDTO();
        if (!string.IsNullOrWhiteSpace(plexAccount.GetAuthToken))
        {
            var result = await _commandExecutor.Send(new ValidatePlexTokenCommand(plexAccount.GetAuthToken), ct);
            if (result.IsCancelled)
            {
                await Send.FluentResult(result.ToResult(), ct);
                return;
            }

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
        }

        await Send.FluentResult(Result.Ok(dto), ct);
    }
}
