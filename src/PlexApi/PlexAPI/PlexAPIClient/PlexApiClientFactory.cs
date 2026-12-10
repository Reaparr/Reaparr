using Flurl;
using OpenPlexApi.Client;

namespace Reaparr.PlexApi;

public class PlexApiClientFactory : IPlexApiClientFactory
{
    private static readonly Uri _plexTvBaseUri = new("https://plex.tv/api/v2");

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
        var token = await dbContext.GetPlexServerTokenAsync(plexServerId, cancellationToken);
        if (token.IsCancelledOrFailed)
            return token.ToResult().LogIfFailed();

        var connection = await dbContext.ChoosePlexServerConnection(plexServerId, cancellationToken);
        if (connection.IsCancelledOrFailed)
            return connection.ToResult().LogIfFailed();

        var effectiveOptions = options with
        {
            ConnectionUrl = connection.Value.Url,
            ClientId = string.IsNullOrEmpty(options.ClientId) ? token.Value.ClientId : options.ClientId,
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

        httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(options?.Timeout ?? 15, 1));
        httpClient.DefaultRequestHeaders.Accept.Add(ContentType.ApplicationJsonHeaderValue);

        var allowedQuery = options?.AdditionalQuery?.Where(static pair => !IsProtectedQueryKey(pair.Key)).ToList();
        var retryCount = options?.RetryCount;
        var retryProgressAction = options?.RetryProgressAction;

        Action<HttpRequestMessage>? configureRequest =
            retryCount.HasValue || retryProgressAction is not null || allowedQuery is { Count: > 0 }
                ? request =>
                {
                    if (retryCount.HasValue)
                        request.SetRetryCount(retryCount.Value);

                    if (retryProgressAction is not null)
                        request.SetRetryProgressCallback(retryProgressAction);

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
                }
                : null;

        var effectiveClientId = string.IsNullOrEmpty(clientId) ? null : clientId;
        return new PlexClient(httpClient, authToken, effectiveClientId, configureRequest);
    }

    private static bool IsProtectedQueryKey(string key) =>
        key.Equals("X-Plex-Token", StringComparison.OrdinalIgnoreCase)
        || key.Equals("token", StringComparison.OrdinalIgnoreCase)
        || key.Equals("authToken", StringComparison.OrdinalIgnoreCase)
        || key.Equals("X-Plex-Container-Start", StringComparison.OrdinalIgnoreCase)
        || key.Equals("X-Plex-Container-Size", StringComparison.OrdinalIgnoreCase);
}
