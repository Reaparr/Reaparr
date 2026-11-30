namespace Reaparr.Application;

public record TestConnectionToSonarrCommand(Guid? IntegrationId, string? Url, string? ApiKey)
    : ICommand<Result<TestConnectionResult>>;

public class TestConnectionToSonarrCommandValidator : AbstractValidator<TestConnectionToSonarrCommand>
{
    public TestConnectionToSonarrCommandValidator()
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
            .WithMessage("Provided Sonarr URL must be a valid http/https URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.Url));
    }
}

public class TestConnectionToSonarrCommandHandler
    : ICommandHandler<TestConnectionToSonarrCommand, Result<TestConnectionResult>>
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ISonarrHttpClientFactory _sonarrHttpClientFactory;
    private readonly INotificationIntegration _notificationIntegration;

    public TestConnectionToSonarrCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        ISonarrHttpClientFactory sonarrHttpClientFactory,
        INotificationIntegration notificationIntegration
    )
    {
        _dbContextFactory = dbContextFactory;
        _sonarrHttpClientFactory = sonarrHttpClientFactory;
        _notificationIntegration = notificationIntegration;
    }

    public async Task<Result<TestConnectionResult>> ExecuteAsync(
        TestConnectionToSonarrCommand command,
        CancellationToken ct
    )
    {
        if (!command.IntegrationId.HasValue)
            return await TestAsync(command.Url, command.ApiKey, ct);

        using var dbContext = await _dbContextFactory.CreateAsync();
        var integration = await dbContext
            .SonarrIntegrations.AsTracking()
            .SingleOrDefaultAsync(x => x.Id == command.IntegrationId.Value, ct);
        if (integration is null)
            return ResultExtensions.EntityNotFound(nameof(SonarrIntegration), command.IntegrationId.Value);

        var useStoredCredentials = string.IsNullOrWhiteSpace(command.Url) && string.IsNullOrWhiteSpace(command.ApiKey);
        var testedUrl = integration.BaseUrl;
        var testedApiKey = integration.SonarrApiKey;
        var previousStatus = integration.LastConnectionTestStatus;
        var previousHttpStatusCode = integration.LastConnectionTestHttpStatusCode;
        var previousErrorMessage = integration.LastConnectionTestErrorMessage;
        var previousTestedAt = integration.LastConnectionTestedAt;
        var result = useStoredCredentials
            ? await TestAsync(testedUrl, testedApiKey, ct)
            : await TestAsync(command.Url, command.ApiKey, ct);
        if (result.IsFailed)
            return result.LogIfFailed();

        if (!useStoredCredentials || ct.IsCancellationRequested)
            return result;

        var updated = await dbContext
            .SonarrIntegrations.Where(x =>
                x.Id == integration.Id
                && x.BaseUrl == testedUrl
                && x.SonarrApiKey == testedApiKey
                && x.LastConnectionTestStatus == previousStatus
                && x.LastConnectionTestHttpStatusCode == previousHttpStatusCode
                && x.LastConnectionTestErrorMessage == previousErrorMessage
                && x.LastConnectionTestedAt == previousTestedAt
            )
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.LastConnectionTestStatus, result.Value.Status)
                        .SetProperty(x => x.LastConnectionTestHttpStatusCode, result.Value.HttpStatusCode)
                        .SetProperty(x => x.LastConnectionTestErrorMessage, result.Value.ErrorMessage)
                        .SetProperty(x => x.LastConnectionTestedAt, result.Value.TestedAt),
                ct
            );
        if (updated == 0)
            return result;

        var current = result.Value;
        if (previousHttpStatusCode.HasValue && IsUnreachable(current.Status, current.HttpStatusCode))
            await _notificationIntegration.TrackSonarrUnreachableAsync(integration.Id);
        else if (IsUnreachable(previousStatus, previousHttpStatusCode) && current.HttpStatusCode.HasValue)
            await _notificationIntegration.TrackSonarrReachableAsync(integration.Id);

        if (previousStatus == TestConnectionStatus.Success && current.HttpStatusCode is 401 or 403)
            await _notificationIntegration.TrackSonarrCredentialsRejectedAsync(integration.Id);
        else if (previousHttpStatusCode is 401 or 403 && current.Status == TestConnectionStatus.Success)
            await _notificationIntegration.TrackSonarrCredentialsRestoredAsync(integration.Id);

        return result;
    }

    private static bool IsUnreachable(TestConnectionStatus status, int? httpStatusCode) =>
        status == TestConnectionStatus.ConnectionFailed && httpStatusCode is null;

    private async Task<Result<TestConnectionResult>> TestAsync(string? url, string? apiKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.TrimEnd('/').IsValidHttpUrl())
            return Result.Ok(CreateResult(TestConnectionStatus.UrlIsInvalid, null, "URL is invalid."));
        if (string.IsNullOrWhiteSpace(apiKey))
            return Result.Ok(CreateResult(TestConnectionStatus.InvalidApiKey, null, "API key is invalid."));

        var clientResult = _sonarrHttpClientFactory.Create(url, apiKey);
        if (clientResult.IsFailed)
            return clientResult.ToResult<TestConnectionResult>().LogIfFailed();

        using var client = clientResult.Value;
        return await client.TestSonarrConnectionAsync(ct);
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
