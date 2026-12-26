using System.Net;
using System.Text;
using Reaparr.Application;
using Reaparr.Data.Contracts;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class PlexApiClientFactoryUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldUseOnlyLibraryGrantsForSectionAndMediaRequests_WhenServerHasOtherAccounts(bool hasGrant)
    {
        // Arrange
        await SetupDatabase(9214, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 5;
            config.PlexMovieLibraryCount = 2;
            config.PlexServerConnectionPerServerCount = 1;
        });
        using var db = IDbContext;
        var library = await db.PlexLibraries.OrderBy(x => x.Id).FirstAsync(CancellationToken);
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var authorized = accounts[4];
        await db.PlexAccounts.ExecuteUpdateAsync(
            s =>
                s.SetProperty(x => x.IsMain, x => x.Id == authorized.Id)
                    .SetProperty(x => x.IsValidated, x => x.Id != accounts[1].Id)
                    .SetProperty(x => x.IsEnabled, x => x.Id != accounts[2].Id),
            CancellationToken
        );
        await db.PlexAccountServers.ExecuteUpdateAsync(
            s =>
                s.SetProperty(
                    x => x.AuthToken,
                    x =>
                        x.PlexAccountId == accounts[3].Id ? "  "
                        : x.PlexAccountId == authorized.Id ? "library-token"
                        : "other-token"
                ),
            CancellationToken
        );
        await db
            .PlexAccountLibraries.Where(x =>
                x.PlexLibraryId == library.Id
                && (x.PlexAccountId == accounts[0].Id || (!hasGrant && x.PlexAccountId == authorized.Id))
            )
            .ExecuteDeleteAsync(CancellationToken);
        var requests = new List<(string Path, string Token)>();
        var transport = PlexApiHttpClientFixture.CreateStrictHandler(
            (request, _) =>
            {
                requests.Add((request.RequestUri!.AbsolutePath, request.Headers.GetValues("X-Plex-Token").Single()));
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"MediaContainer":{"size":0,"Directory":[]}}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    }
                );
            }
        );
        var contexts = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        contexts.Setup(x => x.CreateAsync()).ReturnsAsync(() => IDbContext);
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        clients
            .Setup(x => x.CreateClient(HttpClientModule.DefaultClientName))
            .Returns(() => new HttpClient(transport.Object, disposeHandler: false));
        var factory = new PlexApiClientFactory(contexts.Object, clients.Object);
        var sections = new GetLibrarySectionsCommandHandler(Log, db, factory);

        // Act
        var preflight = await sections.ExecuteAsync(
            new GetLibrarySectionsCommand(library.PlexServerId) { PlexLibraryId = library.Id },
            CancellationToken
        );
        var media = await factory.CreateClientAsync(
            library.PlexServerId,
            new PlexApiClientOptions { PlexLibraryId = library.Id },
            CancellationToken
        );

        // Assert
        if (!hasGrant)
        {
            preflight.HasPlex401UnauthorizedError().ShouldBeTrue();
            media.HasPlex401UnauthorizedError().ShouldBeTrue();
            clients.VerifyNoOtherCalls();
            return;
        }
        preflight.IsSuccess.ShouldBeTrue(preflight.ToString());
        media.IsSuccess.ShouldBeTrue(media.ToString());
        using var client = media.Value;
        client.ClientIdentifier.ShouldBe(authorized.ClientId);
        var response = await client.Library.GetSectionFolderAsync(
            int.Parse(library.Key),
            cancellationToken: CancellationToken
        );
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        requests.ShouldBe([
            ("/library/sections/all", "library-token"),
            ($"/library/sections/{library.Key}/folder", "library-token"),
        ]);
    }

    [Test]
    public async Task ShouldPropagateTokenFailureMetadata_WhenTokenIsUnavailable()
    {
        // Arrange
        await SetupDatabase(9211, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 0;
        });
        var serverId = IDbContext.PlexServers.Single().Id;
        var expectedTokenResult = await IDbContext.GetPlexServerTokenAsync(serverId, CancellationToken);
        var dbContextFactory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        dbContextFactory.Setup(x => x.CreateAsync()).ReturnsAsync(IDbContext).Verifiable(Times.Once());
        var httpClientFactory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var clientFactory = new PlexApiClientFactory(dbContextFactory.Object, httpClientFactory.Object);

        // Act
        using var logContext = Serilog.Sinks.TestCorrelator.TestCorrelator.CreateContext();
        var result = await clientFactory.CreateClientAsync(serverId, cancellationToken: CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ValueOrDefault.ShouldBeNull();
        result.Errors.Count.ShouldBe(expectedTokenResult.Errors.Count);
        result.Errors.Select(x => x.Message).ShouldBe(expectedTokenResult.Errors.Select(x => x.Message));
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
        result
            .GetStatusCodeReason()!
            .Metadata[ResultExtensions.StatusCodeName]
            .ShouldBe(expectedTokenResult.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName]);
        Serilog
            .Sinks.TestCorrelator.TestCorrelator.GetLogEventsFromCurrentContext()
            .Count(x => x.Level == Serilog.Events.LogEventLevel.Error)
            .ShouldBe(1);
        httpClientFactory.Verify(x => x.CreateClient(It.IsAny<string>()), Times.Never);
        dbContextFactory.Verify();
    }

    [Test]
    public async Task ShouldPropagateConnectionFailure_WhenServerHasNoConnections()
    {
        // Arrange
        await SetupDatabase(9212, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexServerConnectionPerServerCount = 0;
        });
        var serverId = IDbContext.PlexServers.Single().Id;
        var expectedConnectionResult = await IDbContext.ChoosePlexServerConnection(serverId, CancellationToken);
        var dbContextFactory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        dbContextFactory.Setup(x => x.CreateAsync()).ReturnsAsync(IDbContext).Verifiable(Times.Once());
        var clientFactory = new PlexApiClientFactory(dbContextFactory.Object, Moq.Mock.Of<IHttpClientFactory>());

        // Act
        var result = await clientFactory.CreateClientAsync(serverId, cancellationToken: CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ValueOrDefault.ShouldBeNull();
        result.Errors.Count.ShouldBe(expectedConnectionResult.Errors.Count);
        result.Errors.Select(x => x.Message).ShouldBe(expectedConnectionResult.Errors.Select(x => x.Message));
        dbContextFactory.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCreateConfiguredClient_WhenTokenAndConnectionAreAvailable(bool librarySync)
    {
        // Arrange
        await SetupDatabase(9213, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var serverId = IDbContext.PlexServers.Single().Id;
        var expectedAccountClientId = IDbContext.PlexAccounts.Single().ClientId;
        var options = new PlexApiClientOptions
        {
            Timeout = 27,
            PlexLibraryId = librarySync ? IDbContext.PlexLibraries.Single().Id : null,
            ClientId = librarySync ? "unrelated-client" : null,
        };
        var expectedConnectionResult = await IDbContext.ChoosePlexServerConnection(serverId, CancellationToken);
        var dbContextFactory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        dbContextFactory.Setup(x => x.CreateAsync()).ReturnsAsync(IDbContext).Verifiable(Times.Once());
        var httpClientFactory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        httpClientFactory
            .Setup(x => x.CreateClient(HttpClientModule.DefaultClientName))
            .Returns(() => new HttpClient())
            .Verifiable(Times.Once());
        var clientFactory = new PlexApiClientFactory(dbContextFactory.Object, httpClientFactory.Object);

        // Act
        var result = await clientFactory.CreateClientAsync(serverId, options, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        using var client = result.Value;
        client.HttpClient.BaseAddress.ShouldBe(new Uri(expectedConnectionResult.Value.Url));
        client.HttpClient.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
        client.ClientIdentifier.ShouldBe(expectedAccountClientId);
        dbContextFactory.Verify();
        httpClientFactory.Verify();
    }
}
