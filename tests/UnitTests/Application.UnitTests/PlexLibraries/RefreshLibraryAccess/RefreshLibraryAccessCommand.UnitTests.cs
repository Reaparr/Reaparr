using Serilog.Core;
using Serilog.Events;

namespace Reaparr.Application.UnitTests;

public class RefreshLibraryAccessCommandUnitTests : BaseUnitTest<RefreshLibraryAccessHandler>
{
    [Test]
    public async Task ShouldReturnFailedResult_WhenPlexAccountIdIsInvalid()
    {
        // Arrange
        await SetupDatabase(1, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 0;
        });
        var request = new RefreshLibraryAccessCommand(0);

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldNotBeEmpty();
    }

    [Test]
    public async Task ShouldReturnEmptyResult_WhenNoPlexServersAccessible()
    {
        // Arrange
        await SetupDatabase(1, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 0;
        });

        // Act
        var request = new RefreshLibraryAccessCommand(1);
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Reports.ShouldBeEmpty();
        result.Value.OfflineServers.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldRetrieveLibrariesFromSinglePlexServer_WhenPlexAccountHasAccessToOneServer()
    {
        // Arrange
        var seed = await SetupDatabase(1, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });
        var plexServer = IDbContext.PlexServers.FirstOrDefault();
        plexServer.ShouldNotBeNull();
        var updatedTime = DateTime.UtcNow - TimeSpan.FromHours(9);
        var plexLibraries = FakeData.GetPlexLibrary(seed).Generate(5).ToApiLibraries(updatedTime);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetLibrarySectionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(plexLibraries))
            .Verifiable(Times.Once);

        var rapport = new PlexLibraryAccessRapport("Piet", 1, plexServer.Name);

        rapport.AddGranted(1, plexLibraries.Find(x => x.Id == 1)?.Name ?? string.Empty);
        rapport.AddGranted(2, plexLibraries.Find(x => x.Id == 2)?.Name ?? string.Empty);
        rapport.AddGranted(3, plexLibraries.Find(x => x.Id == 3)?.Name ?? string.Empty);
        rapport.AddGranted(4, plexLibraries.Find(x => x.Id == 4)?.Name ?? string.Empty);
        rapport.AddGranted(5, plexLibraries.Find(x => x.Id == 5)?.Name ?? string.Empty);

        Mock.SetupCommand(It.IsAny<AddOrUpdatePlexLibrariesCommand>)
            .ReturnsAsync(Result.Ok(new List<PlexLibraryAccessRapport> { rapport }))
            .Verifiable(Times.Once);

        // Act
        var request = new RefreshLibraryAccessCommand(1, 1);
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var reports = result.Value.Reports;
        reports.ShouldNotBeEmpty();
        reports.First().GetGranted.Count.ShouldBe(5);
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenSpecificServerIsDisabled_EvenWhenRequestedDirectly()
    {
        // Arrange
        await SetupDatabase(2, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexServer = await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken);

        await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == plexServer.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetLibrarySectionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new List<PlexLibrary>()))
            .Verifiable(Times.Never());

        // Act
        var result = await Sut.ExecuteAsync(new RefreshLibraryAccessCommand(1, plexServer.Id), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLogServerAndAccountOnly_WhenLibraryRefreshTimesOut(bool cancelled)
    {
        // Arrange
        var sink = new Mock<ILogEventSink>();
        await using var logger = new LoggerConfiguration()
            .MinimumLevel.Warning()
            .WriteTo.Sink(sink.Object)
            .CreateLogger();
        await SetupDatabase(4602, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });
        var db = IDbContext;
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var failure = cancelled
            ? ResultExtensions.TaskIsCancelled("Library refresh").ToResult<List<PlexLibrary>>()
            : ResultExtensions.Create408RequestTimeoutError("Plex request timed out").ToResult<List<PlexLibrary>>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(server.Id, account.Id), CancellationToken))
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        // Act
        var handler = new RefreshLibraryAccessHandler(logger, executor.Object, db, executor.Object);
        var result = await handler.ExecuteAsync(
            new RefreshLibraryAccessCommand(account.Id, server.Id),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        result.HasStatusCode(HttpCodes.Status408RequestTimeout).ShouldBe(!cancelled);
        sink.Verify(x => x.Emit(It.IsAny<LogEvent>()), cancelled ? Times.Never() : Times.Once());
        if (!cancelled)
            sink.Verify(
                x =>
                    x.Emit(
                        It.Is<LogEvent>(e =>
                            e.Level == LogEventLevel.Warning
                            && e.Properties["PlexServerName"].Equals(new ScalarValue(server.Name))
                            && e.Properties["PlexAccountName"].Equals(new ScalarValue(account.DisplayName))
                        )
                    ),
                Times.Once()
            );
        executor.Verify();
    }
}
