using System.Net;
using System.Text;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public sealed class GetPlexServerLocationCommandHandlerUnitTests : BaseUnitTest<GetPlexServerLocationCommandHandler>
{
    [Test]
    [Arguments("127.0.0.1", false)]
    [Arguments("192.168.10.1", false)]
    [Arguments("100.64.0.1", false)]
    [Arguments("::ffff:10.0.0.1", false)]
    [Arguments("fd00::1", false)]
    [Arguments("2001:db8::1", false)]
    [Arguments("100.127.255.255", false)]
    [Arguments("172.31.255.255", false)]
    [Arguments("224.0.0.1", false)]
    [Arguments("2001:1ff::1", false)]
    [Arguments("3fff:fff::1", false)]
    [Arguments("2606:4700:4700::1111%3", false)]
    [Arguments("invalid", false)]
    [Arguments("192.168.10.1", true)]
    public async Task ShouldSkipGeoIp_WhenAddressIsNotPublic(string address, bool relay)
    {
        await SetupDatabase(48340, config => config.PlexServerCount = 1);
        var db = IDbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            x => x.SetProperty(s => s.PublicAddress, address).SetProperty(s => s.Relay, relay),
            CancellationToken
        );
        var factory = new Mock<IPlexApiClientFactory>(MockBehavior.Strict);
        var handler = new GetPlexServerLocationCommandHandler(db, factory.Object);

        var result = await handler.ExecuteAsync(new GetPlexServerLocationCommand(1), CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.CountryCode.ShouldBeNull();
        factory.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("US", "Portland", "UTC", "45.5152,-122.6784", "America/Los_Angeles")]
    [Arguments("US", "Portland", "Etc/UTC", "43.6591, -70.2568", "America/New_York")]
    [Arguments("US", "Los Angeles", "Invalid/Zone", "91,181", "America/Los_Angeles")]
    [Arguments("US", "Portland", "UTC", "", "America/New_York")]
    [Arguments("NL", "Rotterdam", "UTC", "0,0", "Europe/Amsterdam")]
    [Arguments("US", "Portland", "America/Los_Angeles", "43.6591,-70.2568", "America/Los_Angeles")]
    [Arguments("ZZ", "", "", "invalid", "UTC")]
    public async Task ShouldResolveBestAvailableZone(
        string code,
        string city,
        string zone,
        string coordinates,
        string expected
    )
    {
        await SetupDatabase(48342, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var db = IDbContext;
        await db.PlexServers.ExecuteUpdateAsync(x => x.SetProperty(s => s.PublicAddress, "8.8.8.8"), CancellationToken);
        await db.PlexAccounts.ExecuteUpdateAsync(
            x =>
                x.SetProperty(a => a.IsValidated, true)
                    .SetProperty(a => a.IsEnabled, true)
                    .SetProperty(a => a.AuthenticationToken, "account-token")
                    .SetProperty(a => a.CustomAuthenticationToken, "account-token"),
            CancellationToken
        );
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(
            (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            $$"""{"code":"{{code}}","city":"{{city}}","time_zone":"{{zone}}","coordinates":"{{coordinates}}"}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                )
        );
        var handler = new GetPlexServerLocationCommandHandler(db, factory);
        var result = await handler.ExecuteAsync(new GetPlexServerLocationCommand(1), CancellationToken);
        result.Value.ShouldBe(new PlexServerLocationDTO(code, city, expected));
    }

    [Test]
    [Arguments(false, "1.1.1.1")]
    [Arguments(true, "1.1.1.1")]
    [Arguments(true, "2606:4700:4700::1111")]
    public async Task ShouldPersistLookupKeyedToAddressAndReuseOnlyMatchingLookup_WhenIpChanges(
        bool relay,
        string newAddress
    )
    {
        await SetupDatabase(48341, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });
        var db = IDbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            x => x.SetProperty(s => s.PublicAddress, "8.8.8.8").SetProperty(s => s.Relay, relay),
            CancellationToken
        );
        await db.PlexAccounts.ExecuteUpdateAsync(
            x =>
                x.SetProperty(a => a.IsValidated, true)
                    .SetProperty(a => a.IsEnabled, true)
                    .SetProperty(a => a.AuthenticationToken, "account-token")
                    .SetProperty(a => a.CustomAuthenticationToken, "account-token"),
            CancellationToken
        );
        using var fixture = new PlexApiHttpClientFixture(Log);
        var addresses = new List<string>();
        var factory = fixture.CreateFactory(
            (request, _) =>
            {
                request.RequestUri!.GetLeftPart(UriPartial.Path).ShouldBe("https://plex.tv/api/v2/geoip");
                request.Headers.GetValues("X-Plex-Token").Single().ShouldBe("account-token");
                var ip = request.ParseQueryToDictionary()["ip_address"];
                addresses.Add(ip);
                var (code, city, zone) =
                    ip == "8.8.8.8"
                        ? ("US", "Portland", "America/Los_Angeles")
                        : ("NL", "Amsterdam", "Europe/Amsterdam");
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            $$"""{"code":"{{code}}","city":"{{city}}","time_zone":"{{zone}}"}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );
        var command = new GetPlexServerLocationCommand(1);

        var first = await new GetPlexServerLocationCommandHandler(db, factory).ExecuteAsync(command, CancellationToken);

        var persisted = await db
            .PlexServers.Select(x => new
            {
                x.LocationPublicAddress,
                x.LocationCountryCode,
                x.LocationCity,
                x.LocationTimeZone,
            })
            .SingleAsync(CancellationToken);
        persisted.LocationPublicAddress.ShouldBe("8.8.8.8");
        persisted.LocationCountryCode.ShouldBe("US");
        persisted.LocationCity.ShouldBe("Portland");
        persisted.LocationTimeZone.ShouldBe("America/Los_Angeles");

        // A fresh handler with no shared in-memory state reuses the persisted lookup for the same IP.
        var second = await new GetPlexServerLocationCommandHandler(db, factory).ExecuteAsync(
            command,
            CancellationToken
        );

        await db.PlexServers.ExecuteUpdateAsync(
            x => x.SetProperty(s => s.PublicAddress, newAddress),
            CancellationToken
        );
        var third = await new GetPlexServerLocationCommandHandler(db, factory).ExecuteAsync(command, CancellationToken);

        first.Value.ShouldBe(new PlexServerLocationDTO("US", "Portland", "America/Los_Angeles"));
        second.Value.ShouldBe(first.Value);
        third.Value.ShouldBe(new PlexServerLocationDTO("NL", "Amsterdam", "Europe/Amsterdam"));
        addresses.ShouldBe(["8.8.8.8", newAddress]);
    }
}
