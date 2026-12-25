namespace Reaparr.Application.UnitTests;

public class InspectAllPlexServersByAccountIdCommandUnitTests
    : BaseCommandUnitTest<InspectAllPlexServersByAccountIdCommand>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldInspectOnlyRemainingActiveGrants_WhenRefreshRevokesAccess(bool revokeAll)
    {
        // Arrange
        await SetupDatabase(74151, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 5;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = accounts[1];
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers[1].IsEnabled = false;
        servers[2].DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        var links = db.PlexAccountServers.Where(x => x.PlexAccountId == target.Id);
        var allIds = servers.Select(x => x.Id).ToArray();
        (await links.OrderBy(x => x.PlexServerId).Select(x => x.PlexServerId).ToArrayAsync(CancellationToken)).ShouldBe(
            allIds
        );
        var revokedId = servers[0].Id;
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(new RefreshPlexServerAccessCommand(target.Id), CancellationToken))
            .Returns(async () =>
            {
                await links.Where(x => revokeAll || x.PlexServerId == revokedId).ExecuteDeleteAsync(CancellationToken);
                return Result.Ok(new RefreshPlexServerAccessRapport(target.Id, target.DisplayName));
            });
        commands
            .Setup(x => x.Send(It.IsAny<QueueInspectPlexServerJobCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok());
        var notifications = Mock.Mock<INotificationHubService>();
        notifications
            .Setup(x => x.SendNoAccessiblePlexServersAsync(target.Id))
            .Returns(Task.CompletedTask)
            .Verifiable(revokeAll ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new InspectAllPlexServersByAccountIdCommand(target.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        commands.Verify(x => x.Send(new RefreshPlexServerAccessCommand(target.Id), CancellationToken), Times.Once());
        var eligible = new[] { servers[3].Id, servers[4].Id };
        commands.Verify(
            x =>
                x.Send(
                    It.Is<QueueInspectPlexServerJobCommand>(c => c.PlexServerIds.Order().SequenceEqual(eligible)),
                    CancellationToken
                ),
            revokeAll ? Times.Never : Times.Once
        );
        commands.VerifyNoOtherCalls();
        notifications.Verify();
        using var persisted = IDbContext;
        var grants = await persisted.PlexAccountServers.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        grants
            .Where(x => x.PlexAccountId == target.Id)
            .Select(x => x.PlexServerId)
            .ShouldBe(revokeAll ? Array.Empty<int>() : allIds[1..]);
        grants.Where(x => x.PlexAccountId == accounts[0].Id).Select(x => x.PlexServerId).ShouldBe(allIds);
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Arguments(false, false)]
    [Arguments(false, true)]
    public async Task ShouldPreserveInspectionErrors_WhenRefreshOrQueueStops(bool refreshStops, bool cancelled)
    {
        // Arrange
        await SetupDatabase(74152, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        grant.PlexAccountId.ShouldBe(account.Id);
        var failure = cancelled
            ? ResultExtensions.TaskIsCancelled("inspection")
            : ResultExtensions.EntityNotFound(nameof(PlexServer), grant.PlexServerId);
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(new RefreshPlexServerAccessCommand(account.Id), CancellationToken))
            .ReturnsAsync(
                refreshStops
                    ? failure.ToResult<RefreshPlexServerAccessRapport>()
                    : Result.Ok(new RefreshPlexServerAccessRapport(account.Id, account.DisplayName))
            );
        commands
            .Setup(x => x.Send(It.IsAny<QueueInspectPlexServerJobCommand>(), CancellationToken))
            .ReturnsAsync(failure);

        // Act
        var result = await TestHandlerExecuteAsync(new InspectAllPlexServersByAccountIdCommand(account.Id));

        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Single().Message.ShouldBe(failure.Errors.Single().Message);
        result.Has404NotFoundError().ShouldBe(!cancelled);
        commands.Verify(x => x.Send(new RefreshPlexServerAccessCommand(account.Id), CancellationToken), Times.Once());
        commands.Verify(
            x =>
                x.Send(
                    It.Is<QueueInspectPlexServerJobCommand>(c =>
                        c.PlexServerIds.SequenceEqual(new[] { grant.PlexServerId })
                    ),
                    CancellationToken
                ),
            refreshStops ? Times.Never : Times.Once
        );
        commands.VerifyNoOtherCalls();
    }
}
