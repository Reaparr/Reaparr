using Moq.Contrib.HttpClient;

namespace Reaparr.IntegrationTests;

public class RefreshPlexAccountAccessEndpointIntegrationTestsIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldInspectAndSyncNewlyGrantedServer_WhenExistingAccountRefreshes()
    {
        using var container = await CreateContainer(new Seed(22454), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 0;
                x.PlexMovieLibraryCount = 0;
            };
            config.BaseMockHttpClientOptions = x =>
            {
                x.PlexServerAccessCount = 1;
                x.MovieLibraryCount = 1;
                x.MoviesPerLibraryCount = 3;
            };
            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor().Intercept<QueueMediaOverviewRebuildCommand, Result>(
                            (_, _) => Task.FromResult(Result.Ok())
                        )
                    )
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
            config.HttpClientOptions = (handler, _) =>
                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                            FakePlexApiData
                                .GetPlexSignInResponse(new Seed(22455))
                                .Generate()
                                .ToJsonHttpResponse(request, HttpStatusCode.OK)
                    );
        });
        var client = container.GetApiClient();
        await client.SignIn();
        var accountId = container.DbContext.PlexAccounts.Single().Id;
        container.DbContext.PlexAccountServers.Any().ShouldBeFalse();
        container.DbContext.PlexLibraries.Any().ShouldBeFalse();

        var response = await client.GETAsync<
            RefreshPlexAccountAccessEndpoint,
            RefreshPlexAccountAccessEndpointRequest,
            ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
        >(new RefreshPlexAccountAccessEndpointRequest(accountId));

        response.Result.Errors.Select(x => x.Message).ShouldBeEmpty();
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var grant = response.Result.Value.ShouldNotBeNull().Single().Access.Single();
        grant.State.ShouldBe(PlexAccessState.Granted);
        grant.IsServerOffline.ShouldBeFalse();
        await WaitForDatabaseConditionAsync(
            () =>
                container
                    .MockProgressHubService.JobStatusUpdateList.ToList()
                    .Any(x => x.JobType == JobTypes.LibrarySyncJob && x.Status == JobStatus.Completed),
            maxRetries: 60,
            delayMs: 250
        );
        var db = container.DbContext;
        db.PlexAccountServers.Single().PlexServerId.ShouldBe(grant.PlexServerId);
        db.PlexServerConnections.Any(x =>
                x.PlexServerId == grant.PlexServerId && x.LatestConnectionStatus!.IsSuccessful
            )
            .ShouldBeTrue();
        var access = db.PlexAccountLibraries.Single();
        (access.PlexAccountId, access.PlexServerId).ShouldBe((accountId, grant.PlexServerId));
        db.PlexMovies.Select(x => x.PlexLibraryId)
            .ToList()
            .ShouldBe([access.PlexLibraryId, access.PlexLibraryId, access.PlexLibraryId]);
        var updates = container.MockProgressHubService.JobStatusUpdateList.ToList();
        foreach (var job in new[] { JobTypes.InspectPlexServerJob, JobTypes.LibrarySyncJob })
        {
            updates.Count(x => x.JobType == job && x.Status == JobStatus.Started).ShouldBe(1);
            updates.Count(x => x.JobType == job && x.Status == JobStatus.Completed).ShouldBe(1);
        }
    }

    [Test]
    public async Task ShouldRefreshAccessPlexAccountAndNot500_WhenAPlexAccountIsUnauthorized()
    {
        // Arrange
        var plexAccountCount = 2;
        var plexServerCount = 5;
        var plexLibraryCount = 5;
        var seed = new Seed(22453);
        using var container = await CreateContainer(seed, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = plexAccountCount;
                x.PlexServerCount = plexServerCount;
                x.PlexMovieLibraryCount = plexLibraryCount;
            };
            config.BaseMockHttpClientOptions = x =>
            {
                x.PlexServerAccessCount = plexServerCount;
                x.MovieLibraryCount = plexLibraryCount;
                x.MoviesPerLibraryCount = 25;
                x.SetServerResourcesResponse = HttpStatusCode.Unauthorized;
            };
            config.HttpClientOptions = (handler, _) =>
            {
                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage req, CancellationToken _) =>
                            FakePlexApiData
                                .GetPlexUnauthorizedResponseMessage(req)
                                .ToJsonHttpResponse(req, HttpStatusCode.Unauthorized)
                    );
            };
        });

        // Act
        var client = container.GetApiClient();
        await client.SignIn();

        var response = await client.GETAsync<
            RefreshPlexAccountAccessEndpoint,
            RefreshPlexAccountAccessEndpointRequest,
            ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
        >(new RefreshPlexAccountAccessEndpointRequest());

        // Assert
        var result = response.Result;
        result.StatusCode.ShouldBe(200);
        var rapports = result.Value.ShouldNotBeNull();
        rapports.Count.ShouldBe(plexAccountCount);

        foreach (var rapport in rapports)
        {
            rapport.Access.Count.ShouldBe(plexServerCount);
            foreach (var serverAccess in rapport.Access)
            {
                serverAccess.State.ShouldBe(PlexAccessState.Revoked);
                serverAccess.IsServerOffline.ShouldBeFalse();
                serverAccess.LibraryAccess.Count.ShouldBe(plexLibraryCount);

                foreach (var libraryAccess in serverAccess.LibraryAccess)
                {
                    libraryAccess.State.ShouldBe(PlexAccessState.Revoked);
                    libraryAccess.PlexServerId.ShouldBe(serverAccess.PlexServerId);
                }
            }
        }

        container.DbContext.PlexAccountServers.ToList().Count.ShouldBe(0);
        container.DbContext.PlexAccountLibraries.ToList().Count.ShouldBe(0);
    }
}
