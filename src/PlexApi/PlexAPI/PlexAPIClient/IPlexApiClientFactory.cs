using Reaparr.PlexSdkPilot.Client;

namespace Reaparr.PlexApi;

/// <summary>
/// Creates configured clients for communicating with Plex Media Servers and Plex.tv.
/// </summary>
public interface IPlexApiClientFactory
{
    /// <summary>
    /// Creates a Plex API client authenticated with the supplied token.
    /// </summary>
    IPlexClient CreateClient(string authToken, PlexApiClientOptions options);

    /// <summary>
    /// Creates a Plex API client without an authentication token.
    /// </summary>
    IPlexClient CreateClient(PlexApiClientOptions options);

    /// <summary>
    /// Creates a Plex API client for Plex.tv cloud operations.
    /// </summary>
    IPlexClient CreateTvClient(string authToken = "", string? clientId = null, PlexApiClientOptions? options = null);

    /// <summary>
    /// Creates a Plex API client authenticated with the token stored for the specified server.
    /// </summary>
    Task<Result<IPlexClient>> CreateClientAsync(
        int plexServerId,
        int timeout = 10,
        int retryCount = 1,
        Action<HttpRequestRetryProgress>? retryProgressAction = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Creates a Plex API client authenticated with the token stored for the specified server using explicit options.
    /// </summary>
    Task<Result<IPlexClient>> CreateClientAsync(
        int plexServerId,
        PlexApiClientOptions options,
        CancellationToken cancellationToken = default
    );
}
