using RestSharp;
using RestSharp.Serializers.Json;

namespace Reaparr.Application;

public sealed record CheckWebhookConnectionRequest
{
    public required string Url { get; init; }
    public string? HeaderName { get; init; }
    public string? HeaderValue { get; init; }
}

public sealed class CheckWebhookConnectionRequestValidator : Validator<CheckWebhookConnectionRequest>
{
    public CheckWebhookConnectionRequestValidator()
    {
        RuleFor(x => x.Url)
            .Must(url => url.ParseHttpUrl() is { UserInfo.Length: 0, Fragment.Length: 0 })
            .WithMessage("A valid Webhook URL is required.");
    }
}

public sealed class CheckWebhookConnectionEndpoint
    : Endpoint<CheckWebhookConnectionRequest, ResultDTO<NotificationTestAcknowledgment>>
{
    private readonly IAppBuildInfo _buildInfo;
    private readonly IAppRuntimeInfo _runtimeInfo;

    public CheckWebhookConnectionEndpoint(IAppBuildInfo buildInfo, IAppRuntimeInfo runtimeInfo)
    {
        _buildInfo = buildInfo;
        _runtimeInfo = runtimeInfo;
    }

    public override void Configure()
    {
        Post(ApiRoutes.IntegrationController + "/Webhooks/Connection");
        Policies("AuthenticatedUsers");
        Description(x => x.Produces<ResultDTO<NotificationTestAcknowledgment>>().Produces(502).Produces(504));
    }

    public override async Task HandleAsync(CheckWebhookConnectionRequest req, CancellationToken ct)
    {
        var payload = new
        {
            EventId = Guid.NewGuid(),
            EventType = NotificationEvent.Test,
            SchemaVersion = 1,
            OccurredAt = DateTime.UtcNow,
            Instance = new
            {
                InstanceRunId = Guid.Parse(_runtimeInfo.AppRunId),
                Version = _buildInfo.Version,
                InformationalVersion = _buildInfo.InformationalVersion,
                RuntimeMode = _buildInfo.RuntimeMode,
                RuntimeIdentifier = _buildInfo.RuntimeIdentifier,
                Environment = _runtimeInfo.DotnetEnvironment,
            },
            Data = new { IntegrationId = Guid.NewGuid() },
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var status = await Result.Try(async Task<int> () =>
        {
            using var client = new RestClient(
                new RestClientOptions(new Uri(req.Url))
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
            if (!string.IsNullOrEmpty(req.HeaderName) && !string.IsNullOrEmpty(req.HeaderValue))
                request.AddHeader(req.HeaderName, req.HeaderValue);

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
