namespace Reaparr.Application;

public sealed class DeleteAppriseIntegrationEndpoint : EndpointWithoutRequest
{
    private readonly IReaparrDbContext _dbContext;

    public DeleteAppriseIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Delete(ApiRoutes.IntegrationController + "/Apprise/{integrationId:guid}");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var integrationId = Route<Guid>("integrationId");
        var deleted = await _dbContext
            .AppriseNotificationIntegrations.Where(x => x.Id == integrationId)
            .ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.NoContentAsync(ct);
    }
}
