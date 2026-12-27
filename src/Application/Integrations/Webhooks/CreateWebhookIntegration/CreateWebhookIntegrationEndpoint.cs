namespace Reaparr.Application;

public sealed class CreateWebhookIntegrationRequest
{
    public required string DisplayName { get; init; }
    public required bool Enabled { get; init; }
    public required string Url { get; init; }
    public required string? HeaderName { get; init; }
    public required string? HeaderValue { get; init; }
    public required List<NotificationEvent> DisabledEvents { get; init; }
}

public sealed class CreateWebhookIntegrationRequestValidator : Validator<CreateWebhookIntegrationRequest>
{
    public CreateWebhookIntegrationRequestValidator()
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

public sealed class CreateWebhookIntegrationEndpoint
    : Endpoint<CreateWebhookIntegrationRequest, ResultDTO<WebhookIntegrationDTO>>
{
    private readonly IReaparrDbContext _dbContext;

    public CreateWebhookIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Post(ApiRoutes.IntegrationController + "/Webhooks");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(CreateWebhookIntegrationRequest req, CancellationToken ct)
    {
        var integration = new WebhookIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = req.DisplayName,
            Url = req.Url,
            Enabled = req.Enabled,
            HeaderName = string.IsNullOrEmpty(req.HeaderName) ? null : req.HeaderName,
            HeaderValue = string.IsNullOrEmpty(req.HeaderValue) ? null : req.HeaderValue,
            DisabledEvents = req.DisabledEvents,
        };

        _dbContext.WebhookNotificationIntegrations.Add(integration);
        await _dbContext.SaveChangesAsync(ct);

        HttpContext.Response.Headers.CacheControl = "no-store";
        await Send.FluentResult(
            Result.Ok(integration.ToDTO()).Add201CreatedRequestSuccess("Notification integration created."),
            ct
        );
    }
}
