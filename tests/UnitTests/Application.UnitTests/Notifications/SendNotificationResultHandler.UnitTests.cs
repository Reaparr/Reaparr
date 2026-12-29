using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class SendNotificationResultHandlerUnitTests : BaseUnitTest<SendNotificationResultHandler>
{
    [Test]
    public async Task ShouldCommitEachDistinctMessageBeforeFirstDelivery_WhenResponseAndStatusRepeatAnError()
    {
        // Arrange
        await SetupDatabase(53112);
        var notification = new SendNotificationResult(
            Result
                .Fail("Internal Server Error")
                .WithError(new Error("Internal Server Error").WithMetadata("StatusCode", 500))
                .WithError("Move failed")
        );
        using var db = IDbContext;
        (await db.Notifications.AnyAsync(CancellationToken)).ShouldBeFalse();
        var delivered = new List<int>();
        var hub = Mock.Mock<INotificationHubService>();
        hub.Setup(x => x.SendNotificationAsync(It.Is<Notification>(n => n.Id > 0 && !n.Hidden)))
            .Returns<Notification>(async item =>
            {
                using var observed = IDbContext;
                var committed = await observed.Notifications.OrderBy(x => x.Id).ToListAsync(CancellationToken);
                committed.Select(x => x.Message).ShouldBe(["Internal Server Error", "Move failed"]);
                var row = committed.Single(x => x.Id == item.Id);
                row.Message.ShouldBe(item.Message);
                (row.Level, row.Hidden, row.CreatedAt).ShouldBe((NotificationLevel.Error, false, item.CreatedAt));
                delivered.Add(item.Id);
            })
            .Verifiable(Times.Exactly(2));

        // Act
        await Sut.HandleAsync(notification, CancellationToken);

        // Assert
        var ids = await db.Notifications.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        delivered.Order().ShouldBe(ids);
        hub.Verify();
    }

    [Test]
    [Arguments(DownloadStatus.ServerUnreachable)]
    [Arguments(DownloadStatus.DownloadClientError)]
    public async Task ShouldResolveOnePersistentAlertOnlyAfterBothFilesRecover(DownloadStatus status)
    {
        await SetupDatabase(53115, c => c.MovieDownloadTasksCount = 2);
        using var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var first = files[0].ToKey();
        var second = files[1].ToKey();
        second.PlexServerId.ShouldBe(first.PlexServerId);
        await db.SetDownloadStatus(first, status);
        await db.SetDownloadStatus(second, status);
        var sent = new List<(int Id, bool Hidden)>();
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendNotificationAsync(It.IsAny<Notification>()))
            .Callback<Notification>(x => sent.Add((x.Id, x.Hidden)))
            .Returns(Task.CompletedTask);
        var failure = new SendNotificationResult(Result.Fail("Bad Gateway").WithError("Bad Gateway"))
        {
            DownloadTask = first,
            FailureStatus = status,
        };
        await Sut.HandleAsync(failure, CancellationToken);
        (await db.Notifications.AnyAsync(CancellationToken)).ShouldBeFalse();
        sent.ShouldBeEmpty();

        await Sut.HandleAsync(failure with { IsRetry = true }, CancellationToken);
        await Sut.HandleAsync(failure with { IsRetry = true, DownloadTask = second }, CancellationToken);
        var alert = await db.Notifications.AsNoTracking().SingleAsync(CancellationToken);
        alert.Message.ShouldBe(
            $"Downloads from {await db.GetPlexServerNameById(first.PlexServerId)} keep failing. Reaparr will retry. Bad Gateway"
        );
        alert.FailureStatus.ShouldBe(status);
        sent.ShouldBe([(alert.Id, false)]);
        var recovered = new SendNotificationResult(Result.Ok()) { DownloadTask = first };
        await db.SetDownloadStatus(first, DownloadStatus.DownloadFinished);
        await Sut.HandleAsync(recovered, CancellationToken);
        (await db.Notifications.AsNoTracking().SingleAsync(CancellationToken)).Hidden.ShouldBeFalse();
        await db.SetDownloadStatus(second, DownloadStatus.DownloadFinished);
        await Sut.HandleAsync(recovered with { DownloadTask = second }, CancellationToken);
        await Sut.HandleAsync(failure with { IsRetry = true }, CancellationToken);
        var history = await db.Notifications.AsNoTracking().SingleAsync(CancellationToken);
        history.Hidden.ShouldBeTrue();
        history.PlexServerId.ShouldBeNull();
        sent.ShouldBe([(alert.Id, false), (alert.Id, true)]);
    }

    [Test]
    [Arguments(DownloadStatus.AuthError)]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.StorageError)]
    [Arguments(DownloadStatus.SourceUnavailable)]
    [Arguments(DownloadStatus.PlexPassRequired)]
    [Arguments(DownloadStatus.MoveError)]
    public async Task ShouldNotifyImmediatelyAndRespectDismissalUntilRecovery(DownloadStatus status)
    {
        await SetupDatabase(53116, c => c.MovieDownloadTasksCount = 1);
        using var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        await db.SetDownloadStatus(key, status);
        var failure = new SendNotificationResult(Result.Fail("Action required"))
        {
            DownloadTask = key,
            FailureStatus = status,
        };
        var hub = Mock.Mock<INotificationHubService>();
        hub.Setup(x =>
                x.SendNotificationAsync(
                    It.Is<Notification>(n =>
                        !n.Hidden && n.FailureStatus == status && n.PlexServerId == key.PlexServerId
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));
        await Sut.HandleAsync(failure, CancellationToken);
        var original = await db.Notifications.AsNoTracking().SingleAsync(CancellationToken);
        original.Hidden.ShouldBeFalse();
        original.Message.ShouldContain("Action required");
        await db.Notifications.ExecuteUpdateAsync(x => x.SetProperty(n => n.Hidden, true), CancellationToken);
        await Sut.HandleAsync(failure with { IsRetry = true }, CancellationToken);
        (await db.Notifications.AsNoTracking().SingleAsync(CancellationToken)).Hidden.ShouldBeTrue();
        await db.SetDownloadStatus(key, DownloadStatus.Completed);
        await Sut.HandleAsync(new SendNotificationResult(Result.Ok()) { DownloadTask = key }, CancellationToken);
        await db.SetDownloadStatus(key, status);
        await Sut.HandleAsync(failure, CancellationToken);
        var active = await db.Notifications.SingleAsync(x => !x.Hidden, CancellationToken);
        active.Id.ShouldNotBe(original.Id);
        hub.Verify();
    }

    [Test]
    public async Task ShouldRollBackEntireBatchWithoutPublishing_WhenSecondNotificationInsertFails()
    {
        // Arrange
        await SetupDatabase(53114);
        await using var db = (ReaparrDbContext)IDbContext;
        var created = new DateTime(2025, 6, 12, 10, 23, 45, DateTimeKind.Utc);
        db.Notifications.Add(
            new Notification
            {
                Id = 9010,
                Message = "Existing",
                Hidden = true,
                Level = NotificationLevel.Warning,
                CreatedAt = created,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var table = db.Model.FindEntityType(typeof(Notification))!.GetTableName()!;
        var sql = $"""
            CREATE TRIGGER RejectSecondNotification BEFORE INSERT ON "{table}"
            WHEN NEW.Message = 'Second' AND EXISTS (SELECT 1 FROM "{table}" WHERE Message = 'First')
            BEGIN SELECT RAISE(ABORT, 'second notification rejected'); END;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        var notification = new SendNotificationResult(Result.Fail("First").WithError("Second"));

        // Act
        var error = await Should.ThrowAsync<DbUpdateException>(() => Sut.HandleAsync(notification, CancellationToken));

        // Assert
        error.GetBaseException().Message.ShouldContain("second notification rejected");
        using var after = IDbContext;
        var row = await after.Notifications.SingleAsync(CancellationToken);
        (row.Id, row.Message, row.Hidden, row.Level, row.CreatedAt).ShouldBe(
            (9010, "Existing", true, NotificationLevel.Warning, created)
        );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendNotificationAsync(It.IsAny<Notification>()), Times.Never());
    }

    [Test]
    public async Task ShouldNotPersistOrDeliverErrors_WhenCancelledBeforeSaving()
    {
        // Arrange
        await SetupDatabase(53113);
        using var db = IDbContext;
        db.Notifications.Add(
            new Notification
            {
                Id = 9010,
                Message = "Existing",
                Hidden = true,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var notification = new SendNotificationResult(Result.Fail("First").WithError("Second"));
        var cancelled = new CancellationToken(true);
        var handler = Sut;

        // Act
        await Should.ThrowAsync<OperationCanceledException>(() => handler.HandleAsync(notification, cancelled));

        // Assert
        using var after = IDbContext;
        (
            await after
                .Notifications.Select(x => new
                {
                    x.Id,
                    x.Message,
                    x.Hidden,
                })
                .SingleAsync(CancellationToken)
        ).ShouldBe(
            new
            {
                Id = 9010,
                Message = "Existing",
                Hidden = true,
            }
        );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendNotificationAsync(It.IsAny<Notification>()), Times.Never());
    }
}
