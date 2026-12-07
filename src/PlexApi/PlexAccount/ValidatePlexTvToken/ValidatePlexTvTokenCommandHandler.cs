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
        var clientId = Guid.NewGuid().ToString();
        var client = _plexApiClientFactory.CreatePlexTvClient();
        var response = await OpenPlexApiExtensions.ToResponse(client
                .User.GetAsync(
                    options =>
                    {
                        options.Headers.Add("X-Plex-Client-Identifier", clientId);
                        options.Headers.Add("X-Plex-Token", command.AuthenticationToken);
                    },
                    ct
                ), ct);
        if (response.IsCancelledOrFailed)
            return response.ToResult<ValidatePlexTokenCommandResult>();

        var result = response.Map(account => new ValidatePlexTokenCommandResult
        {
            ClientId = clientId,
            Username = account.Username!,
            PlexId = account.Id!.Value,
            Uuid = account.Uuid!,
            IsValidated = true,
            ValidatedAt = DateTime.UtcNow,
            Title = account.Title!,
            Email = account.Email!,
            AuthenticationToken = account.AuthToken!,
            Is2Fa = account.TwoFactorEnabled.GetValueOrDefault(),
        });
        _log.Here()
            .Information(
                "Successfully retrieved the PlexAccount data for user {UserName} from the PlexApi",
                result.Value.Username
            );

        return result;
    }
}
