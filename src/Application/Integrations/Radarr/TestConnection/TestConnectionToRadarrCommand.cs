namespace Reaparr.Application;

public record TestConnectionToRadarrCommand(Guid? IntegrationId, string? Url, string? ApiKey)
    : ICommand<Result<TestConnectionResult>>;

public class TestConnectionToRadarrCommandValidator : AbstractValidator<TestConnectionToRadarrCommand>
{
    public TestConnectionToRadarrCommandValidator()
    {
        RuleFor(x => x)
            .Must(x =>
            {
                var hasUrl = !string.IsNullOrWhiteSpace(x.Url);
                var hasApiKey = !string.IsNullOrWhiteSpace(x.ApiKey);
                return x.IntegrationId.HasValue ? hasUrl == hasApiKey : hasUrl && hasApiKey;
            })
            .WithMessage("Provide either an integration ID or a URL and API key.");
        RuleFor(x => x.IntegrationId).NotEmpty().When(x => x.IntegrationId.HasValue);
        RuleFor(x => x.Url)
            .Must(url => url is not null && url.TrimEnd('/').IsValidHttpUrl())
            .WithMessage("Provided Radarr URL must be a valid http/https URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.Url));
    }
}

public class TestConnectionToRadarrCommandHandler
    : ICommandHandler<TestConnectionToRadarrCommand, Result<TestConnectionResult>>
{
    private static readonly SemaphoreSlim _savedObservationGate = new(1, 1);
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IRadarrHttpClientFactory _radarrHttpClientFactory;
    private readonly INotificationIntegration _notifications;

    public TestConnectionToRadarrCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        IRadarrHttpClientFactory radarrHttpClientFactory,
        INotificationIntegration notifications
    )
    {
        _dbContextFactory = dbContextFactory;
        _radarrHttpClientFactory = radarrHttpClientFactory;
        _notifications = notifications;
    }

    public async Task<Result<TestConnectionResult>> ExecuteAsync(
        TestConnectionToRadarrCommand command,
        CancellationToken ct
    )
    {
        if (!command.IntegrationId.HasValue)
            return await TestAsync(command.Url, command.ApiKey, ct);

        using var dbContext = await _dbContextFactory.CreateAsync();
        var integration = await dbContext.RadarrIntegrations.SingleOrDefaultAsync(
            x => x.Id == command.IntegrationId.Value,
            ct
        );
        if (integration is null)
            return ResultExtensions.EntityNotFound(nameof(RadarrIntegration), command.IntegrationId.Value);

        var useStoredCredentials = string.IsNullOrWhiteSpace(command.Url) && string.IsNullOrWhiteSpace(command.ApiKey);
        var testedUrl = integration.BaseUrl;
        var testedApiKey = integration.RadarrApiKey;
        var result = useStoredCredentials
            ? await TestAsync(testedUrl, testedApiKey, ct)
            : await TestAsync(command.Url, command.ApiKey, ct);
        if (result.IsCancelledOrFailed)
            return result.LogIfFailed();

        if (!useStoredCredentials || ct.IsCancellationRequested)
            return result;

        var current = result.Value;
        await _savedObservationGate.WaitAsync(ct);
        try
        {
            // Serialize the conditional write and its handoff, not the upstream probe.
            var updated = await dbContext
                .RadarrIntegrations.Where(x =>
                    x.Id == integration.Id
                    && x.BaseUrl == testedUrl
                    && x.RadarrApiKey == testedApiKey
                    && x.LastConnectionTestedAt == integration.LastConnectionTestedAt
                )
                .ExecuteUpdateAsync(
                    setters =>
                        setters
                            .SetProperty(x => x.LastConnectionTestStatus, current.Status)
                            .SetProperty(x => x.LastConnectionTestHttpStatusCode, current.HttpStatusCode)
                            .SetProperty(x => x.LastConnectionTestErrorMessage, current.ErrorMessage)
                            .SetProperty(x => x.LastConnectionTestedAt, current.TestedAt),
                    ct
                );
            if (updated != 0)
                _notifications.TrackRadarrHealthChanged(
                    integration.Id,
                    integration.DisplayName,
                    integration.LastConnectionTestStatus,
                    integration.LastConnectionTestHttpStatusCode,
                    current
                );
        }
        finally
        {
            _savedObservationGate.Release();
        }

        return result;
    }

    private async Task<Result<TestConnectionResult>> TestAsync(string? url, string? apiKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.TrimEnd('/').IsValidHttpUrl())
            return Result.Ok(CreateResult(TestConnectionStatus.UrlIsInvalid, null, "URL is invalid."));
        if (string.IsNullOrWhiteSpace(apiKey))
            return Result.Ok(CreateResult(TestConnectionStatus.InvalidApiKey, null, "API key is invalid."));

        var clientResult = _radarrHttpClientFactory.Create(url, apiKey);
        if (clientResult.IsFailed)
            return clientResult.ToResult<TestConnectionResult>().LogIfFailed();

        using var client = clientResult.Value;
        return await client.TestRadarrConnectionAsync(ct);
    }

    private static TestConnectionResult CreateResult(
        TestConnectionStatus status,
        int? httpStatusCode,
        string? errorMessage
    ) =>
        new()
        {
            Status = status,
            HttpStatusCode = httpStatusCode,
            ErrorMessage = errorMessage,
            TestedAt = DateTime.UtcNow,
        };
}
