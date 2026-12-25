namespace Reaparr.IntegrationTests;

public class NotificationsIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldReturnHiddenHistoryAndEachPublishedError_WhenReadingNotificationsAfterFailure()
    {
        // Arrange
        using var container = await CreateContainer(53110);
        using var client = container.GetApiClient();
        await client.SignIn();
        var hub = (MockNotificationHubService)container.Resolve<INotificationHubService>();
        var history = new Notification
        {
            Level = NotificationLevel.Warning,
            Message = "Previously dismissed",
            CreatedAt = new DateTime(2026, 4, 12, 14, 30, 0, DateTimeKind.Utc),
            Hidden = true,
        };
        using var db = container.DbContext;
        db.Notifications.Add(history);
        await db.SaveChangesAsync(CancellationToken);
        (await db.Notifications.Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(history.Id);
        hub.NotificationList.ShouldBeEmpty();
        var failure = Result
            .Fail(new Error("Move failed: café.mkv", new Error("nested cause")))
            .WithError(new ExceptionalError("Destination unavailable", new IOException("internal details")));

        // Act
        await container
            .Resolve<IEventPublisher>()
            .PublishAsync(new SendNotificationResult(failure), Mode.WaitForAll, CancellationToken);
        var response = await client.GETAsync<GetAllNotificationsEndpoint, ResultDTO<List<NotificationDTO>>>();

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.ShouldBeEmpty();
        var published = hub.NotificationList.ToArray();
        published.Select(x => x.Message).ShouldBe(["Move failed: café.mkv", "Destination unavailable"]);
        published.Select(x => x.Id).Distinct().Count().ShouldBe(2);
        foreach (var item in published)
        {
            item.Id.ShouldBeGreaterThan(0);
            item.Id.ShouldNotBe(history.Id);
            item.Level.ShouldBe(NotificationLevel.Error);
            item.Hidden.ShouldBeFalse();
            item.CreatedAt.Kind.ShouldBe(DateTimeKind.Utc);
        }

        var expected = published
            .Append(history)
            .OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Level, x.Message, x.Hidden, x.CreatedAt, x.CreatedAt.Kind))
            .ToList();
        response
            .Result.Value.ShouldNotBeNull()
            .OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Level, x.Message, x.Hidden, x.CreatedAt, x.CreatedAt.Kind))
            .ShouldBe(expected);
        using var after = container.DbContext;
        var persisted = await after.Notifications.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        persisted.Select(x => (x.Id, x.Level, x.Message, x.Hidden, x.CreatedAt, x.CreatedAt.Kind)).ShouldBe(expected);
    }

    [Test]
    public async Task ShouldReturnAnEmptyListWithoutPublishing_WhenResultHasNoErrors()
    {
        // Arrange
        using var container = await CreateContainer(53111);
        using var client = container.GetApiClient();
        await client.SignIn();
        using var db = container.DbContext;
        (await db.Notifications.AnyAsync(CancellationToken)).ShouldBeFalse();
        var hub = (MockNotificationHubService)container.Resolve<INotificationHubService>();

        // Act
        await container
            .Resolve<IEventPublisher>()
            .PublishAsync(new SendNotificationResult(Result.Ok()), Mode.WaitForAll, CancellationToken);
        var response = await client.GETAsync<GetAllNotificationsEndpoint, ResultDTO<List<NotificationDTO>>>();

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.ShouldBeEmpty();
        response.Result.Value.ShouldNotBeNull().ShouldBeEmpty();
        hub.NotificationList.ShouldBeEmpty();
        using var after = container.DbContext;
        (await after.Notifications.AnyAsync(CancellationToken)).ShouldBeFalse();
    }
}
