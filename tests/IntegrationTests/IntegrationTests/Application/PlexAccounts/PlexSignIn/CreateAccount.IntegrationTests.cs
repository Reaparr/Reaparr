namespace Reaparr.IntegrationTests;

public class CreateAccountIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(HttpStatusCode.OK, JobStatus.Completed)]
    [Arguments(HttpStatusCode.Forbidden, JobStatus.Failed)]
    public async Task ShouldKeepAccountAndServerWithoutSync_WhenSectionsAreEmptyOrRejected(
        HttpStatusCode sectionStatus,
        JobStatus expectedStatus
    )
    {
        // Arrange
        var seed = new Seed(236234);
        var syncCount = 0;

        using var container = await CreateContainer(seed.Next(), config =>
        {
            config.DatabaseOptions = x =>
            {
                // Start from an empty database
                x.PlexServerCount = 0;
                x.PlexMovieLibraryCount = 0;
                x.PlexAccountCount = 0;
                x.PlexServerConnectionPerServerCount = 1;
            };

            config.BaseMockHttpClientOptions = x =>
            {
                x.PlexServerAccessCount = 1;
                x.MovieLibraryCount = sectionStatus == HttpStatusCode.OK ? 0 : 1;
                x.SetLibrarySectionsResponse = sectionStatus;
            };

            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor()
                            .Intercept<QueueLibrarySyncJobCommand, Result>(
                                (_, _) =>
                                {
                                    Interlocked.Increment(ref syncCount);
                                    return Task.FromResult(Result.Ok());
                                }
                            )
                            .Intercept<QueueMediaOverviewRebuildCommand, Result>((_, _) => Task.FromResult(Result.Ok()))
                    )
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
        });

        var plexAccount = FakeData.GetPlexAccount(4347564).Generate();
        var plexAccountDTO = new CreatePlexAccountEndpointRequest
        {
            DisplayName = plexAccount.DisplayName,
            Username = plexAccount.Username,
            Password = plexAccount.Password,
            IsEnabled = plexAccount.IsEnabled,
            IsMain = plexAccount.IsMain,
            IsValidated = plexAccount.IsValidated,
            ValidatedAt = plexAccount.ValidatedAt,
            SubscriptionStatus = plexAccount.SubscriptionStatus,
            Uuid = plexAccount.Uuid,
            PlexId = plexAccount.PlexId,
            Email = plexAccount.Email,
            Title = plexAccount.Title,
            ClientId = plexAccount.ClientId,
            Is2Fa = plexAccount.Is2Fa,
            CustomAuthenticationToken = plexAccount.CustomAuthenticationToken,
            AuthenticationToken = plexAccount.AuthenticationToken,
        };

        using var client = container.GetApiClient();
        await client.SignIn();
        using var before = container.DbContext;
        (await before.PlexAccounts.AnyAsync()).ShouldBeFalse();
        (await before.PlexServers.IgnoreQueryFilters().AnyAsync()).ShouldBeFalse();
        (await before.PlexLibraries.IgnoreQueryFilters().AnyAsync()).ShouldBeFalse();

        // Act
        var response = await client.POSTAsync<
            CreatePlexAccountEndpoint,
            CreatePlexAccountEndpointRequest,
            ResultDTO<PlexAccountDTO>
        >(plexAccountDTO);
        response.Response.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Account creation completes before the asynchronous inspection.
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        response.Result.Errors.Count.ShouldBe(0);
        var created = response.Result.Value.ShouldNotBeNull();
        created.Uuid.ShouldBe(plexAccountDTO.Uuid);
        var updates = container.MockProgressHubService.JobStatusUpdateList;
        await WaitForDatabaseConditionAsync(
            () => updates.Any(x => x.JobType == JobTypes.InspectPlexServerJob && x.Status != JobStatus.Started),
            maxRetries: 60,
            delayMs: 250
        );

        // Assert
        using var db = container.DbContext;
        var account = await db.PlexAccounts.SingleAsync();
        (account.Id, account.Uuid, account.IsValidated).ShouldBe((created.Id, plexAccountDTO.Uuid, true));
        var server = await db.PlexServers.IgnoreQueryFilters().SingleAsync();
        var access = await db.PlexAccountServers.SingleAsync();
        (access.PlexAccountId, access.PlexServerId).ShouldBe((created.Id, server.Id));
        (await db.PlexLibraries.IgnoreQueryFilters().AnyAsync()).ShouldBeFalse();
        (await db.PlexAccountLibraries.AnyAsync()).ShouldBeFalse();
        (await db.PlexLibraryAccessHistoryEvents.AnyAsync()).ShouldBeFalse();
        (await db.LibrarySyncJobQueues.AnyAsync()).ShouldBeFalse();
        syncCount.ShouldBe(0);
        updates.ShouldNotContain(x => x.JobType == JobTypes.LibrarySyncJob);
        var inspections = updates.Where(x => x.JobType == JobTypes.InspectPlexServerJob).ToArray();
        inspections.Select(x => x.Status).ShouldBe([JobStatus.Started, expectedStatus]);
        inspections[1].Id.ShouldBe(inspections[0].Id);
        var requests = container
            .Resolve<Mock<HttpMessageHandler>>()
            .Invocations.SelectMany(x => x.Arguments.OfType<HttpRequestMessage>())
            .ToList();
        requests
            .Count(x => x.Method == HttpMethod.Get && x.RequestUri!.AbsolutePath == "/api/v2/resources")
            .ShouldBe(2);
        var sections = requests.Single(x =>
            x.RequestUri!.AbsolutePath is "/library/sections" or "/library/sections/all"
        );
        sections.Method.ShouldBe(HttpMethod.Get);
        var connections = await db.PlexServerConnections.Where(x => x.PlexServerId == server.Id).ToListAsync();
        connections.ShouldContain(x => new Uri(x.Url).Authority == sections.RequestUri!.Authority);
    }
}
