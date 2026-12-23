namespace Reaparr.PlexApi;

public class ValidatePlexTokenCommandValidator : Validator<ValidatePlexTokenCommand>
{
    public ValidatePlexTokenCommandValidator()
    {
        RuleFor(x => x.AuthenticationToken).MinimumLength(5);
    }
}

public class ValidatePlexTvTokenCommandHandler
    : ICommandHandler<ValidatePlexTokenCommand, Result<ValidatePlexTokenCommandResult>>
{
    private readonly IPlexApiClientFactory _plexApiClientFactory;
    private readonly ILogger _log;

    public ValidatePlexTvTokenCommandHandler(ILogger log, IPlexApiClientFactory plexApiClientFactory)
    {
        _log = log.ForContext<ValidatePlexTvTokenCommandHandler>();

        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<ValidatePlexTokenCommandResult>> ExecuteAsync(
        ValidatePlexTokenCommand command,
        CancellationToken ct
    )
    {
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(ValidatePlexTokenCommand));

        var clientId = Guid.NewGuid().ToString();
        using var client = _plexApiClientFactory.CreateTvClient(command.AuthenticationToken, clientId);
        var response = await client.PlexTvV2Authentication.GetTokenDetailsAsync(cancellationToken: ct).ToResponse();
        if (response.IsCancelledOrFailed)
            return response.ToResult<ValidatePlexTokenCommandResult>();

        var result = response.Map(account => new ValidatePlexTokenCommandResult
        {
            ClientId = clientId,
            Username = account.Username,
            PlexId = account.Id,
            Uuid = account.Uuid,
            IsValidated = true,
            ValidatedAt = DateTime.UtcNow,
            Title = account.Title,
            Email = account.Email,
            AuthenticationToken = account.AuthToken,
            Is2Fa = account.TwoFactorEnabled,
            SubscriptionStatus = PlexSubscriptionStatusClassifier.Classify(
                account.Subscription,
                account.Subscriptions,
                account.SubscriptionDescription,
                account.Entitlements
            ),
        });
        _log.Here()
            .Information(
                "Successfully retrieved the PlexAccount data for user {UserName} from the PlexApi",
                result.Value.Username
            );

        return result;
    }
}
