using RestSharp;
using RestSharp.Serializers.Json;

namespace Reaparr.Application;

public sealed class TestWebhookIntegrationEndpoint : EndpointWithoutRequest<ResultDTO<NotificationTestAcknowledgment>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IAppBuildInfo _buildInfo;
    private readonly IAppRuntimeInfo _runtimeInfo;

    public TestWebhookIntegrationEndpoint(
        IReaparrDbContext dbContext,
        IAppBuildInfo buildInfo,
        IAppRuntimeInfo runtimeInfo
    )
    {
        _dbContext = dbContext;
        _buildInfo = buildInfo;
        _runtimeInfo = runtimeInfo;
    }

    public override void Configure()
    {
        Post(ApiRoutes.IntegrationController + "/Webhooks/{integrationId:guid}/Test");
        Policies("AuthenticatedUsers");
        Description(x =>
            x.Produces<ResultDTO<NotificationTestAcknowledgment>>(200).Produces(404).Produces(502).Produces(504)
        );
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var integrationId = Route<Guid>("integrationId");
        var integration = await _dbContext.WebhookNotificationIntegrations.SingleOrDefaultAsync(
            x => x.Id == integrationId,
            ct
        );
        if (integration is null)
        {
            await Send.FluentResult(ResultExtensions.Create404NotFoundResult(), ct);
            return;
        }

        var payload = new
        {
            EventId = Guid.NewGuid(),
            EventType = NotificationEvent.Test,
            SchemaVersion = 1,
            OccurredAt = DateTime.UtcNow,
            Instance = new
            {
                InstanceRunId = Guid.Parse(_runtimeInfo.AppRunId),
                _buildInfo.Version,
                _buildInfo.InformationalVersion,
                _buildInfo.RuntimeMode,
                _buildInfo.RuntimeIdentifier,
                Environment = _runtimeInfo.DotnetEnvironment,
            },
            Data = new { IntegrationId = integration.Id },
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var status = await Result.Try(async Task<int> () =>
        {
            using var client = new RestClient(
                new RestClientOptions(new Uri(integration.Url))
                {
                    FollowRedirects = false,
                    ConfigureMessageHandler = static handler =>
                    {
                        handler.Dispose();
                        return new SocketsHttpHandler
                        {
                            AllowAutoRedirect = false,
                            UseCookies = false,
                            ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
                        };
                    },
                    ThrowOnAnyError = true,
                    CalculateResponseStatus = static _ => ResponseStatus.Completed,
                    SetErrorExceptionOnUnsuccessfulStatusCode = false,
                },
                configureSerialization: serializers =>
                    serializers.UseSystemTextJson(DefaultJsonSerializerOptions.ConfigStandard)
            );
            var request = new RestRequest { Method = Method.Post }.AddJsonBody(payload);
            if (!string.IsNullOrEmpty(integration.HeaderName) && !string.IsNullOrEmpty(integration.HeaderValue))
                request.AddHeader(integration.HeaderName, integration.HeaderValue);

            var response = await client.ExecuteAsync(request, deadline.Token);
            return (int)response.StatusCode;
        });
        if (status.IsFailed)
        {
            if (ct.IsCancellationRequested)
            {
                await Send.FluentResult(
                    ResultExtensions.TaskIsCancelled(nameof(HandleAsync)).ToResult<NotificationTestAcknowledgment>(),
                    CancellationToken.None
                );
                return;
            }
            var failure = deadline.IsCancellationRequested
                ? ResultExtensions
                    .Create504GatewayTimeoutResult("Webhook did not respond in time.")
                    .ToResult<NotificationTestAcknowledgment>()
                : ResultExtensions
                    .Create502BadGatewayResult("Could not connect to Webhook.")
                    .ToResult<NotificationTestAcknowledgment>();
            await Send.FluentResult(failure, ct);
            return;
        }

        var result = status.Value is >= 200 and < 300
            ? Result.Ok(new NotificationTestAcknowledgment("Webhook accepted the test notification."))
            : ResultExtensions
                .Create502BadGatewayResult($"Webhook returned HTTP {status.Value}.")
                .ToResult<NotificationTestAcknowledgment>();
        await Send.FluentResult(result, ct);
    }
}
