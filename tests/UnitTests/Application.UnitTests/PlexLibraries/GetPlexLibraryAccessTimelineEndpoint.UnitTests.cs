namespace Reaparr.Application.UnitTests;

public class GetPlexLibraryAccessTimelineEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<GetPlexLibraryAccessTimelineEndpoint, PlexLibraryAccessTimelineDTO>
{
    [Test]
    public async Task ShouldReturnAllEventsButOnlyLatestGrants_WhenAccountsAndTimestampsOverlap()
    {
        // Arrange
        await SetupDatabase(55015);
        using var db = IDbContext;
        var day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var run = Guid.Parse("00000000-0000-0000-0000-000000005515");
        var events = new[]
        {
            (Id: 101, Account: 1, Offset: 0, State: PlexAccessState.Granted),
            (Id: 105, Account: 1, Offset: 2, State: PlexAccessState.Granted),
            (Id: 104, Account: 1, Offset: 2, State: PlexAccessState.Revoked),
            (Id: 109, Account: 1, Offset: 1, State: PlexAccessState.Revoked),
            (Id: 102, Account: 2, Offset: 0, State: PlexAccessState.Granted),
            (Id: 103, Account: 2, Offset: 0, State: PlexAccessState.Revoked),
        };
        db.PlexLibraryAccessHistoryEvents.AddRange(
            events.Select(e => new PlexLibraryAccessHistoryEvent
            {
                Id = e.Id,
                PlexServerId = 1,
                PlexLibraryId = 7,
                PlexAccountId = e.Account,
                PlexAccountNameSnapshot = $"Account {e.Account}",
                PlexServerNameSnapshot = "Server",
                PlexLibraryNameSnapshot = "Library",
                CreatedAt = day.AddDays(e.Offset),
                State = e.State,
                RefreshRunId = run,
            })
        );
        await db.SaveChangesAsync(CancellationToken);

        // Act
        var outcome = await TestEndpointHandleAsync();

        // Assert
        outcome.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var body = outcome.Endpoint.HttpContext.Response.Body;
        body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<PlexLibraryAccessTimelineDTO>>(
                body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        var timeline = response.Value.ShouldNotBeNull();
        timeline
            .Events.Select(x => (x.Id, x.PlexAccountId, x.CreatedAt, x.State, x.RefreshRunId))
            .OrderBy(x => x.Id)
            .ShouldBe(events.Select(e => (e.Id, e.Account, day.AddDays(e.Offset), e.State, run)).OrderBy(e => e.Id));
        var server = timeline.CurrentState.Single();
        (server.PlexServerId, server.PlexServerName).ShouldBe((1, "Server"));
        var library = server.Libraries.Single();
        (library.PlexAccountId, library.PlexAccountName, library.PlexLibraryId, library.PlexLibraryName).ShouldBe(
            (1, "Account 1", 7, "Library")
        );
        (library.GrantedAt, library.LastChangedAt).ShouldBe(
            (new DateTimeOffset(day.AddDays(2)), new DateTimeOffset(day.AddDays(2)))
        );
    }
}
