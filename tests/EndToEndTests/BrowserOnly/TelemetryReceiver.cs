using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reaparr.EndToEndTests;

internal sealed class TelemetryReceiver
{
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _failure = NewSignal();
    private TaskCompletionSource _changed = NewSignal();
    private readonly ConcurrentQueue<Capture> _captures = new();
    private int _validatedRequests;

    private sealed record BatchEnvelope(JsonElement[]? Batch);
    internal sealed record Capture(string Event, Properties Properties);
    internal sealed record ExceptionInfo(string Type);
    internal sealed record PaintEvent([property: JsonPropertyName("$current_url")] JsonElement CurrentUrl, [property: JsonPropertyName("navigationURL")] JsonElement NavigationUrl);

    internal sealed class Properties
    {
        public required string Token { get; init; }
        [JsonPropertyName("distinct_id")] public string? DistinctId { get; init; }
        [JsonPropertyName("$session_id")] public string? SessionId { get; init; }
        [JsonPropertyName("$current_url")] public string? CurrentUrl { get; init; }
        [JsonPropertyName("$geoip_disable")] public bool? GeoipDisable { get; init; }
        [JsonPropertyName("release_channel")] public string? ReleaseChannel { get; init; }
        [JsonPropertyName("runtime_environment")] public string? RuntimeEnvironment { get; init; }
        public string? Platform { get; init; }
        [JsonPropertyName("$app_version")] public string? AppVersion { get; init; }
        [JsonPropertyName("build_date")] public string? BuildDate { get; init; }
        [JsonPropertyName("$event_type")] public string? EventType { get; init; }
        [JsonPropertyName("$elements_chain")] public JsonElement ElementsChain { get; init; }
        [JsonPropertyName("$elements")] public JsonElement[]? Elements { get; init; }
        [JsonPropertyName("$exception_list")] public ExceptionInfo[] Exceptions { get; init; } = [];
        [JsonPropertyName("$heatmap_data")] public Dictionary<string, JsonElement> HeatmapData { get; init; } = [];
        [JsonPropertyName("$web_vitals_FCP_value")] public double? FcpValue { get; init; }
        [JsonPropertyName("$web_vitals_FCP_event")] public PaintEvent? FcpEvent { get; init; }
        [JsonPropertyName("$snapshot_data")] public ReplayEvent[] SnapshotData { get; init; } = [];
        [JsonExtensionData] public Dictionary<string, JsonElement> Extra { get; init; } = [];
        [JsonIgnore] public JsonElement RawCapture { get; set; }

        public void ShouldExclude(string secret)
        {
            RawCapture.GetRawText().ShouldNotContain(secret);
            foreach (var replay in SnapshotData)
                foreach (var decoded in replay.Decoded) decoded.GetRawText().ShouldNotContain(secret);
        }
    }

    internal sealed record NodeAttributes([property: JsonPropertyName("data-cy")] string? TestId, [property: JsonPropertyName("_cssText")] string? CssText);
    internal sealed record ReplayNode(int Id, string? TagName, NodeAttributes? Attributes, ReplayNode[]? ChildNodes);
    private sealed record Addition(ReplayNode? Node);
    private sealed record NetworkPayload(JsonElement[]? Requests);
    private sealed record RequestInfo(string? Name);
    internal sealed record ReplayData(int? Source, int? Id, string? Text, ReplayNode? Node, JsonElement Adds,
        JsonElement Removes, JsonElement Texts, JsonElement Attributes, JsonElement Payload, JsonElement[]? Requests);

    internal sealed record ReplayEvent(int Type, string? Cv, JsonElement Data)
    {
        [JsonIgnore] public ReplayData? Details { get; private set; }
        [JsonIgnore] public List<JsonElement> Decoded { get; } = [];
        [JsonIgnore] public IEnumerable<ReplayNode> Nodes { get; private set; } = [];
        [JsonIgnore] public IEnumerable<(string? Name, JsonElement Raw)> Requests { get; private set; } = [];

        private JsonElement Expand(JsonElement value)
        {
            if (Cv != "2024-10" || value.ValueKind != JsonValueKind.String) return value;
            var decoded = Decode(Encoding.Latin1.GetBytes(value.GetString()!));
            Decoded.Add(decoded);
            return decoded;
        }

