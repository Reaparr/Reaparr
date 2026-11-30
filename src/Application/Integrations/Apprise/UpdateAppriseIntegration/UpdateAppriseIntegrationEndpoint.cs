namespace Reaparr.Application;

public sealed record UpdateAppriseIntegrationRequest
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

public sealed class UpdateAppriseIntegrationRequestValidator : Validator<UpdateAppriseIntegrationRequest>
{
    public UpdateAppriseIntegrationRequestValidator()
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

public sealed class UpdateAppriseIntegrationEndpoint
    : Endpoint<UpdateAppriseIntegrationRequest, ResultDTO<AppriseIntegrationDTO>>
{
    private readonly IReaparrDbContext _dbContext;

    public UpdateAppriseIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Put(ApiRoutes.IntegrationController + "/Apprise/{integrationId:guid}");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(UpdateAppriseIntegrationRequest req, CancellationToken ct)
    {
        var integrationId = Route<Guid>("integrationId");
        var integration = await _dbContext
            .AppriseNotificationIntegrations.AsTracking()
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
        integration.ConfigId = req.ConfigId;
        integration.Tag = req.Tag;
        integration.DisabledEvents = req.DisabledEvents;

        await _dbContext.SaveChangesAsync(ct);
        HttpContext.Response.Headers.CacheControl = "no-store";
        await Send.FluentResult(Result.Ok(integration.ToDTO()), ct);
    }
}
