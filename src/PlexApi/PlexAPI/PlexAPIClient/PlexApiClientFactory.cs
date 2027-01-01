using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Flurl;
using OpenPlexApi.Client;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class PlexApiClientFactory : IPlexApiClientFactory
{
    private static readonly Uri _plexTvBaseUri = new("https://plex.tv/api/v2");
    private static readonly JsonSerializerOptionsProvider _jsonOptions = CreateJsonOptions();

    private static JsonSerializerOptionsProvider CreateJsonOptions()
    {
        var options = HostConfiguration.CreateDefaultJsonSerializerOptions();
        options.Converters.Insert(
            0,
            new PlexCreditsMarkerPreferenceConverter<ListedMetadata, ListedMetadataJsonConverter>()
        );
        options.Converters.Insert(
            0,
            new PlexCreditsMarkerPreferenceConverter<DetailMetadata, DetailMetadataJsonConverter>()
        );
        options.Converters.Insert(
            0,
            new PlexCreditsMarkerPreferenceConverter<BrowseMetadata, BrowseMetadataJsonConverter>()
        );
        options.Converters.Insert(0, new PlexCreditsMarkerPreferenceConverter<Metadata, MetadataJsonConverter>());
        options.Converters.Insert(
            0,
            new PlexCreditsMarkerPreferenceConverter<SectionLeafMetadata, SectionLeafMetadataJsonConverter>()
        );
        options.Converters.Insert(
            0,
            new PlexDecisionModelConverter<DecisionMetadata, DecisionMetadataJsonConverter>(
                int32Properties:
                [
                    "absoluteIndex",
                    "childCount",
                    "distance",
                    "duration",
                    "index",
                    "lastRatedAt",
                    "leafCount",
                    "parentIndex",
                    "playlistItemID",
                    "ratingCount",
                    "viewCount",
                    "viewedLeafCount",
                    "viewOffset",
                    "year",
                    "skipCount",
                    "musicAnalysisVersion",
                ],
                int64Properties: ["addedAt", "updatedAt"],
                floatProperties: ["audienceRating", "userRating", "rating"],
                normalizeCreditsMarkerPreference: true
            )
        );
        options.Converters.Insert(
            0,
            new PlexDecisionModelConverter<DecisionMedia, DecisionMediaJsonConverter>(
                int32Properties: ["audioChannels", "bitrate", "duration", "height", "width"],
                int64Properties: ["id"],
                floatProperties: ["aspectRatio"]
            )
        );
        options.Converters.Insert(
            0,
            new PlexDecisionModelConverter<DecisionPart, DecisionPartJsonConverter>(
                int32Properties: ["duration", "packetLength", "syncItemId", "deepAnalysisVersion"],
                int64Properties: ["id", "size"],
                floatProperties: []
            )
        );
        options.Converters.Insert(
            0,
            new PlexDecisionModelConverter<DecisionStream, DecisionStreamJsonConverter>(
                int32Properties:
                [
                    "id",
                    "bitDepth",
                    "bitrate",
                    "channels",
                    "codedHeight",
                    "codedWidth",
                    "DOVIBLCompatID",
                    "DOVILevel",
                    "DOVIProfile",
                    "height",
                    "index",
                    "level",
                    "refFrames",
                    "samplingRate",
                    "streamType",
                    "width",
                ],
                int64Properties: [],
                floatProperties: ["frameRate"]
            )
        );
        options.Converters.Insert(0, new PlexServerResourcesConverter());
        options.Converters.Insert(0, new PlexUserProfileConverter());
        return new JsonSerializerOptionsProvider(options);
    }

    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IHttpClientFactory _httpClientFactory;

    public PlexApiClientFactory(IReaparrDbContextFactory dbContextFactory, IHttpClientFactory httpClientFactory)
    {
        _dbContextFactory = dbContextFactory;
        _httpClientFactory = httpClientFactory;
    }

    public IPlexClient CreateClient(string authToken, PlexApiClientOptions options) =>
        CreateClientCore(authToken, options.ClientId, options, defaultBaseAddress: null);

    public IPlexClient CreateClient(PlexApiClientOptions options) =>
        CreateClientCore(null, options.ClientId, options, defaultBaseAddress: null);

    public IPlexClient CreateTvClient(
        string authToken = "",
        string? clientId = null,
        PlexApiClientOptions? options = null
    )
    {
        var effectiveToken = string.IsNullOrEmpty(authToken) ? null : authToken;
        var effectiveClientId = string.IsNullOrEmpty(clientId) ? options?.ClientId : clientId;
        return CreateClientCore(effectiveToken, effectiveClientId, options, defaultBaseAddress: _plexTvBaseUri);
    }

    public Task<Result<IPlexClient>> CreateClientAsync(
        int plexServerId,
        int timeout = 10,
        int retryCount = 1,
        Action<HttpRequestRetryProgress>? retryProgressAction = null,
        CancellationToken cancellationToken = default
    ) =>
        CreateClientAsync(
            plexServerId,
            new PlexApiClientOptions
            {
                Timeout = timeout,
                RetryCount = retryCount,
                RetryProgressAction = retryProgressAction,
            },
            cancellationToken
        );

    public async Task<Result<IPlexClient>> CreateClientAsync(
        int plexServerId,
        PlexApiClientOptions options,
        CancellationToken cancellationToken = default
    )
    {
        using var dbContext = await _dbContextFactory.CreateAsync();
        var token = options.PlexLibraryId is { } libraryId
            ? await dbContext.GetPlexLibraryTokenAsync(plexServerId, libraryId, cancellationToken)
            : await dbContext.GetPlexServerTokenAsync(plexServerId, cancellationToken);
        if (token.IsCancelledOrFailed)
            return token.ToResult().LogIfFailed();

        var connection = await dbContext.ChoosePlexServerConnection(plexServerId, cancellationToken);
        if (connection.IsCancelledOrFailed)
            return connection.ToResult().LogIfFailed();

        var effectiveOptions = options with
        {
            ConnectionUrl = connection.Value.Url,
            ClientId =
                options.PlexLibraryId.HasValue || string.IsNullOrEmpty(options.ClientId)
                    ? token.Value.ClientId
                    : options.ClientId,
        };
        return Result.Ok(CreateClient(token.Value.AuthToken, effectiveOptions));
    }

    private IPlexClient CreateClientCore(
        string? authToken,
        string? clientId,
        PlexApiClientOptions? options,
        Uri? defaultBaseAddress
    )
    {
        var httpClient = _httpClientFactory.CreateClient();
        if (!string.IsNullOrEmpty(options?.ConnectionUrl))
            httpClient.BaseAddress = new Uri(options.ConnectionUrl);
        else if (defaultBaseAddress is not null)
            httpClient.BaseAddress = defaultBaseAddress;

        var attemptTimeout = TimeSpan.FromSeconds(Math.Max(options?.Timeout ?? 15, 1));
        httpClient.Timeout = Timeout.InfiniteTimeSpan;
        httpClient.DefaultRequestHeaders.Accept.Add(ContentType.ApplicationJsonHeaderValue);

        var allowedQuery = options?.AdditionalQuery?.Where(static pair => !IsProtectedQueryKey(pair.Key)).ToList();
        var retryCount = options?.RetryCount;
        var retryProgressAction = options?.RetryProgressAction;
        var onTimeoutRetry = options?.OnTimeoutRetry;

        Action<HttpRequestMessage> configureRequest = request =>
        {
            request.SetBufferJsonResponse();
            request.SetPlexAttemptTimeout(attemptTimeout);
            if (retryCount.HasValue)
                request.SetRetryCount(retryCount.Value);

            if (retryProgressAction is not null)
                request.SetRetryProgressCallback(retryProgressAction);
            if (onTimeoutRetry is not null)
                request.SetTimeoutRetryCallback(onTimeoutRetry);

            if (allowedQuery is { Count: > 0 } && request.RequestUri is { } uri)
            {
                var url = new Url(uri);
                var overrideKeys = new HashSet<string>(
                    allowedQuery.Select(static p => p.Key),
                    StringComparer.OrdinalIgnoreCase
                );
                foreach (
                    var existing in url
                        .QueryParams.Where(p => overrideKeys.Contains(p.Name))
                        .Select(p => p.Name)
                        .Distinct()
                        .ToList()
                )
                    url.RemoveQueryParam(existing);

                foreach (var (key, value) in allowedQuery)
                    url.AppendQueryParam(key, value);

                request.RequestUri = url.ToUri();
            }
        };

        var effectiveClientId = string.IsNullOrEmpty(clientId) ? null : clientId;
        return new PlexClient(httpClient, authToken, effectiveClientId, configureRequest, _jsonOptions);
    }

    private static bool TryNormalizeCreditsMarkerPreference(JsonObject metadata)
    {
        const string property = "enableCreditsMarkerGeneration";
        if (metadata[property] is not JsonValue flag)
            return false;

        switch (flag.ToString())
        {
            case "false":
            case "0":
                metadata[property] = false;
                return true;
            case "true":
            case "1":
                metadata[property] = true;
                return true;
            case "-1":
                metadata.Remove(property);
                return true;
            default:
                return false;
        }
    }

    // Some Plex servers encode enableCreditsMarkerGeneration as a tri-state numeric/string preference (-1/0/1).
    private sealed class PlexCreditsMarkerPreferenceConverter<T, TInner> : JsonConverter<T>
        where TInner : JsonConverter<T>, new()
    {
        private readonly TInner _inner = new();

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var item = reader;
            try
            {
                return _inner.Read(ref reader, typeToConvert, options)!;
            }
            catch (InvalidOperationException) when (reader.TokenType is JsonTokenType.String or JsonTokenType.Number)
            {
                if (
                    JsonNode.Parse(ref item) is not JsonObject metadata
                    || !TryNormalizeCreditsMarkerPreference(metadata)
                )
                    throw;

                var normalized = new Utf8JsonReader(JsonSerializer.SerializeToUtf8Bytes(metadata));
                normalized.Read();
                reader = item;
                return _inner.Read(ref normalized, typeToConvert, options)!;
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            _inner.Write(writer, value, options);
    }

    // Plex transcode decision payloads frequently serialize numeric attributes (e.g. aspectRatio, id, addedAt) as quoted strings.
    private sealed class PlexDecisionModelConverter<T, TInner> : JsonConverter<T>
        where TInner : JsonConverter<T>, new()
    {
        private readonly TInner _inner = new();
        private readonly string[] _int32Properties;
        private readonly string[] _int64Properties;
        private readonly string[] _floatProperties;
        private readonly bool _normalizeCreditsMarkerPreference;

        public PlexDecisionModelConverter(
            string[] int32Properties,
            string[] int64Properties,
            string[] floatProperties,
            bool normalizeCreditsMarkerPreference = false
        )
        {
            _int32Properties = int32Properties;
            _int64Properties = int64Properties;
            _floatProperties = floatProperties;
            _normalizeCreditsMarkerPreference = normalizeCreditsMarkerPreference;
        }

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var item = reader;
            try
            {
                return _inner.Read(ref reader, typeToConvert, options)!;
            }
            catch (InvalidOperationException) when (reader.TokenType is JsonTokenType.String or JsonTokenType.Number)
            {
                if (JsonNode.Parse(ref item) is not JsonObject obj)
                    throw;

                var changed = _normalizeCreditsMarkerPreference && TryNormalizeCreditsMarkerPreference(obj);

                foreach (var property in _int32Properties)
                {
                    if (
                        obj[property] is JsonValue value
                        && value.TryGetValue<string>(out var raw)
                        && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    )
                    {
                        obj[property] = parsed;
                        changed = true;
                    }
                }

                foreach (var property in _int64Properties)
                {
                    if (
                        obj[property] is JsonValue value
                        && value.TryGetValue<string>(out var raw)
                        && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    )
                    {
                        obj[property] = parsed;
                        changed = true;
                    }
                }

                foreach (var property in _floatProperties)
                {
                    if (
                        obj[property] is JsonValue value
                        && value.TryGetValue<string>(out var raw)
                        && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                        && double.IsFinite(parsed)
                    )
                    {
                        obj[property] = parsed;
                        changed = true;
                    }
                }

                if (!changed)
                    throw;

                var normalized = new Utf8JsonReader(JsonSerializer.SerializeToUtf8Bytes(obj));
                normalized.Read();
                reader = item;
                return _inner.Read(ref normalized, typeToConvert, options)!;
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            _inner.Write(writer, value, options);
    }

    private sealed class PlexUserProfileConverter : JsonConverter<UserProfile>
    {
        private readonly UserProfileJsonConverter _inner = new();

        public override UserProfile Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var profile = reader;
            try
            {
                return _inner.Read(ref reader, typeToConvert, options);
            }
            catch (JsonException) when (reader.TokenType == JsonTokenType.String)
            {
                // Plex.tv can send a single review language instead of the SDK's list.
                if (
                    JsonNode.Parse(ref profile) is not JsonObject obj
                    || obj["mediaReviewsLanguages"] is not JsonValue value
                    || !value.TryGetValue<string>(out var language)
                )
                    throw;

                obj["mediaReviewsLanguages"] = new JsonArray(language);
                var normalized = new Utf8JsonReader(JsonSerializer.SerializeToUtf8Bytes(obj));
                normalized.Read();
                reader = profile;
                return _inner.Read(ref normalized, typeToConvert, options);
            }
        }

        public override void Write(Utf8JsonWriter writer, UserProfile value, JsonSerializerOptions options) =>
            _inner.Write(writer, value, options);
    }

    // Plex.tv also lists players, which may omit fields required by the generated server model.
    private sealed class PlexServerResourcesConverter : JsonConverter<List<PlexDevice>>
    {
        public override List<PlexDevice> Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException("Expected a Plex resource list.");

            var servers = new List<PlexDevice>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (
                    JsonNode.Parse(ref reader) is not JsonObject device
                    || device["provides"] is not JsonValue provides
                    || !provides.TryGetValue<string>(out var capabilities)
                )
                    throw new JsonException("Missing Plex resource capabilities.");

                if (!capabilities.Split(',').Contains("server"))
                    continue;

                if (
                    device["clientIdentifier"] is not JsonValue id
                    || !id.TryGetValue<string>(out var identifier)
                    || string.IsNullOrWhiteSpace(identifier)
                )
                    throw new JsonException("Missing Plex server identifier.");

                // A tokenless share is still present. Do not revoke it or invent new credentials.
                device["accessToken"] ??= string.Empty;
                device.TryAdd("ownerId", null);
                device.TryAdd("sourceTitle", null);
                servers.Add(device.Deserialize<PlexDevice>(options) ?? throw new JsonException("Invalid Plex server."));
            }
            return servers;
        }

        public override void Write(Utf8JsonWriter writer, List<PlexDevice> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, (IEnumerable<PlexDevice>)value, options);
    }

    private static bool IsProtectedQueryKey(string key) =>
        key.Equals("X-Plex-Token", StringComparison.OrdinalIgnoreCase)
        || key.Equals("token", StringComparison.OrdinalIgnoreCase)
        || key.Equals("authToken", StringComparison.OrdinalIgnoreCase)
        || key.Equals("X-Plex-Container-Start", StringComparison.OrdinalIgnoreCase)
        || key.Equals("X-Plex-Container-Size", StringComparison.OrdinalIgnoreCase);
}