        public void ReadData()
        {
            var data = Type == 2 ? Expand(Data) : Data;
            if (data.ValueKind != JsonValueKind.Object) return;
            Details = data.Deserialize<ReplayData>(JsonSerializerOptions.Web)!;
            if (Details.Node is { } root) Nodes = Descendants(root);
            if (Type == 3 && Details.Source is 0 or 8)
            {
                var adds = Expand(Details.Adds);
                Expand(Details.Removes);
                if (Details.Source == 0)
                {
                    Expand(Details.Texts);
                    Expand(Details.Attributes);
                    if (adds.ValueKind == JsonValueKind.Array)
                        Nodes = adds.Deserialize<Addition[]>(JsonSerializerOptions.Web)!.Select(a => a.Node).OfType<ReplayNode>().SelectMany(Descendants);
                }
            }
            var requests = Details.Payload.ValueKind == JsonValueKind.Object
                ? Details.Payload.Deserialize<NetworkPayload>(JsonSerializerOptions.Web)?.Requests : Details.Requests;
            if (requests is not null)
                Requests = requests.Select(r => (r.Deserialize<RequestInfo>(JsonSerializerOptions.Web)!.Name, r)).ToArray();
        }

        private static IEnumerable<ReplayNode> Descendants(ReplayNode root)
        {
            if (root.TagName is not null) yield return root;
            if (root.ChildNodes is null) yield break;
            foreach (var child in root.ChildNodes)
                foreach (var node in Descendants(child)) yield return node;
        }
    }

    public IReadOnlyCollection<Capture> Captures => _captures.ToArray();
    public int ValidatedRequests => Volatile.Read(ref _validatedRequests);

    public void Fail(Exception error) => _failure.TrySetException(error);

    public void Check() { if (_failure.Task.IsFaulted) throw _failure.Task.Exception!.GetBaseException(); }

    private static JsonElement Decode(byte[] bytes)
    {
        if (bytes is [0x1f, 0x8b, ..])
        {
            using var input = new MemoryStream(bytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            return JsonSerializer.Deserialize<JsonElement>(gzip);
        }
        if (bytes is [(byte)'{', ..] or [(byte)'[', ..]) return JsonElement.Parse(bytes);
        var text = Encoding.UTF8.GetString(bytes);
        if (text.StartsWith("data=", StringComparison.Ordinal)) text = QueryHelpers.ParseQuery(text)["data"].ToString();
        if (text.StartsWith('{') || text.StartsWith('[')) return JsonElement.Parse(text);
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("Empty native capture payload.");
        var base64 = text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '=');
        return Decode(Convert.FromBase64String(base64));
    }

    public void Receive(byte[] bytes, string path, string token)
    {
        var body = Decode(bytes);
        IEnumerable<JsonElement> batch = body.ValueKind == JsonValueKind.Array
            ? body.EnumerateArray() : body.Deserialize<BatchEnvelope>(JsonSerializerOptions.Web)!.Batch ?? [body];
        foreach (var item in batch)
        {
            var capture = item.Deserialize<Capture>(JsonSerializerOptions.Web)!;
            capture.Properties.RawCapture = item;
            capture.Properties.Token.ShouldBe(token);
            if (capture.Event == "$pageview") path.ShouldBeOneOf("/e/submit/", "/e/submit-batch/");
            foreach (var replay in capture.Properties.SnapshotData) replay.ReadData();
            _captures.Enqueue(capture);
        }
        Interlocked.Increment(ref _validatedRequests);
        TaskCompletionSource changed;
        lock (_gate)
        {
            changed = _changed;
            _changed = NewSignal();
        }
        changed.TrySetResult();
    }

    public IEnumerable<Properties> Events(string name) => _captures.Where(c => c.Event == name).Select(c => c.Properties);
    public IEnumerable<ReplayEvent> Replay => Events("$snapshot").SelectMany(p => p.SnapshotData);

    public bool Masked(string field, string value)
    {
        var ids = Replay.SelectMany(e => e.Nodes).Where(n => n.TagName == "input" && n.Attributes?.TestId == field).Select(n => n.Id).ToHashSet();
        var mask = new string('*', value.Length);
        return Replay.Any(e => e.Type == 3 && e.Details is { Source: 5, Id: { } id } data && ids.Contains(id) && data.Text == mask);
    }

    public async Task WaitForAsync(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            Task changed;
            lock (_gate) changed = _changed.Task;
            Check();
            if (predicate()) return;
            try { await Task.WhenAny(changed, _failure.Task).WaitAsync(timeout.Token); }
            catch (OperationCanceledException ex) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException("Received: " + string.Join(", ", _captures.Select(c => c.Event)), ex);
            }
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
