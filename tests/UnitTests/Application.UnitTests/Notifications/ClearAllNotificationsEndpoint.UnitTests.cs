namespace Reaparr.Application.UnitTests;

public class ClearAllNotificationsEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<ClearAllNotificationsEndpoint, CountResponseDTO>
{
    [Test]
    public async Task ShouldClearHiddenAndVisibleNotificationsAndReportExactCount_WhenNotificationsExist()
    {
        // Arrange
        await SetupDatabase(53103);
        var db = IDbContext;
        db.Notifications.AddRange(
            new Notification
            {
                Id = 9004,
                Level = NotificationLevel.Information,
                Message = "visible",
                Hidden = false,
            },
            new Notification
            {
                Id = 9005,
                Level = NotificationLevel.Error,
                Message = "hidden",
                Hidden = true,
            }
        );
        await db.SaveChangesAsync(CancellationToken);

        var before = await db
            .Notifications.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Hidden })
            .ToListAsync(CancellationToken);
        before.ShouldBe([new { Id = 9004, Hidden = false }, new { Id = 9005, Hidden = true }]);

        Mock.Mock<ITelemetry>().Setup(x => x.NotificationsCleared(2)).Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync();

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);

        outcome.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<CountResponseDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count, response.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        response.Value.ShouldNotBeNull().Count.ShouldBe(2);

        (await db.Notifications.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldReturnEmptyCountAndReportNoOp_WhenNoNotificationsExist()
    {
        // Arrange
        await SetupDatabase(53104);
        var db = IDbContext;
        (await db.Notifications.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ITelemetry>().Setup(x => x.NotificationsCleared(0)).Verifiable(Times.Once());

        // Act
        var outcome = await TestEndpointHandleAsync();

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);

        outcome.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<CountResponseDTO>>(
                outcome.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        (response.IsSuccess, response.Errors.Count, response.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        response.Value.ShouldNotBeNull().Count.ShouldBe(0);

        (await db.Notifications.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ITelemetry>().Verify();
    }
}
