namespace Reaparr.Application;

public sealed class CreateAppriseIntegrationRequest
{
    public required string DisplayName { get; init; }

    public required bool Enabled { get; init; }

    public required string Url { get; init; }

    public required string? HeaderName { get; init; }

    public required string? HeaderValue { get; init; }

    public required string ConfigId { get; init; }

    public required string? Tag { get; init; }

    public required List<NotificationEvent> DisabledEvents { get; init; }
}

public sealed class CreateAppriseIntegrationRequestValidator : Validator<CreateAppriseIntegrationRequest>
{
    public CreateAppriseIntegrationRequestValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty();
        RuleFor(x => x.Url)
            .Must(url => url.ParseHttpUrl() is { UserInfo.Length: 0, Fragment.Length: 0, Query.Length: 0 })
            .WithMessage("A valid Apprise base URL is required.");
        RuleFor(x => x.Tag).MaximumLength(512);
        RuleFor(x => x.DisabledEvents).NotNull();
        RuleForEach(x => x.DisabledEvents)
            .Must(NotificationEventDefinition.ByEvent.ContainsKey)
            .WithMessage("Select a subscribable notification event.");
    }
}

public sealed class CreateAppriseIntegrationEndpoint
    : Endpoint<CreateAppriseIntegrationRequest, ResultDTO<AppriseIntegrationDTO>>
{
    private readonly IReaparrDbContext _dbContext;

    public CreateAppriseIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Post(ApiRoutes.IntegrationController + "/Apprise");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(CreateAppriseIntegrationRequest req, CancellationToken ct)
    {
        var integration = new AppriseIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = req.DisplayName,
            Enabled = req.Enabled,
            Url = req.Url,
            HeaderName = string.IsNullOrEmpty(req.HeaderName) ? null : req.HeaderName,
            HeaderValue = string.IsNullOrEmpty(req.HeaderValue) ? null : req.HeaderValue,
            ConfigId = req.ConfigId,
            Tag = req.Tag,
            DisabledEvents = req.DisabledEvents,
        };
        _dbContext.AppriseNotificationIntegrations.Add(integration);
        await _dbContext.SaveChangesAsync(ct);

        HttpContext.Response.Headers.CacheControl = "no-store";
        var result = Result.Ok(integration.ToDTO()).Add201CreatedRequestSuccess("Notification integration created.");
        await Send.FluentResult(result, ct);
    }
}
