using System.Threading.Channels;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Reaparr.Application;

public sealed partial class NotificationDispatcher : INotificationIntegration, IDisposable
{
    public static readonly HttpRequestOptionsKey<bool> NotificationRequest = new("Reaparr.ExternalNotification");

    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(1);

    private readonly Channel<Occurrence> _ingress = Channel.CreateBounded<Occurrence>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait }
    );

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _sendSlots = new(16, 16);
    private readonly Dictionary<Guid, Lane> _lanes = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationToken _stopToken;
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly TimeProvider _clock;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly InstanceMetadata _instance;
    private readonly ITelemetry _telemetry;
    private int _closed;
    private int _pending;

    public NotificationDispatcher(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        TimeProvider clock,
        IHttpClientFactory httpClientFactory,
        IAppBuildInfo appBuildInfo,
        IAppRuntimeInfo appRuntimeInfo,
        ITelemetry telemetry
    )
    {
        _telemetry = telemetry;
        _log = log.ForContext<NotificationDispatcher>();
        _dbContextFactory = dbContextFactory;
        _clock = clock;
        _httpClientFactory = httpClientFactory;
        _instance = new InstanceMetadata(
            Guid.Parse(appRuntimeInfo.AppRunId),
            appBuildInfo.Version,
            appBuildInfo.InformationalVersion,
            appBuildInfo.RuntimeMode,
            appBuildInfo.RuntimeIdentifier,
            appRuntimeInfo.DotnetEnvironment
        );
        _stopToken = _stopping.Token;
    }

    private sealed record InstanceMetadata(
        Guid InstanceRunId,
        string Version,
        string InformationalVersion,
        string RuntimeMode,
        string RuntimeIdentifier,
        string Environment
    );

    private string SerializeEnvelope(Guid eventId, NotificationEvent eventType, DateTime occurredAt, object data) =>
        JsonSerializer.Serialize(
            new
            {
                EventId = eventId,
                EventType = eventType,
                SchemaVersion = 1,
                OccurredAt = occurredAt,
                Instance = new
                {
                    _instance.InstanceRunId,
                    _instance.Version,
                    _instance.InformationalVersion,
                    _instance.RuntimeMode,
                    _instance.RuntimeIdentifier,
                    _instance.Environment,
                },
                Data = data,
            },
            DefaultJsonSerializerOptions.ConfigStandard
        );

    private bool TryPublish<T>(NotificationEvent eventType, T data, LogLevel? severity = null)
    {
        return _ingress.Writer.TryWrite(
            new Occurrence(Guid.NewGuid(), eventType, _clock.GetUtcNow().UtcDateTime, data!, severity)
        );
    }

    public Task<Result> SetupAsync(CancellationToken cancellationToken = default)
    {
        _ = Task.Run(RouteAsync, CancellationToken.None);
        return Task.FromResult(Result.Ok());
    }

    public Task<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        Close();
        return Task.FromResult(Result.Ok());
    }

    private void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        _ingress.Writer.TryComplete();
        _ = _stopping.CancelAsync();
        lock (_gate)
        {
            _lanes.Clear();
            _pending = 0;
        }
    }

    public void Dispose()
    {
        Close();
    }

    private async Task RouteAsync()
    {
        await foreach (var occurrence in _ingress.Reader.ReadAllAsync())
        {
            if (_stopToken.IsCancellationRequested)
                continue;

            var result = await Result.Try(
                async Task () =>
                {
                    var definition = NotificationEventDefinition.ByEvent[occurrence.EventType];
                    var destinations = await ResolveDestinationsAsync(occurrence.EventType);
                    var update = occurrence.Data as UpdateNotice;
                    if (update is not null)
                    {
                        var previous = _updateReceipts;
                        _updateReceipts = destinations.ToDictionary(
                            destination => destination,
                            destination => previous.GetValueOrDefault(destination) ?? new UpdateReceipt()
                        );
                    }
                    if (destinations.Count == 0)
                        return;

                    var json = SerializeEnvelope(
                        occurrence.EventId,
                        occurrence.EventType,
                        occurrence.OccurredAt,
                        update is null
                            ? occurrence.Data
                            : new
                            {
                                update.CurrentVersion,
                                update.AvailableVersion,
                                update.ReleaseUrls,
                            }
                    );
                    foreach (var destination in destinations)
                        Enqueue(
                            new SendWork(
                                destination,
                                occurrence.EventType,
                                occurrence.Severity ?? definition.Severity,
                                json,
                                update,
                                update is null ? null : _updateReceipts[destination]
                            )
                        );
                },
                static ex => new ExceptionalError(ex)
            );

            // Log only safe context; the exception can contain destination or payload details.
            if (
                result.IsFailed
                && result.Errors[0] is ExceptionalError error
                && !(error.Exception is OperationCanceledException && _stopToken.IsCancellationRequested)
            )
                _log.Here()
                    .Warning(
                        "Could not route notification {EventId} ({EventType}): {ErrorType}",
                        occurrence.EventId,
                        occurrence.EventType,
                        error.Exception.GetType().Name
                    );
        }
    }

    private async Task<List<NotificationDestination>> ResolveDestinationsAsync(NotificationEvent eventType)
    {
        using var db = await _dbContextFactory.CreateAsync();
        var webhooks = await db
            .WebhookNotificationIntegrations.Where(x => x.Enabled && !x.DisabledEvents.Contains(eventType))
            .Select(x => new NotificationDestination(
                x.Id,
                NotificationTransport.Webhook,
                x.Url,
                x.HeaderName,
                x.HeaderValue,
                null,
                null
            ))
            .ToListAsync(_stopToken);
        var apprise = await db
            .AppriseNotificationIntegrations.Where(x => x.Enabled && !x.DisabledEvents.Contains(eventType))
            .Select(x => new NotificationDestination(
                x.Id,
                NotificationTransport.Apprise,
                x.Url,
                x.HeaderName,
                x.HeaderValue,
                x.ConfigId,
                x.Tag
            ))
            .ToListAsync(_stopToken);
        webhooks.AddRange(apprise);
        return webhooks;
    }

    private async Task<bool> IsCurrentDestinationAsync(NotificationDestination destination, NotificationEvent eventType)
    {
        using var db = await _dbContextFactory.CreateAsync();
        if (destination.Transport == NotificationTransport.Webhook)
        {
            var current = await db.WebhookNotificationIntegrations.SingleOrDefaultAsync(
                x => x.Id == destination.Id,
                CancellationToken.None
            );
            return current is { Enabled: true }
                && !current.DisabledEvents.Contains(eventType)
                && current.Url == destination.Url
                && current.HeaderName == destination.HeaderName
                && current.HeaderValue == destination.HeaderValue;
        }

        var apprise = await db.AppriseNotificationIntegrations.SingleOrDefaultAsync(
            x => x.Id == destination.Id,
            CancellationToken.None
        );
        return apprise is { Enabled: true }
            && !apprise.DisabledEvents.Contains(eventType)
            && apprise.Url == destination.Url
            && apprise.HeaderName == destination.HeaderName
            && apprise.HeaderValue == destination.HeaderValue
            && apprise.ConfigId == destination.ConfigId
            && apprise.Tag == destination.Tag;
    }

    private void Enqueue(SendWork work)
    {
        lock (_gate)
        {
            if (_stopToken.IsCancellationRequested || _pending == 512)
                return;

            if (!_lanes.TryGetValue(work.Destination.Id, out var lane))
            {
                lane = new Lane();
                _lanes.Add(work.Destination.Id, lane);
                _ = Task.Run(() => RunLaneAsync(work.Destination.Id, lane), CancellationToken.None);
            }

            if (lane.Pending.Count == 32)
                return;

            lane.Pending.Enqueue(work);
            _pending++;
        }
    }

    private async Task RunLaneAsync(Guid id, Lane lane)
    {
        var lastOpportunity = (long?)null;
        while (!_stopToken.IsCancellationRequested)
        {
            if (lastOpportunity is { } last)
            {
                var delay = _interval - _clock.GetElapsedTime(last);
                if (delay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(delay, _clock, _stopToken);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }

            lock (_gate)
            {
                if (_closed != 0)
                    return;

                if (lane.Pending.Count == 0)
                {
                    _lanes.Remove(id);
                    return;
                }
            }

            try
            {
                await _sendSlots.WaitAsync(_stopToken);
            }
            catch (OperationCanceledException) when (_stopToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                SendWork work;
                lock (_gate)
                {
                    if (_closed != 0)
                        return;

                    work = lane.Pending.Dequeue();
                    _pending--;
                }

                var sending = false;
                try
                {
                    if (
                        work.Receipt?.Delivered is { } delivered
                        && work.Update is { } update
                        && delivered.CurrentVersion == update.CurrentVersion
                        && delivered.AvailableVersion == update.AvailableVersion
                    )
                        continue;

                    using var request = await PrepareAsync(work);
                    if (request is null || _stopToken.IsCancellationRequested)
                        continue;

                    using var client = _httpClientFactory.CreateClient(HttpClientModule.NotificationClientName);
                    lastOpportunity = _clock.GetTimestamp();
                    sending = true;
                    using var response = await client.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        _stopToken
                    );
                    sending = false;
                    _telemetry.NotificationDeliveryFinished(
                        work.Destination.Transport,
                        work.EventType,
                        (int)response.StatusCode
                    );
                    if (!response.IsSuccessStatusCode)
                        _log.Here()
                            .Verbose(
                                "Notification {EventType} delivery to {DestinationId} returned HTTP {StatusCode}",
                                work.EventType,
                                id,
                                (int)response.StatusCode
                            );
                    else if (work.Receipt is { } receipt)
                        receipt.Delivered = work.Update;
                }
                catch (OperationCanceledException) when (_stopToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    if (sending)
                        _telemetry.NotificationDeliveryFinished(work.Destination.Transport, work.EventType, null);
                    _log.Here()
                        .Verbose(
                            "Notification {EventType} delivery to {DestinationId} failed: {ErrorType}",
                            work.EventType,
                            id,
                            exception.GetType().Name
                        );
                }
            }
            finally
            {
                _sendSlots.Release();
            }
        }
    }

    private async Task<HttpRequestMessage?> PrepareAsync(SendWork work)
    {
        var destination = work.Destination;
        if (!await IsCurrentDestinationAsync(destination, work.EventType))
            return null;
        return CreateRequest(destination, work.EventType, work.Severity, work.Json);
    }

    private static HttpRequestMessage CreateDestinationRequest(NotificationDestination destination, HttpMethod method)
    {
        var uri =
            destination.Transport == NotificationTransport.Apprise
                ? $"{destination.Url.TrimEnd('/')}/notify/{Uri.EscapeDataString(destination.ConfigId!)}"
                : destination.Url;
        var request = new HttpRequestMessage(method, uri);
        request.Options.Set(NotificationRequest, true);
        if (destination.HeaderName is { Length: > 0 } header && destination.HeaderValue is { Length: > 0 } headerValue)
            request.Headers.Add(header, headerValue);
        return request;
    }

    private static HttpRequestMessage CreateRequest(
        NotificationDestination destination,
        NotificationEvent eventType,
        LogLevel severity,
        string json
    )
    {
        var request = CreateDestinationRequest(destination, HttpMethod.Post);
        if (destination.Transport == NotificationTransport.Apprise)
        {
            var definition = NotificationEventDefinition.ByEvent[eventType];
            var type = severity switch
            {
                LogLevel.Error or LogLevel.Critical => "failure",
                LogLevel.Warning => "warning",
                _ => definition.IsSuccess ? "success" : "info",
            };
            json = JsonSerializer.Serialize(
                new
                {
                    definition.Title,
                    Body = json,
                    Type = type,
                    Format = "text",
                    destination.Tag,
                },
                DefaultJsonSerializerOptions.ConfigStandard
            );
        }
        // Apprise API expects a length-delimited JSON request body.
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        return request;
    }

    private sealed record Occurrence(
        Guid EventId,
        NotificationEvent EventType,
        DateTime OccurredAt,
        object Data,
        LogLevel? Severity
    );

    private readonly record struct SendWork(
        NotificationDestination Destination,
        NotificationEvent EventType,
        LogLevel Severity,
        string Json,
        UpdateNotice? Update,
        UpdateReceipt? Receipt
    );

    private sealed record NotificationDestination(
        Guid Id,
        NotificationTransport Transport,
        string Url,
        string? HeaderName,
        string? HeaderValue,
        string? ConfigId,
        string? Tag
    );

    private sealed class Lane
    {
        public Queue<SendWork> Pending { get; } = new();
    }
}
