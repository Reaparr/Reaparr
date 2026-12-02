namespace Reaparr.PlexApi.Contracts;

/// <summary>
/// Retrieves the accessible <see cref="PlexServer">PlexServers</see> by this <see cref="PlexAccount"/> with the <see cref="PlexServerConnection">PlexServerConnections</see> from the Plex API.
/// </summary>
/// <param name="PlexAccountId"> The <see cref="PlexAccount"/> to use.</param>
/// <returns>Accessible servers with their access tokens, plus paired-discovery evidence for access history.</returns>
public record GetAccessiblePlexServersCommand(int PlexAccountId) : ICommand<Result<PlexServerDiscoveryResult>>;
