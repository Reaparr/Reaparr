using RestSharp;
using RestSharp.Serializers.Json;

namespace Reaparr.Application;

public record CheckAppriseConnectionRequest
{
    public required string Url { get; init; }
    public required string ConfigId { get; init; }
    public string? Tag { get; init; }
    public string? HeaderName { get; init; }
    public string? HeaderValue { get; init; }
}

public sealed class CheckAppriseConnectionRequestValidator : Validator<CheckAppriseConnectionRequest>
{
    public CheckAppriseConnectionRequestValidator()
    {
        RuleFor(x => x.Url)
            .Must(url => url.ParseHttpUrl() is { UserInfo.Length: 0, Fragment.Length: 0, Query.Length: 0 })
            .WithMessage("A valid Apprise base URL is required.");
        RuleFor(x => x.Tag).MaximumLength(512);
    }
}

public sealed class CheckAppriseConnectionEndpoint
    : Endpoint<CheckAppriseConnectionRequest, ResultDTO<NotificationTestAcknowledgment>>
{
    private readonly IAppBuildInfo _buildInfo;
    private readonly IAppRuntimeInfo _runtimeInfo;

    public CheckAppriseConnectionEndpoint(IAppBuildInfo buildInfo, IAppRuntimeInfo runtimeInfo)
    {
        _buildInfo = buildInfo;
        _runtimeInfo = runtimeInfo;
    }

    public override void Configure()
    {
        Post(ApiRoutes.IntegrationController + "/Apprise/Connection");
        Policies("AuthenticatedUsers");
        Description(x => x.Produces<ResultDTO<NotificationTestAcknowledgment>>().Produces(502).Produces(504));
    }

    public override async Task HandleAsync(CheckAppriseConnectionRequest req, CancellationToken ct)
    {
        var destination = new Uri($"{req.Url.TrimEnd('/')}/notify/{Uri.EscapeDataString(req.ConfigId)}");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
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
        var status = await Result.Try(async Task<int> () =>
        {
            using var client = new RestClient(
                new RestClientOptions(destination)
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
            var request = new RestRequest { Method = Method.Post }.AddJsonBody(
                new
                {
                    Title = "Reaparr test notification",
                    Body = client.Serializers.GetSerializer(RestSharp.DataFormat.Json).Serializer.Serialize(payload),
                    Type = "info",
                    Format = "text",
                    req.Tag,
                }
            );
            if (!string.IsNullOrEmpty(req.HeaderName) && !string.IsNullOrEmpty(req.HeaderValue))
                request.AddHeader(req.HeaderName, req.HeaderValue);

            var response = await client.ExecuteAsync(request, deadline.Token);
            return (int)response.StatusCode;
        });

        if (status.IsFailed)
        {
            var failure =
                ct.IsCancellationRequested
                    ? ResultExtensions.TaskIsCancelled(nameof(HandleAsync)).ToResult<NotificationTestAcknowledgment>()
                : deadline.IsCancellationRequested
                    ? ResultExtensions
                        .Create504GatewayTimeoutResult("Apprise did not respond in time.")
                        .ToResult<NotificationTestAcknowledgment>()
                : ResultExtensions
                    .Create502BadGatewayResult("Could not connect to Apprise.")
                    .ToResult<NotificationTestAcknowledgment>();
            await Send.FluentResult(failure, CancellationToken.None);
            return;
        }

        var result = status.Value is >= 200 and < 300
            ? Result.Ok(new NotificationTestAcknowledgment("Apprise accepted the test notification."))
            : ResultExtensions
                .Create502BadGatewayResult($"Apprise returned HTTP {status.Value}.")
                .ToResult<NotificationTestAcknowledgment>();
        await Send.FluentResult(result, ct);
    }
}
