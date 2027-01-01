using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class ServerOnlineStatusChangedHandlerUnitTests : BaseUnitTest<ServerOnlineStatusChangedHandler>
{
    [Test]
    public async Task ShouldInvalidateServerLibraries_WhenServerGoesOffline()
    {
        // Arrange
        await SetupDatabase(91301, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
            config.PlexTvShowLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var targetServer = await dbContext.PlexServers.OrderBy(x => x.Id).FirstAsync(CancellationToken);

        var accountIds = await dbContext
            .PlexAccountServers.WhereHasSyncToken()
            .Where(x => x.PlexServerId == targetServer.Id)
            .OrderBy(x => x.PlexAccountId)
            .Select(x => x.PlexAccountId)
            .ToArrayAsync(CancellationToken);
        accountIds.Length.ShouldBe(2);
        var links = dbContext.PlexAccountLibraries.Where(x => x.PlexServerId == targetServer.Id);
        (await links.Where(x => x.PlexAccountId == accountIds[0]).ExecuteDeleteAsync(CancellationToken)).ShouldBe(4);
        (await links.Where(x => x.PlexAccountId == accountIds[1]).CountAsync(CancellationToken)).ShouldBe(4);
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == targetServer.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsSuccessful, false), CancellationToken);
        (await dbContext.IsServerOnline(targetServer.Id)).ShouldBeFalse();
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackPlexConnectivityServerOfflineAsync(targetServer.Id))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        using var logContext = TestCorrelator.CreateContext();
        await Sut.HandleAsync(new ServerOnlineStatusChangedNotification(targetServer.Id, false), CancellationToken);

        // Assert
        var warning = TestCorrelator.GetLogEventsFromCurrentContext().Single(e => e.Level == LogEventLevel.Warning);
        warning.Properties["PlexServerId"].ShouldBeOfType<ScalarValue>().Value.ShouldBe(targetServer.Id);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadQueue>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldInvalidateServerLibrariesAndResumeQueues_WhenServerComesOnline(bool missingAccess)
    {
        // Arrange
        await SetupDatabase(91302, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
            config.PlexTvShowLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var targetServer = await dbContext.PlexServers.OrderBy(x => x.Id).FirstAsync(CancellationToken);
        var accountId = await dbContext.PlexAccounts.MinAsync(x => x.Id, CancellationToken);
        if (missingAccess)
            (
                await dbContext
                    .PlexAccountLibraries.Where(x => x.PlexServerId == targetServer.Id && x.PlexAccountId == accountId)
                    .ExecuteDeleteAsync(CancellationToken)
            ).ShouldBe(4);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<QueueInspectPlexServerJobCommand>(c =>
                        c.PlexServerIds.SequenceEqual(new[] { targetServer.Id })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(missingAccess ? Times.Once() : Times.Never());
        Mock.Mock<IDownloadQueue>()
            .Setup(x =>
                x.CheckDownloadQueue(
                    It.Is<List<int>>(serverIds => serverIds.SequenceEqual(new[] { targetServer.Id })),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ResetFailedLibrarySyncJobsCommand>(command => command.PlexServerId == targetServer.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackPlexConnectivityServerOnlineAsync(targetServer.Id))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        await Sut.HandleAsync(new ServerOnlineStatusChangedNotification(targetServer.Id, true), CancellationToken);

        // Assert
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<IDownloadQueue>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>()
            .Verify(x => x.TrackPlexConnectivityServerOfflineAsync(It.IsAny<int>()), Times.Never());
    }
}
