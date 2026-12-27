using System.Net;
using System.Text;
using LukeHagar.PlexAPI.SDK.Models.Components;
using LukeHagar.PlexAPI.SDK.Models.Requests;
using Moq.Protected;
using Newtonsoft.Json;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class GetAccessiblePlexServersUnitTests : BaseUnitTest<GetAccessiblePlexServersCommandHandler>
{
    private PlexApiHttpClientFixture SetCallMock(
        PlexAccount account,
        GetServerResourcesResponse first,
        GetServerResourcesResponse expanded
    ) =>
        SetCallMock(
            account,
            ((HttpStatusCode)first.StatusCode, SerializeDevices(first)),
            ((HttpStatusCode)expanded.StatusCode, SerializeDevices(expanded))
        );

    private static string SerializeDevices(GetServerResourcesResponse response)
    {
        var devices = Newtonsoft.Json.Linq.JArray.Parse(
            JsonConvert.SerializeObject(response.PlexDevices ?? [], MockPlexApiJsonSerializer.Settings)
        );
        foreach (var device in devices.OfType<Newtonsoft.Json.Linq.JObject>())
        {
            device["ownerId"] ??= Newtonsoft.Json.Linq.JValue.CreateNull();
            device["sourceTitle"] ??= Newtonsoft.Json.Linq.JValue.CreateNull();
        }
        return devices.ToString(Formatting.None);
    }

    private PlexApiHttpClientFixture SetCallMock(
        PlexAccount account,
        (HttpStatusCode Status, string? Body) first,
        (HttpStatusCode Status, string? Body) expanded
    )
    {
        var transport = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        transport
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(
                (HttpRequestMessage request, CancellationToken _) =>
                {
                    request.Method.ShouldBe(HttpMethod.Get);
                    request.RequestUri!.GetLeftPart(UriPartial.Path).ShouldBe("https://plex.tv/api/v2/resources");
                    request.Headers.GetValues("X-Plex-Token").Single().ShouldBe(account.GetAuthToken);
                    request.Headers.GetValues("X-Plex-Client-Identifier").Single().ShouldBe(account.ClientId);
                    var query = request.ParseQueryToDictionary();
                    var extended = query.Count != 0;
                    if (extended)
                    {
                        query.Count.ShouldBe(3);
                        query["includeHttps"].ShouldBe("1");
                        query["includeRelay"].ShouldBe("1");
                        query["includeIPv6"].ShouldBe("1");
                    }
                    var source = extended ? expanded : first;
                    var response = new HttpResponseMessage(source.Status);
                    if (source.Body is not null)
                        response.Content = new StringContent(source.Body, Encoding.UTF8, "application/json");
                    return response;
                }
            );
        var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(transport.Object);
        Mock.Mock<IPlexApiClientFactory>()
            .Setup(x => x.CreateTvClient(account.GetAuthToken, account.ClientId, null))
            .Returns(
                (string token, string? cid, PlexApiClientOptions? options) =>
                    factory.CreateTvClient(token, cid, options)
            );
        return fixture;
    }

    [Test]
    [Arguments(null, "expanded")]
    [Arguments(" ", "expanded")]
    [Arguments("primary", "primary")]
    public async Task ShouldKeepUsableCredentials_WhenResourceViewsDiffer(string? primaryToken, string expected)
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var resources = Newtonsoft.Json.Linq.JArray.Parse(PlexApiWrapperTestData.Response1);
        var shared = resources.Single(x => (string?)x["clientIdentifier"] == "client-3-anon");
        shared["accessToken"] = primaryToken;
        var first = new Newtonsoft.Json.Linq.JArray(shared.DeepClone());
        shared["accessToken"] = "expanded";
        using var fixture = SetCallMock(
            account,
            (HttpStatusCode.OK, first.ToString(Formatting.None)),
            (HttpStatusCode.OK, resources.ToString(Formatting.None))
        );

        // Act
        var result = await Sut.ExecuteAsync(new GetAccessiblePlexServersCommand(account.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var servers = result.Value.Servers.ToDictionary(x => x.PlexServer.MachineIdentifier);
        servers["client-3-anon"].AccessToken.AccessToken.ShouldBe(expected);
        servers["client-1-anon"].AccessToken.AccessToken.ShouldBe("token-1-anon");
        result.Value.ObservedServerIdentifiers.ShouldNotBeNull().ShouldContain("client-1-anon");
    }

    [Test]
    public async Task ShouldKeepTokenlessSharesObserved_WhenResourcesAlsoContainSparsePlayers()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var resources = Newtonsoft.Json.Linq.JArray.Parse(PlexApiWrapperTestData.Response1);
        var shared = resources.Single(x => (string?)x["clientIdentifier"] == "client-3-anon");
        shared["accessToken"] = null;
        resources.Add(Newtonsoft.Json.Linq.JObject.Parse("""{"provides":"client,player"}"""));
        var body = resources.ToString(Formatting.None);
        using var fixture = SetCallMock(account, (HttpStatusCode.OK, body), (HttpStatusCode.OK, body));

        // Act
        var result = await Sut.ExecuteAsync(new GetAccessiblePlexServersCommand(account.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        result
            .Value.ObservedServerIdentifiers.ShouldNotBeNull()
            .Order()
            .ShouldBe(["client-1-anon", "client-2-anon", "client-3-anon", "client-4-anon"]);
        result.Value.Servers.Any(x => x.PlexServer.MachineIdentifier == "client-3-anon").ShouldBeFalse();
        result
            .Value.Servers.Single(x => x.PlexServer.MachineIdentifier == "client-1-anon")
            .AccessToken.AccessToken.ShouldBe("token-1-anon");
    }

    [Test]
    public async Task ShouldTolerateEmptyProvidesAndDeduplicatePartialViewConnections_WhenOneResourceViewFails()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var resources = Newtonsoft.Json.Linq.JArray.Parse(PlexApiWrapperTestData.Response1);
        var primary = resources.Single(x => (string?)x["clientIdentifier"] == "client-1-anon");
        var connections = (Newtonsoft.Json.Linq.JArray)primary["connections"]!;
        connections.Add(connections[0].DeepClone());
        resources.Single(x => (string?)x["clientIdentifier"] == "client-2-anon")["connections"] =
            new Newtonsoft.Json.Linq.JArray(connections[0].DeepClone(), connections[0].DeepClone());
        resources.Single(x => (string?)x["clientIdentifier"] == "client-3-anon")["accessToken"] = null;
        resources.Add(Newtonsoft.Json.Linq.JObject.Parse("""{"provides":""}"""));
        using var fixture = SetCallMock(
            account,
            (HttpStatusCode.OK, resources.ToString(Formatting.None)),
            (HttpStatusCode.ServiceUnavailable, "unavailable")
        );

        // Act
        var result = await Sut.ExecuteAsync(new GetAccessiblePlexServersCommand(account.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        result.Value.ObservedServerIdentifiers.ShouldBeNull();
        result
            .Value.Servers.Select(x => x.PlexServer.MachineIdentifier)
            .Order()
            .ShouldBe(["client-1-anon", "client-2-anon", "client-4-anon"]);
        var urls = result
            .Value.Servers.Single(x => x.PlexServer.MachineIdentifier == "client-1-anon")
            .PlexServer.PlexServerConnections.Select(x => x.Url)
            .ToList();
        urls.ShouldBe(["http://192.0.2.1:32400", "http://198.51.100.1:32400", "http://203.0.113.1:28535"]);
        result
            .Value.Servers.Single(x => x.PlexServer.MachineIdentifier == "client-2-anon")
            .PlexServer.PlexServerConnections.Single()
            .Url.ShouldBe("http://192.0.2.1:32400");
    }

    [Test]
    [Arguments("[{}]")]
    [Arguments("[{\"provides\":\"server\"}]")]
    [Arguments("[")]
    public async Task ShouldNotReportAuthoritativeAbsence_WhenOneResourceViewIsMalformed(string body)
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        using var fixture = SetCallMock(account, (HttpStatusCode.OK, body), (HttpStatusCode.OK, "[]"));

        // Act
        var result = await Sut.ExecuteAsync(new GetAccessiblePlexServersCommand(account.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Servers.ShouldBeEmpty();
        result.Value.ObservedServerIdentifiers.ShouldBeNull();
    }

    [Test]
    public async Task ShouldReturnEmptyResult_WhenPlexAccountHasAnEmptyAuthToken()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.AsTracking().FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();
        plexAccount.AuthenticationToken = string.Empty;
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenBothResponsesFail()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        const string body = """{"errors":[{"code":1001,"message":"Not authorized","status":401}]}""";
        using var fixture = SetCallMock(
            plexAccount,
            (HttpStatusCode.Unauthorized, body),
            (HttpStatusCode.Unauthorized, body)
        );

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
    }

    [Test]
    [Arguments(null, null, null, null, false, false)]
    [Arguments(null, false, true, true, true, false)]
    [Arguments(false, null, true, true, false, true)]
    [Arguments(true, true, null, null, true, true)]
    public async Task ShouldUseReportedNetworkFlags_WhenResourceViewsOmitFlags(
        bool? dns,
        bool? nat,
        bool? expandedDns,
        bool? expandedNat,
        bool expectedDns,
        bool expectedNat
    )
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var device = FakePlexApiData.GetServerResource(new Seed(939)).Generate();
        var response = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(940), [device]);
        var json = SerializeDevices(response);

        string ResourceView(bool? dnsFlag, bool? natFlag)
        {
            var devices = Newtonsoft.Json.Linq.JArray.Parse(json);
            var server = (Newtonsoft.Json.Linq.JObject)devices.Single();
            server.Remove("dnsRebindingProtection");
            server.Remove("natLoopbackSupported");
            if (dnsFlag.HasValue)
                server["dnsRebindingProtection"] = dnsFlag.Value;
            if (natFlag.HasValue)
                server["natLoopbackSupported"] = natFlag.Value;
            return devices.ToString(Formatting.None);
        }

        using var fixture = SetCallMock(
            account,
            (HttpStatusCode.OK, ResourceView(dns, nat)),
            (HttpStatusCode.OK, ResourceView(expandedDns, expandedNat))
        );

        // Act
        var result = await Sut.ExecuteAsync(new GetAccessiblePlexServersCommand(account.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        result.Value.ObservedServerIdentifiers.ShouldNotBeNull().Single().ShouldBe(device.ClientIdentifier);
        var server = result.Value.Servers.Single().PlexServer;
        server.MachineIdentifier.ShouldBe(device.ClientIdentifier);
        server.DnsRebindingProtection.ShouldBe(expectedDns);
        server.NatLoopbackSupported.ShouldBe(expectedNat);
    }

    [Test]
    public async Task ShouldKeepOneCopyPerServer_WhenMultipleServersHaveTheSameConnection()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        var serverCount = 5;
        var response1 = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(939), options: config =>
        {
            config.PlexServerAccessCount = serverCount;
        });

        var response2 = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(939), options: config =>
        {
            config.PlexServerAccessCount = serverCount;
            config.PlexServerAccessConnectionsIncludeHttps = true;
        });

        response1.PlexDevices.ShouldNotBeNull();

        var testConnection = response1.PlexDevices[0].Connections[0];

        testConnection.ShouldNotBeNull();
        foreach (var plexDevice in response1.PlexDevices)
        {
            plexDevice.Connections.Add(testConnection);
        }

        using var fixture = SetCallMock(plexAccount, response1, response2);

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Servers.Count.ShouldBe(serverCount);
        foreach (var server in result.Value.Servers)
        {
            var connections = server.PlexServer.PlexServerConnections;
            connections.Select(connection => connection.Url).ShouldBeUnique();
            connections.Count(connection => connection.Url == testConnection.Uri).ShouldBe(1);
        }
    }

    [Test]
    public async Task ShouldKeepEachServersHttpAndHttpsConnections_WhenMergingResourceViews()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        using var fixture = SetCallMock(
            plexAccount,
            (HttpStatusCode.OK, PlexApiWrapperTestData.Response1),
            (HttpStatusCode.OK, PlexApiWrapperTestData.Response2)
        );

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var server = result.Value.Servers.Single(x => x.PlexServer.MachineIdentifier == "client-1-anon");
        server.AccessToken.AccessToken.ShouldBe("token-1-anon");
        result
            .Value.Servers.OrderBy(x => x.PlexServer.MachineIdentifier)
            .Select(x => x.PlexServer.PlexServerConnections)
            .Select(connections => (connections.Count, connections.Count(x => x.IsHttps)))
            .ShouldBe([(6, 3), (4, 2), (2, 1), (4, 2)]);
        foreach (var entry in result.Value.Servers)
            entry.PlexServer.PlexServerConnections.Select(x => x.Url).ShouldBeUnique();
    }

    [Test]
    public async Task ShouldReturnServersFromSecondResponse_WhenFirstResponseFails()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        var serverCount = 2;

        var response1 = new GetServerResourcesResponse
        {
            PlexDevices = [],
            StatusCode = (int)HttpStatusCode.InternalServerError,
            RawResponse = FakePlexApiData.GetHttpResponseMessage<string?>(
                HttpStatusCode.InternalServerError,
                null,
                null
            ),
        };

        var response2 = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(939), options: config =>
        {
            config.PlexServerAccessCount = serverCount;
            config.PlexServerAccessConnectionsIncludeHttps = true;
        });

        using var fixture = SetCallMock(plexAccount, response1, response2);

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Servers.Count.ShouldBe(serverCount);
        result.Value.ObservedServerIdentifiers.ShouldBeNull();
    }

    [Test]
    public async Task ShouldCombineConnectionsFromBothResponses_WhenBothAreSuccessful()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        var serverCount = 5;
        var response1 = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(940), options: config =>
        {
            config.PlexServerAccessCount = serverCount;
            config.PlexServerAccessConnectionsIncludeHttps = true;
        });

        var response2 = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(939), options: config =>
        {
            config.PlexServerAccessCount = serverCount;
        });

        var secondOnly = response2.PlexDevices!.First(x => x.Provides.Contains("server"));
        secondOnly.ClientIdentifier = "second-view-only";
        secondOnly.AccessToken = string.Empty;
        var expectedServers = response1
            .PlexDevices!.Concat(response2.PlexDevices!)
            .Where(x => x.Provides.Contains("server") && x != secondOnly)
            .ToList();
        var expectedIds = expectedServers.Select(x => x.ClientIdentifier).Order().ToArray();
        var expectedUrls = expectedServers
            .SelectMany(server => server.Connections.Select(connection => (server.ClientIdentifier, connection.Uri)))
            .Distinct()
            .Order()
            .ToArray();
        using var fixture = SetCallMock(plexAccount, response1, response2);

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Servers.Select(x => x.PlexServer.MachineIdentifier).Order().ShouldBe(expectedIds);
        result
            .Value.ObservedServerIdentifiers.ShouldNotBeNull()
            .Order()
            .ShouldBe(expectedIds.Append("second-view-only").Order());

        result
            .Value.Servers.SelectMany(x =>
                x.PlexServer.PlexServerConnections.Select(c => (x.PlexServer.MachineIdentifier, c.Url))
            )
            .Order()
            .ShouldBe(expectedUrls);
    }

    [Test]
    [Arguments("[]", "[]", true)]
    [Arguments("[]", null, false)]
    [Arguments(null, "[]", false)]
    public async Task ShouldDistinguishEmptyInventoryFromMissingResponseBody(
        string? first,
        string? second,
        bool authoritative
    )
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        using var fixture = SetCallMock(account, (HttpStatusCode.OK, first), (HttpStatusCode.OK, second));

        // Act
        var result = await Sut.ExecuteAsync(new GetAccessiblePlexServersCommand(account.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Servers.ShouldBeEmpty();
        if (authoritative)
            result.Value.ObservedServerIdentifiers.ShouldNotBeNull().ShouldBeEmpty();
        else
            result.Value.ObservedServerIdentifiers.ShouldBeNull();
    }

    [Test]
    public async Task ShouldCombineAllConnectionsFromBothResponses_WhenBothAreSuccessful()
    {
        // Arrange
        await SetupDatabase(1234, config => config.PlexAccountCount = 1);
        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        var serverResource1 = FakePlexApiData.GetServerResource(new Seed(939)).Generate(2);
        serverResource1[0].Connections.Clear();
        serverResource1[0]
            .Connections.AddRange([
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Http,
                    Address = "192.168.200.95",
                    Port = 32400,
                    Uri = "http://192.168.200.95:32400",
                    Local = true,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "www.albertflix.nl",
                    Port = 43324,
                    Uri = "https://www.albertflix.nl:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Http,
                    Address = "77.170.188.28",
                    Port = 43324,
                    Uri = "http://77.170.188.28:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
            ]);
        serverResource1[1].Provides = "client,player";
        serverResource1[1].Connections.Clear();
        serverResource1[1]
            .Connections.AddRange([
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Http,
                    Address = "192.168.200.95",
                    Port = 32400,
                    Uri = "http://192.168.200.95:32400",
                    Local = true,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "www.albertflix.nl",
                    Port = 43324,
                    Uri = "https://www.albertflix.nl:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Http,
                    Address = "77.170.188.28",
                    Port = 43324,
                    Uri = "http://77.170.188.28:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
            ]);

        var serverResource2 = FakePlexApiData.GetServerResource(new Seed(939)).Generate(2);
        serverResource2[0].Connections.Clear();
        serverResource2[0]
            .Connections.AddRange([
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "192.168.201.95",
                    Port = 32400,
                    Uri = "https://192-168-201-95.fc4cf89b047845c0a48b8926677abe46.plex.direct:32400",
                    Local = true,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "www.albertflix.nl",
                    Port = 43324,
                    Uri = "https://www.albertflix.nl:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "177.170.188.28",
                    Port = 43324,
                    Uri = "https://177-170-188-28.fc4cf89b047845c0a48b8926677abe46.plex.direct:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "139.162.215.184",
                    Port = 8443,
                    Uri = "https://139-162-215-184.fc4cf89b047845c0a48b8926677abe46.plex.direct:8443",
                    Local = false,
                    Relay = true,
                    IPv6 = false,
                },
            ]);
        serverResource2[1].Provides = "client,player";
        serverResource2[1].Connections.Clear();
        serverResource2[1]
            .Connections.AddRange([
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "192.168.200.95",
                    Port = 32400,
                    Uri = "https://192-168-200-95.fc4cf89b047845c0a48b8926677abe46.plex.direct:32400",
                    Local = true,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "www.albertflix.nl",
                    Port = 43324,
                    Uri = "https://www.albertflix.nl:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
                new Connections
                {
                    Protocol = PlexDeviceProtocol.Https,
                    Address = "177.170.188.28",
                    Port = 43324,
                    Uri = "https://177-170-188-28.fc4cf89b047845c0a48b8926677abe46.plex.direct:43324",
                    Local = false,
                    Relay = false,
                    IPv6 = false,
                },
            ]);

        var response1 = FakePlexApiData.GetServerResourcesResponse(
            HttpStatusCode.OK,
            new Seed(940),
            serverResource1,
            options: config =>
            {
                config.PlexServerAccessConnectionsIncludeHttps = true;
            }
        );

        var response2 = FakePlexApiData.GetServerResourcesResponse(HttpStatusCode.OK, new Seed(939), serverResource2);

        using var fixture = SetCallMock(plexAccount, response1, response2);

        // Act
        var command = new GetAccessiblePlexServersCommand(plexAccount.Id);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Servers.Count.ShouldBe(1);

        var server1 = result.Value.Servers.First();
        server1.ShouldNotBeNull();

        result.IsSuccess.ShouldBeTrue();

        var connections = result.Value.Servers.SelectMany(x => x.PlexServer.PlexServerConnections).ToList();

        connections.Select(connection => connection.Url).ShouldBeUnique();
    }
}
