namespace Reaparr.Application.UnitTests;

public class ResumePlexServerDownloadsCommandUnitTests : BaseCommandUnitTest<ResumePlexServerDownloadsCommand>
{
    [Test]
    public async Task ShouldResumeServerAndTriggerQueue_WhenServerIsPausedByUser()
    {
        // Arrange
        await SetupDatabase(9811);

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.FirstAsync(CancellationToken)).Id;

        await dbContext
            .PlexServers.Where(x => x.Id == plexServerId)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsDownloadsPausedByUser, true), CancellationToken);

        Mock.Mock<IDownloadQueue>()
            .Setup(x =>
                x.CheckDownloadQueue(
                    It.Is<List<int>>(ids => ids.Count == 1 && ids[0] == plexServerId),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new ResumePlexServerDownloadsCommand(plexServerId));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var server = await dbContext.PlexServers.IgnoreIsEnabledFilter().GetAsync(plexServerId, CancellationToken);
        server.ShouldNotBeNull();
        server.IsDownloadsPausedByUser.ShouldBeFalse();

        Mock.Mock<ITelemetry>()
            .Verify(x => x.ServerDownloadControlProcessed(plexServerId, TelemetryAction.Resume, false), Times.Once());
        Mock.Mock<IDownloadQueue>().Verify();
    }

    [Test]
    public async Task ShouldReturnFailedResultAndNotPublishEvent_WhenServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(9812);

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;

        await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == plexServerId)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsEnabled, false).SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            );

        Mock.Mock<IDownloadQueue>()
            .Setup(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new ResumePlexServerDownloadsCommand(plexServerId));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();

        var server = await dbContext.PlexServers.IgnoreIsEnabledFilter().GetAsync(plexServerId, CancellationToken);
        server.ShouldNotBeNull();
        server.IsDownloadsPausedByUser.ShouldBeTrue();

        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ServerDownloadControlProcessed(It.IsAny<int>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
        Mock.Mock<IDownloadQueue>().Verify();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldRejectInvalidCommand_WhenPlexServerIdIsNotPositive(int plexServerId)
    {
        // Arrange
        await SetupDatabase(9813);

        Mock.Mock<IDownloadQueue>()
            .Setup(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new ResumePlexServerDownloadsCommand(plexServerId));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(2);

        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ServerDownloadControlProcessed(It.IsAny<int>(), It.IsAny<TelemetryAction>(), It.IsAny<bool>()),
                Times.Never()
            );
        Mock.Mock<IDownloadQueue>().Verify();
    }

    [Test]
    public async Task ShouldWakeQueueAndReportCancellation_WhenRequestIsCancelledAfterResumeCommits()
    {
        // Arrange
        await SetupDatabase(9815, config => config.PlexServerCount = 1);
        using var dbContext = IDbContext;
        var id = await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        (
            await dbContext.PlexServers.ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            )
        ).ShouldBe(1);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var token = request.Token;
        var command = new ResumePlexServerDownloadsCommand(id);
        // The shared command harness only passes the test runner's token.
        var validator = Mock.Create<ResumePlexServerDownloadsCommandValidator>();
        (await validator.ValidateAsync(command, token)).IsValid.ShouldBeTrue();
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ServerDownloadControlProcessed(id, TelemetryAction.Resume, false))
            .Callback(request.Cancel)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadQueue>()
            .Setup(x =>
                x.CheckDownloadQueue(It.Is<List<int>>(ids => ids.Count == 1 && ids[0] == id), CancellationToken.None)
            )
            .Returns(async () =>
            {
                token.IsCancellationRequested.ShouldBeTrue();
                using var observed = IDbContext;
                (
                    await observed.PlexServers.Select(x => x.IsDownloadsPausedByUser).SingleAsync(CancellationToken)
                ).ShouldBeFalse();
                return Result.Ok();
            })
            .Verifiable(Times.Once());

        // Act
        var result = await Mock.Create<ResumePlexServerDownloadsCommandHandler>().ExecuteAsync(command, token);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (
            await dbContext.PlexServers.Select(x => x.IsDownloadsPausedByUser).SingleAsync(CancellationToken)
        ).ShouldBeFalse();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<IDownloadQueue>().Verify();
    }

    [Test]
    public async Task ShouldUnpauseServerAndReportFailure_WhenQueueCheckFails()
    {
        // Arrange
        await SetupDatabase(9814, config => config.PlexServerCount = 2);
        using var dbContext = IDbContext;
        var ids = await dbContext.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        ids.Count.ShouldBe(2);
        var plexServerId = ids[1];
        (
            await dbContext.PlexServers.ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
                CancellationToken
            )
        ).ShouldBe(2);

        var failure = new Error("Queue check failed");
        Mock.Mock<IDownloadQueue>()
            .Setup(x =>
                x.CheckDownloadQueue(
                    It.Is<List<int>>(queued => queued.Count == 1 && queued[0] == plexServerId),
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Fail(failure))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new ResumePlexServerDownloadsCommand(plexServerId));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(failure);
        (
            await dbContext
                .PlexServers.OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.IsDownloadsPausedByUser })
                .ToListAsync(CancellationToken)
        ).ShouldBe([
            new { Id = ids[0], IsDownloadsPausedByUser = true },
            new { Id = plexServerId, IsDownloadsPausedByUser = false },
        ]);

        Mock.Mock<ITelemetry>()
            .Verify(x => x.ServerDownloadControlProcessed(plexServerId, TelemetryAction.Resume, false), Times.Once());
        Mock.Mock<IDownloadQueue>().Verify();
    }
}
