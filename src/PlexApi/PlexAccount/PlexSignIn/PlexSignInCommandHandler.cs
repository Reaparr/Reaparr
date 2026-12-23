namespace Reaparr.PlexApi;

public class ValidatePlexAccountEndpointRequestValidator : Validator<PlexSignInCommand>
{
    public ValidatePlexAccountEndpointRequestValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty().MinimumLength(5);

        RuleFor(x => x.Username).NotEmpty().MinimumLength(5);

        RuleFor(x => x.Password).NotEmpty().MinimumLength(5);

        RuleFor(x => x.VerificationCode).Length(6).When(m => !string.IsNullOrEmpty(m.VerificationCode));
    }
}

public class PlexSignInCommandHandler : ICommandHandler<PlexSignInCommand, Result<PlexSignInCommandResult>>
{
    private readonly ILogger _log;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public PlexSignInCommandHandler(ILogger log, IPlexApiClientFactory plexApiClientFactory)
    {
        _log = log.ForContext<PlexSignInCommandHandler>();
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<PlexSignInCommandResult>> ExecuteAsync(PlexSignInCommand command, CancellationToken ct)
    {
        _log.Here().Debug("Requesting PlexToken for account {UserName}", command.Username);

        using var client = _plexApiClientFactory.CreateTvClient(clientId: command.ClientId);
        var response = await client
            .PlexTvV2Authentication.PostUsersSignInDataAsync(
                login: command.Username,
                password: command.Password,
                rememberMe: false,
                verificationCode: command.VerificationCode,
                cancellationToken: ct
            )
            .ToResponse();
        if (response.IsCancelledOrFailed)
            return response.ToResult<PlexSignInCommandResult>().LogIfFailed();

        var result = response.Map(account => new PlexSignInCommandResult
        {
            ClientId = command.ClientId,
            Username = command.Username,
            Password = command.Password,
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
                command.Username
            );

        return result;
    }
}
