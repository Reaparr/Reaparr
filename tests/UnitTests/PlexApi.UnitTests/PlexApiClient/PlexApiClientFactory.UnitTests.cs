using Reaparr.Application;
using Reaparr.Data.Contracts;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class PlexApiClientFactoryUnitTests : BaseUnitTest
{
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
    public async Task ShouldCreateConfiguredClient_WhenTokenAndConnectionAreAvailable()
    {
        // Arrange
        await SetupDatabase(9213, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var serverId = IDbContext.PlexServers.Single().Id;
        var expectedAccountClientId = IDbContext.PlexAccounts.Single().ClientId;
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
        var result = await clientFactory.CreateClientAsync(
            serverId,
            new PlexApiClientOptions { Timeout = 27 },
            CancellationToken
        );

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
