namespace Reaparr.Application;

public record ValidatePlexTokenEndpointRequest
{
    /// <summary>
    /// The database account to update after validation. A value of 0 indicates an account that has not been created yet.
    /// </summary>
    public int PlexAccountId { get; init; }

    public required string DisplayName { get; init; } = "UnknownDisplayName";
    public required string ManualAuthenticationToken { get; init; }
}

public class ValidatePlexTokenEndpointResponse
{
    public required bool IsUnAuthorized { get; set; }

    public required string ClientId { get; init; }

    public required string Username { get; init; }

    public required string Email { get; init; }

    public required string Title { get; init; }

    public required long PlexId { get; init; }

    public required string Uuid { get; init; }

    public required string CustomAuthenticationToken { get; init; }

    public required bool IsValidated { get; init; }

    public required DateTime? ValidatedAt { get; init; }

    public required bool Is2Fa { get; init; }

    public required PlexSubscriptionStatus SubscriptionStatus { get; init; } = PlexSubscriptionStatus.Unknown;

    public required bool HasPlexPass { get; init; }

    public required bool HasRemoteWatchPass { get; init; }

    public required string? SubscriptionDescription { get; init; }

    public required string? SubscriptionPlan { get; init; }

    public required DateTime? SubscribedAt { get; init; }
}

public class ValidatePlexTokenPlexAccountRequestValidator : Validator<ValidatePlexTokenEndpointRequest>
{
    public ValidatePlexTokenPlexAccountRequestValidator()
    {
        RuleFor(x => x.PlexAccountId).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ManualAuthenticationToken).NotEmpty().MinimumLength(5);
    }
}

public class ValidatePlexTokenEndpoint
    : Endpoint<ValidatePlexTokenEndpointRequest, ResultDTO<ValidatePlexTokenEndpointResponse>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly INotificationHubService _notificationHubService;
    private readonly ITelemetry _telemetry;

    public ValidatePlexTokenEndpoint(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        INotificationHubService notificationHubService,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<ValidatePlexTokenEndpoint>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _notificationHubService = notificationHubService;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Post(ApiRoutes.PlexAccountController + "/validate/token");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<ValidatePlexTokenEndpointResponse>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status401Unauthorized, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(ValidatePlexTokenEndpointRequest req, CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext, req);

        var validateResult = await _commandExecutor.Send(
            new ValidatePlexTokenCommand(req.ManualAuthenticationToken),
            ct
        );

        // If the PlexAPI rejects the token with 401 Unauthorized
        if (validateResult.HasPlex401UnauthorizedError())
        {
            await PersistValidationResult(req, false, null, ct);

            _log.Here()
                .Warning(
                    "Failed to validate the PlexAccount Authentication Token for user {PlexAccountDisplayName} from the PlexApi",
                    req.DisplayName
                );

            var response = new ValidatePlexTokenEndpointResponse
            {
                IsUnAuthorized = true,
                ClientId = string.Empty,
                Username = string.Empty,
                Email = string.Empty,
                Title = string.Empty,
                PlexId = 0,
                Uuid = string.Empty,
                CustomAuthenticationToken = string.Empty,
                IsValidated = false,
                ValidatedAt = null,
                Is2Fa = false,
                SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                HasPlexPass = false,
                HasRemoteWatchPass = false,
                SubscriptionDescription = null,
                SubscriptionPlan = null,
                SubscribedAt = null,
            };
            _telemetry.PlexAuthenticationProcessed(req.PlexAccountId, validateResult);
            await Send.FluentResult(Result.Ok(response), ct);
            return;
        }

        if (validateResult.IsSuccess)
        {
            await PersistValidationResult(req, validateResult.Value.IsValidated, validateResult.Value.ValidatedAt, ct);

            _log.Here()
                .Information(
                    "Successfully validated the PlexAccount Authentication Token for user {PlexAccountDisplayName} from the PlexApi",
                    req.DisplayName
                );

            var response = new ValidatePlexTokenEndpointResponse
            {
                IsUnAuthorized = false,
                ClientId = validateResult.Value.ClientId,
                Username = validateResult.Value.Username,
                Email = validateResult.Value.Email,
                Title = validateResult.Value.Title,
                PlexId = validateResult.Value.PlexId,
                Uuid = validateResult.Value.Uuid,
                CustomAuthenticationToken = validateResult.Value.AuthenticationToken,
                IsValidated = validateResult.Value.IsValidated,
                ValidatedAt = validateResult.Value.ValidatedAt,
                Is2Fa = validateResult.Value.Is2Fa,
                SubscriptionStatus = validateResult.Value.SubscriptionStatus,
                HasPlexPass = validateResult.Value.HasPlexPass,
                HasRemoteWatchPass = validateResult.Value.HasRemoteWatchPass,
                SubscriptionDescription = validateResult.Value.SubscriptionDescription,
                SubscriptionPlan = validateResult.Value.SubscriptionPlan,
                SubscribedAt = validateResult.Value.SubscribedAt,
            };
            _telemetry.PlexAuthenticationProcessed(
                req.PlexAccountId,
                validateResult,
                new PlexAuthenticationTelemetryDTO { IsValidated = validateResult.Value.IsValidated }
            );
            await Send.FluentResult(Result.Ok(response), ct);
            return;
        }

        _telemetry.PlexAuthenticationProcessed(req.PlexAccountId, validateResult);
        // Default: return all errors if none of the above conditions matched
        await Send.FluentResult(validateResult, ct);
    }

    private async Task PersistValidationResult(
        ValidatePlexTokenEndpointRequest request,
        bool isValidated,
        DateTime? validatedAt,
        CancellationToken ct
    )
    {
        // Validation is also used before account creation, when there is no database row to update yet.
        if (request.PlexAccountId <= 0)
            return;

        // Match GetAuthToken in the write itself: a draft or a superseded token cannot validate this row.
        var updated = await _dbContext
            .PlexAccounts.Where(x =>
                x.Id == request.PlexAccountId
                && (x.Username != "" && x.Password != "" ? x.AuthenticationToken : x.CustomAuthenticationToken)
                    == request.ManualAuthenticationToken
            )
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.IsValidated, isValidated)
                        .SetProperty(x => x.ValidatedAt, isValidated ? validatedAt : null),
                ct
            );
        if (updated != 0)
            await _notificationHubService.SendRefreshNotificationAsync(RefreshDataType.PlexAccount);
    }
}
