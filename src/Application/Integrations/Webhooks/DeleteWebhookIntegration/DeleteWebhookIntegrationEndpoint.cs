namespace Reaparr.Application;

public sealed class DeleteWebhookIntegrationEndpoint : EndpointWithoutRequest
{
    private readonly IReaparrDbContext _dbContext;

    public DeleteWebhookIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Delete(ApiRoutes.IntegrationController + "/Webhooks/{integrationId:guid}");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var integrationId = Route<Guid>("integrationId");
        var deleted = await _dbContext
            .WebhookNotificationIntegrations.Where(x => x.Id == integrationId)
            .ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            await Send.FluentResult(ResultExtensions.Create404NotFoundResult(), ct);
            return;
        }
        await Send.NoContentAsync(ct);
    }
}
