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

        var client = container.GetApiClient();
        await client.SignIn();

        // Every account is granted access to every seeded server and library before the refresh;
        // the unauthorized Plex response must revoke and remove all of them.
        var servers = container
            .DbContext.PlexAccountServers.Select(x => new { x.PlexAccountId, x.PlexServerId })
            .ToList();
        var libraries = container
            .DbContext.PlexAccountLibraries.Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToList();
        servers.Count.ShouldBe(plexAccountCount * plexServerCount);
        libraries.Count.ShouldBe(plexAccountCount * plexServerCount * plexLibraryCount);
        container.DbContext.PlexAccounts.Count(x => x.IsValidated).ShouldBe(plexAccountCount);
        container.DbContext.PlexLibraryAccessHistoryEvents.Count().ShouldBe(0);

        // Act
        var response = await client.GETAsync<
            RefreshPlexAccountAccessEndpoint,
            RefreshPlexAccountAccessEndpointRequest,
            ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
        >(new RefreshPlexAccountAccessEndpointRequest());

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = response.Result;
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var rapports = result.Value.ShouldNotBeNull();
        rapports.Select(x => x.PlexAccountId).Order().ShouldBe(servers.Select(x => x.PlexAccountId).Distinct().Order());
        foreach (var rapport in rapports)
        {
            rapport
                .Access.Select(x => x.PlexServerId)
                .Order()
                .ShouldBe(
                    servers.Where(x => x.PlexAccountId == rapport.PlexAccountId).Select(x => x.PlexServerId).Order()
                );
            foreach (var serverAccess in rapport.Access)
            {
                serverAccess.State.ShouldBe(PlexAccessState.Revoked);
                serverAccess.IsServerOffline.ShouldBeFalse();
                serverAccess
                    .LibraryAccess.Select(x => x.PlexLibraryId)
                    .Order()
                    .ShouldBe(
                        libraries
                            .Where(x =>
                                x.PlexAccountId == rapport.PlexAccountId && x.PlexServerId == serverAccess.PlexServerId
                            )
                            .Select(x => x.PlexLibraryId)
                            .Order()
                    );

                foreach (var libraryAccess in serverAccess.LibraryAccess)
                {
                    libraryAccess.State.ShouldBe(PlexAccessState.Revoked);
                    libraryAccess.PlexServerId.ShouldBe(serverAccess.PlexServerId);
                }
            }
        }

        container.DbContext.PlexAccountServers.Count().ShouldBe(0);
        container.DbContext.PlexAccountLibraries.Count().ShouldBe(0);
        container.DbContext.PlexAccounts.Count().ShouldBe(plexAccountCount);
        container
            .DbContext.PlexAccounts.Count(x =>
                !x.IsValidated && x.ValidatedAt == null && x.SubscriptionStatus == PlexSubscriptionStatus.Unknown
            )
            .ShouldBe(plexAccountCount);
        container.DbContext.PlexLibraryAccessHistoryEvents.Count().ShouldBe(0);
        container
            .DbContext.PlexServers.Select(x => x.Id)
            .Order()
            .ToList()
            .ShouldBe(servers.Select(x => x.PlexServerId).Distinct().Order());
        container
            .DbContext.PlexLibraries.Select(x => x.Id)
            .Order()
            .ToList()
            .ShouldBe(libraries.Select(x => x.PlexLibraryId).Distinct().Order());
    }
}
