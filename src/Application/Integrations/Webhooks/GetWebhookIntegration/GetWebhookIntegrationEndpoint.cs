namespace Reaparr.Application;

public sealed class GetWebhookIntegrationEndpoint : EndpointWithoutRequest<ResultDTO<WebhookIntegrationDTO>>
{
    private readonly IReaparrDbContext _dbContext;

    public GetWebhookIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Get(ApiRoutes.IntegrationController + "/Webhooks/{integrationId:guid}");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("integrationId");
        var integration = await _dbContext.WebhookNotificationIntegrations.SingleOrDefaultAsync(
            x => x.Id == id,
            CancellationToken.None
        );
        if (integration is null)
        {
            await Send.FluentResult(ResultExtensions.Create404NotFoundResult(), ct);
            return;
        }

        HttpContext.Response.Headers.CacheControl = "no-store";
        await Send.FluentResult(Result.Ok(integration.ToDTO()), ct);
    }
}
