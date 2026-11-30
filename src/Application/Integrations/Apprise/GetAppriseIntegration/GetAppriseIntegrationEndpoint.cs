namespace Reaparr.Application;

public sealed class GetAppriseIntegrationEndpoint : EndpointWithoutRequest<ResultDTO<AppriseIntegrationDTO>>
{
    private readonly IReaparrDbContext _dbContext;

    public GetAppriseIntegrationEndpoint(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public override void Configure()
    {
        Get(ApiRoutes.IntegrationController + "/Apprise/{integrationId:guid}");
        Policies("AuthenticatedUsers");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("integrationId");
        var integration = await _dbContext.AppriseNotificationIntegrations.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (integration is null)
        {
            await Send.FluentResult(ResultExtensions.Create404NotFoundResult(), ct);
            return;
        }

        HttpContext.Response.Headers.CacheControl = "no-store";
        await Send.FluentResult(Result.Ok(integration.ToDTO()), ct);
    }
}
