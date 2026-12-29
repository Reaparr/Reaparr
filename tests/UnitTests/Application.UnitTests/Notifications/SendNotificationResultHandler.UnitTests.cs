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
