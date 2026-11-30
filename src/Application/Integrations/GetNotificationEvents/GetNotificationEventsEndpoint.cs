namespace Reaparr.Application;

public sealed record NotificationEventOption(NotificationEvent EventType, string Category, string Title);

public sealed class GetNotificationEventsEndpoint : EndpointWithoutRequest<ResultDTO<List<NotificationEventOption>>>
{
    private static readonly List<NotificationEventOption> _events = NotificationEventDefinition
        .ByEvent.Select(x => new NotificationEventOption(x.Key, x.Value.Category, x.Value.Title))
        .ToList();

    public GetNotificationEventsEndpoint() { }

    public override void Configure()
    {
        Get(ApiRoutes.IntegrationController + "/NotificationEvents");
        Policies("AuthenticatedUsers");
    }

    public override Task HandleAsync(CancellationToken ct) => Send.FluentResult(Result.Ok(_events), ct);
}
