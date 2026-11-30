namespace Reaparr.Application;

public sealed record UpdateWebhookIntegrationRequest
{
    public required string DisplayName { get; init; }
    public required bool Enabled { get; init; }
    public required string Url { get; init; }
    public required string? HeaderName { get; init; }
    public required string? HeaderValue { get; init; }
    public required List<NotificationEvent> DisabledEvents { get; init; }
}

public sealed class UpdateWebhookIntegrationRequestValidator : Validator<UpdateWebhookIntegrationRequest>
{
    public UpdateWebhookIntegrationRequestValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty();
        RuleFor(x => x.Url)
            .Must(url => url.ParseHttpUrl() is { UserInfo.Length: 0, Fragment.Length: 0 })
            .WithMessage("A valid Webhook URL is required.");
        RuleFor(x => x.DisabledEvents).NotNull();
        RuleForEach(x => x.DisabledEvents)
            .Must(NotificationEventDefinition.ByEvent.ContainsKey)
            .WithMessage("Select a subscribable notification event.");
    }
}

public sealed class UpdateWebhookIntegrationEndpoint
    : Endpoint<UpdateWebhookIntegrationRequest, ResultDTO<WebhookIntegrationDTO>>
{
    private readonly IReaparrDbContext _dbContext;

    public UpdateWebhookIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Put(ApiRoutes.IntegrationController + "/Webhooks/{integrationId:guid}");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(UpdateWebhookIntegrationRequest req, CancellationToken ct)
    {
        var integrationId = Route<Guid>("integrationId");
        var integration = await _dbContext
            .WebhookNotificationIntegrations.AsTracking()
            .SingleOrDefaultAsync(x => x.Id == integrationId, ct);
        if (integration is null)
        {
            await Send.FluentResult(ResultExtensions.Create404NotFoundResult(), ct);
            return;
        }

        integration.DisplayName = req.DisplayName;
        integration.Enabled = req.Enabled;
        integration.Url = req.Url;
        integration.HeaderName = string.IsNullOrEmpty(req.HeaderName) ? null : req.HeaderName;
        integration.HeaderValue = string.IsNullOrEmpty(req.HeaderValue) ? null : req.HeaderValue;
        integration.DisabledEvents = req.DisabledEvents;

        await _dbContext.SaveChangesAsync(ct);
        HttpContext.Response.Headers.CacheControl = "no-store";
        await Send.FluentResult(Result.Ok(integration.ToDTO()), ct);
    }
}
