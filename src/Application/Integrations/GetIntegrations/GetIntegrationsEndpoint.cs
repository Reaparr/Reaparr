namespace Reaparr.Application;

public record IntegrationSummary
{
    public required Guid Id { get; init; }
    public required IntegrationType Type { get; init; }
    public required string Name { get; init; }
    public required string BaseUrl { get; init; }
    public required bool Enabled { get; init; }
    public required bool Configured { get; init; }
    public string? Category { get; init; }
    public TestConnectionResult? StartupCheck { get; init; }
}

public class GetIntegrationsEndpoint : EndpointWithoutRequest<ResultDTO<List<IntegrationSummary>>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly INotificationIntegration _notifications;

    public GetIntegrationsEndpoint(ILogger log, IReaparrDbContext dbContext, INotificationIntegration notifications)
    {
        _log = log.ForContext<GetIntegrationsEndpoint>();
        _dbContext = dbContext;
        _notifications = notifications;
    }

    public override void Configure()
    {
        Get(ApiRoutes.IntegrationController);
        Description(x =>
            x.Produces<ResultDTO<List<IntegrationSummary>>>()
                .Produces<BaseResultDTO>(StatusCodes.Status500InternalServerError)
        );
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        _log.Here().DebugApiCall(HttpContext);
        var sonarr = await _dbContext
            .SonarrIntegrations.Select(x => new IntegrationSummary
            {
                Id = x.Id,
                Type = IntegrationType.Sonarr,
                Name = x.DisplayName,
                BaseUrl = x.BaseUrl,
                Enabled = true,
                Configured = x.ProvisioningState == IntegrationProvisioningState.Configured,
                Category = x.Category,
            })
            .ToListAsync(ct);
        var radarr = await _dbContext
            .RadarrIntegrations.Select(x => new IntegrationSummary
            {
                Id = x.Id,
                Type = IntegrationType.Radarr,
                Name = x.DisplayName,
                BaseUrl = x.BaseUrl,
                Enabled = true,
                Configured = x.ProvisioningState == IntegrationProvisioningState.Configured,
                Category = x.Category,
            })
            .ToListAsync(ct);
        var notifications = _notifications;
        var apprise = await _dbContext
            .AppriseNotificationIntegrations
            .Select(x => new IntegrationSummary
            {
                Id = x.Id,
                Type = IntegrationType.Apprise,
                Name = x.DisplayName,
                BaseUrl = x.Url,
                Enabled = x.Enabled,
                Configured = !string.IsNullOrWhiteSpace(x.Url) && !string.IsNullOrWhiteSpace(x.ConfigId),
                StartupCheck = notifications.GetStartupCheck(x),
            })
            .ToListAsync(ct);
        var webhooks = await _dbContext
            .WebhookNotificationIntegrations
            .Select(x => new IntegrationSummary
            {
                Id = x.Id,
                Type = IntegrationType.Webhook,
                Name = x.DisplayName,
                BaseUrl = x.Url,
                Enabled = x.Enabled,
                Configured = !string.IsNullOrWhiteSpace(x.Url),
                StartupCheck = notifications.GetStartupCheck(x),
            })
            .ToListAsync(ct);
        HttpContext.Response.Headers.CacheControl = "no-store";
        var integrations = sonarr
            .Concat(radarr)
            .Concat(apprise)
            .Concat(webhooks)
            .OrderBy(x => x.Type)
            .ThenBy(x => x.Name)
            .ToList();
        await Send.FluentResult(Result.Ok(integrations), ct);
    }
}
