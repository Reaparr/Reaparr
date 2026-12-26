using System.Globalization;
using System.Net;
using GeoTimeZone;
using Microsoft.EntityFrameworkCore;
using NodaTime.TimeZones;

namespace Reaparr.PlexApi;

/// <summary>
/// Estimates the server's location from the public address it advertises to Plex.
/// </summary>
/// <remarks>
/// The selected connection may point to a LAN address or a Plex relay rather than the server's public IP.
/// Reuse the saved location while that IP matches, even when the server is offline. If discovery changes
/// the address during a lookup, discard the response rather than saving it against the new address.
/// </remarks>
public sealed class GetPlexServerLocationCommandHandler
    : ICommandHandler<GetPlexServerLocationCommand, Result<PlexServerLocationDTO>>
{
    private static readonly PlexServerLocationDTO _unknown = new(null, null, null);
    private static readonly IPNetwork _globalUnicastV6 = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork[] _excludedNetworks =
    [
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/3"), // Multicast and reserved space
        IPNetwork.Parse("2001::/23"),
        IPNetwork.Parse("2001:db8::/32"),
        IPNetwork.Parse("2002::/16"),
        IPNetwork.Parse("3fff::/20"),
    ];

    private readonly IReaparrDbContext _db;
    private readonly IPlexApiClientFactory _factory;

    public GetPlexServerLocationCommandHandler(IReaparrDbContext db, IPlexApiClientFactory factory)
    {
        _db = db;
        _factory = factory;
    }

    public async Task<Result<PlexServerLocationDTO>> ExecuteAsync(
        GetPlexServerLocationCommand command,
        CancellationToken ct
    )
    {
        var server = await _db
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == command.PlexServerId)
            .Select(x => new
            {
                x.PublicAddress,
                x.LocationPublicAddress,
                x.LocationCountryCode,
                x.LocationCity,
                x.LocationTimeZone,
            })
            .SingleOrDefaultAsync(CancellationToken.None);
        if (server is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), command.PlexServerId).LogIfFailed();

        // The unqualified GeoIP operation returns the caller's location, not the server's.
        if (!IPAddress.TryParse(server.PublicAddress, out var address))
            return Result.Ok(_unknown);
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (!IsPublic(address))
            return Result.Ok(_unknown);

        var currentAddress = address.ToString();
        if (server.LocationPublicAddress == currentAddress)
            return Result.Ok(
                new PlexServerLocationDTO(server.LocationCountryCode, server.LocationCity, server.LocationTimeZone)
            );

        var account = await _db
            .PlexAccountServers.Where(x =>
                x.PlexServerId == command.PlexServerId && x.PlexAccount!.IsEnabled && x.PlexAccount.IsValidated
            )
            .OrderBy(x => x.PlexAccountId)
            .Select(x => x.PlexAccount)
            .FirstOrDefaultAsync(CancellationToken.None);
        if (account is null || string.IsNullOrEmpty(account.GetAuthToken))
            return Result.Ok(_unknown);

        using var client = _factory.CreateTvClient(account.GetAuthToken, account.ClientId);
        var result = await client
            .PlexTvV2General.GetGeoIPAsync(ipAddress: currentAddress, cancellationToken: ct)
            .ToResponse();
        if (result.IsCancelledOrFailed)
            return result.ToResult().LogIfFailed();

        var geo = result.Value;
        var timeZone = ResolveTimeZone(geo);
        var location = new PlexServerLocationDTO(geo.Code, geo.City, timeZone);

        var updated = await _db
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == command.PlexServerId && x.PublicAddress == server.PublicAddress)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.LocationPublicAddress, currentAddress)
                        .SetProperty(x => x.LocationCountryCode, geo.Code)
                        .SetProperty(x => x.LocationCity, geo.City)
                        .SetProperty(x => x.LocationTimeZone, timeZone),
                CancellationToken.None
            );

        return Result.Ok(updated == 1 ? location : _unknown);
    }

    /// <summary>
    /// Plex can report UTC as a placeholder even for cities in other zones. Prefer a recognized regional
    /// zone, then coordinates, a city match within the country, and finally the country's representative
    /// zone. Use UTC only when none of those identifies a zone.
    /// </summary>
    private static string ResolveTimeZone(OpenPlexApi.Model.GeoIPResponse geo)
    {
        var tzdb = TzdbDateTimeZoneSource.Default;
        var zone = geo.VarTimeZone?.Trim();
        if (
            zone is not null
            && tzdb.CanonicalIdMap.TryGetValue(zone, out var canonical)
            && canonical is not ("Etc/UTC" or "Etc/GMT" or "UTC")
        )
            return zone;

        if (
            geo.Coordinates?.Split(',') is [var lat, var lon]
            && double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
            && double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
            && latitude is >= -90 and <= 90
            && longitude is >= -180 and <= 180
            && (latitude != 0 || longitude != 0)
        )
            return TimeZoneLookup.GetTimeZone(latitude, longitude).Result;

        var country = geo.Code?.Trim().ToUpperInvariant();
        var city = geo.City?.Trim().Replace(' ', '_');
        string? representative = null;
        // Keep tzdb territory order rather than picking the alphabetically first zone.
        foreach (var location in tzdb.ZoneLocations!)
        {
            if (location.CountryCode != country)
                continue;
            representative ??= location.ZoneId;
            var id = location.ZoneId.AsSpan();
            if (id[(id.LastIndexOf('/') + 1)..].Equals(city, StringComparison.OrdinalIgnoreCase))
                return location.ZoneId;
        }

        return representative ?? "UTC";
    }

    private static bool IsPublic(IPAddress address)
    {
        if (
            address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            && (address.ScopeId != 0 || !_globalUnicastV6.Contains(address))
        )
            return false;

        foreach (var network in _excludedNetworks)
            if (network.Contains(address))
                return false;

        return true;
    }
}
