using System.Collections.Concurrent;
using System.Net;

namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    // Match the exact endpoint and credentials checked, even if a save races an in-flight probe.
    private readonly ConcurrentDictionary<NotificationDestination, TestConnectionResult> _startupChecks = new();

    public TestConnectionResult? GetStartupCheck(AppriseIntegration integration) =>
        integration.Enabled ? _startupChecks.GetValueOrDefault(ToDestination(integration)) : null;

    public TestConnectionResult? GetStartupCheck(WebhookIntegration integration) =>
        integration.Enabled ? _startupChecks.GetValueOrDefault(ToDestination(integration)) : null;

    public async Task CheckDestinationsOnStartupAsync(CancellationToken cancellationToken)
    {
        List<NotificationDestination> destinations;
        using (var db = await _dbContextFactory.CreateAsync())
        {
            destinations = await db
                .WebhookNotificationIntegrations
                .Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Url))
                .Select(x => ToDestination(x))
                .ToListAsync(cancellationToken);
            destinations.AddRange(
                await db
                    .AppriseNotificationIntegrations
                    .Where(x =>
                        x.Enabled && !string.IsNullOrWhiteSpace(x.Url) && !string.IsNullOrWhiteSpace(x.ConfigId)
                    )
                    .Select(x => ToDestination(x))
                    .ToListAsync(cancellationToken)
            );
        }

        await Parallel.ForEachAsync(destinations, cancellationToken, CheckDestinationAsync);
    }

    private async ValueTask CheckDestinationAsync(NotificationDestination destination, CancellationToken ct)
    {
        var status = TestConnectionStatus.ConnectionFailed;
        int? httpStatus = null;
        try
        {
            using var request = CreateDestinationRequest(destination, HttpMethod.Head);
            using var client = _httpClientFactory.CreateClient(HttpClientModule.NotificationClientName);
            client.Timeout = TimeSpan.FromSeconds(10);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            httpStatus = (int)response.StatusCode;
            status = response.StatusCode switch
            {
                >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices => TestConnectionStatus.Success,
                // POST-only receivers cannot confirm delivery through a HEAD request.
                HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => TestConnectionStatus.Unknown,
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => TestConnectionStatus.InvalidApiKey,
                _ => TestConnectionStatus.ConnectionFailed,
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
            when (ex
                    is HttpRequestException
                        or OperationCanceledException
                        or FormatException
                        or InvalidOperationException
                        or ArgumentException
            )
        {
            _log.Here()
                .Warning(
                    "Startup check for notification destination {DestinationId} failed: {ErrorType}",
                    destination.Id,
                    ex.GetType().Name
                );
        }

        _startupChecks[destination] = new TestConnectionResult
        {
            Status = status,
            HttpStatusCode = httpStatus,
            TestedAt = _clock.GetUtcNow().UtcDateTime,
        };
    }

    private static NotificationDestination ToDestination(AppriseIntegration x) =>
        new(x.Id, NotificationTransport.Apprise, x.Url, x.HeaderName, x.HeaderValue, x.ConfigId, x.Tag);

    private static NotificationDestination ToDestination(WebhookIntegration x) =>
        new(x.Id, NotificationTransport.Webhook, x.Url, x.HeaderName, x.HeaderValue, null, null);
}
