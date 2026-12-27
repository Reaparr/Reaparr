using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class GetAccessiblePlexServersCommandHandler
    : ICommandHandler<GetAccessiblePlexServersCommand, Result<PlexServerDiscoveryResult>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetAccessiblePlexServersCommandHandler(
        IReaparrDbContext dbContext,
        IPlexApiClientFactory plexApiClientFactory
    )
    {
        _dbContext = dbContext;
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<PlexServerDiscoveryResult>> ExecuteAsync(
        GetAccessiblePlexServersCommand command,
        CancellationToken ct
    )
    {
        var plexAccountId = command.PlexAccountId;
        var plexAccount = await _dbContext.PlexAccounts.GetAsync(plexAccountId, cancellationToken: ct);
        if (plexAccount is null)
        {
            return ResultExtensions.EntityNotFound(nameof(PlexAccount), plexAccountId);
        }

        var plexAccountToken = plexAccount.GetAuthToken;
        if (string.IsNullOrEmpty(plexAccountToken))
            return ResultExtensions.IsEmpty(nameof(plexAccountToken)).LogError();

        var clientId = plexAccount.ClientId;

        var plexDevicesResult = await GetDevices(plexAccountToken, clientId, ct);
        if (plexDevicesResult.IsCancelledOrFailed)
            return plexDevicesResult.ToResult();

        var plexServers = plexDevicesResult
            .Value.Devices.Where(x => x.Provides.Contains("server"))
            .Select(x => new PlexServerAccessDTO
            {
                AccessToken = new ServerAccessTokenDTO
                {
                    PlexAccountId = plexAccountId,
                    MachineIdentifier = x.ClientIdentifier,
                    AccessToken = x.AccessToken,
                    IsServerOwned = x.Owned,
                },
                PlexServer = new PlexServer
                {
                    Id = 0,
                    Name = x.Name,

                    // The servers have an OwnerId of 0 when it belongs to the PlexAccount that was used to request it.
                    OwnerId = x.OwnerId ?? plexAccount.PlexId,
                    PlexServerOwnerUsername = x.SourceTitle ?? plexAccount.Username,
                    Device = x.Device ?? string.Empty,
                    Platform = x.Platform ?? string.Empty,
                    PlatformVersion = x.PlatformVersion ?? string.Empty,
                    Product = x.Product,
                    ProductVersion = x.ProductVersion,
                    Provides = x.Provides,
                    CreatedAt = x.CreatedAt.UtcDateTime,
                    LastSeenAt = x.LastSeenAt.UtcDateTime,
                    MachineIdentifier = x.ClientIdentifier,
                    PublicAddress = x.PublicAddress,
                    PreferredConnectionId = 0,
                    IsEnabled = true,
                    IsDownloadsPausedByUser = false,
                    DeletionState = PlexServerDeletionState.Active,
                    OwnedOverride = null, // This is set by the user to override
                    Synced = x.Synced,
                    Relay = x.Relay,
                    Presence = x.Presence,
                    HttpsRequired = x.HttpsRequired,
                    PublicAddressMatches = x.PublicAddressMatches,
                    DnsRebindingProtection = x.DnsRebindingProtection ?? false,
                    NatLoopbackSupported = x.NatLoopbackSupported ?? false,
                    PlexAccountServers = [],
                    PlexLibraries = [],
                    ServerStatus = [],
                    PlexServerConnections =
                    [
                        .. x.Connections.Select(y => new PlexServerConnection
                        {
                            Id = 0,
                            Protocol = y.Protocol == PlexDeviceConnectionProtocol.Https ? "https" : "http",
                            Address = y.Address,
                            Port = y.Port,
                            Local = y.Local,
                            Relay = y.Relay,
                            IPv4 = y.Address.IsIpAddress() && !y.IPv6,
                            IPv6 = y.IPv6,
                            Url = y.Uri,
                            PlexServer = null,
                            PlexServerId = 0,
                            LatestConnectionStatus = null,
                            IsCustom = false,
                        }),
                    ],
                },
            })
            .ToList();

        return Result.Ok(new PlexServerDiscoveryResult(plexServers, plexDevicesResult.Value.ObservedServerIdentifiers));
    }

    private async Task<Result<PlexDevicesDiscovery>> GetDevices(
        string plexToken,
        string clientId,
        CancellationToken cancellationToken
    )
    {
        using var client = _plexApiClientFactory.CreateTvClient(plexToken, clientId);

        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetAccessiblePlexServersCommand));

        var result = await Task.WhenAll(
            client.PlexTvV2Plex.GetServerResourcesAsync(cancellationToken: cancellationToken).ToResponse(),
            client.PlexTvV2Plex.GetServerResourcesAsync(1, 1, 1, cancellationToken).ToResponse()
        );

        if (result.Any(x => x.IsCancelled))
            return ResultExtensions.TaskIsCancelled(nameof(GetAccessiblePlexServersCommand));

        if (result[0].IsFailed && result[1].IsFailed)
            return Result.Merge(result[0].ToResult(), result[1].ToResult());

        if (result[0].IsFailed || result[1].IsFailed)
        {
            var partialServers = (result[0].ValueOrDefault ?? result[1].ValueOrDefault ?? []).FindAll(x =>
                x.Provides.Contains("server") && !string.IsNullOrWhiteSpace(x.AccessToken)
            );
            DeduplicateConnections(partialServers);
            return Result.Ok(new PlexDevicesDiscovery(partialServers, null));
        }

        var deviceList1 = result[0].Value.FindAll(x => x.Provides.Contains("server"));
        var deviceList2 = result[1].Value.FindAll(x => x.Provides.Contains("server"));
        // A server listed by either resource view is not confirmed absent, even without an access token.
        var observed = deviceList1.Select(device => device.ClientIdentifier).ToHashSet();
        foreach (var expanded in deviceList2)
        {
            observed.Add(expanded.ClientIdentifier);
            var server = deviceList1.FirstOrDefault(x => x.ClientIdentifier == expanded.ClientIdentifier);
            if (server is null)
            {
                if (!string.IsNullOrWhiteSpace(expanded.AccessToken))
                    deviceList1.Add(expanded);
                continue;
            }

            if (string.IsNullOrWhiteSpace(server.AccessToken) && !string.IsNullOrWhiteSpace(expanded.AccessToken))
                server.AccessToken = expanded.AccessToken;
            server.DnsRebindingProtection ??= expanded.DnsRebindingProtection;
            server.NatLoopbackSupported ??= expanded.NatLoopbackSupported;
            server.Connections.AddRange(expanded.Connections);
        }

        deviceList1.RemoveAll(server => string.IsNullOrWhiteSpace(server.AccessToken));
        DeduplicateConnections(deviceList1);

        return Result.Ok(new PlexDevicesDiscovery(deviceList1, observed));
    }

    private static void DeduplicateConnections(List<PlexDevice> servers)
    {
        var uniqueConnections = new HashSet<string>();
        foreach (var server in servers)
        {
            // Different servers can advertise the same private address on separate networks.
            uniqueConnections.Clear();
            server.Connections.RemoveAll(connection => !uniqueConnections.Add(connection.Uri));
        }
    }

    private sealed record PlexDevicesDiscovery(
        List<PlexDevice> Devices,
        IReadOnlySet<string>? ObservedServerIdentifiers
    );
}
