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
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldOnlyReadLibrariesFromTheMatchingServer_WhenTwoServersAdvertiseOneUrl(bool reverseOrder)
    {
        // Arrange
        var shared = FakeData.GetPlexServerConnections(new Seed(22458)).Generate();
        var probes = 0;
        var libraryTokens = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var container = await CreateContainer(22457, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 2;
                x.PlexServerConnectionPerServerCount = 0;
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
            config.HttpClientOptions = (handler, db) =>
            {
                var devices = db.PlexServers.OrderBy(x => x.Id).ToList().ToPlexApiDTO();
                var machineIdentifier = devices[1].ClientIdentifier;
                foreach (var device in devices)
                {
                    device.Provides = "server";
                    device.AccessToken = $"token-{device.ClientIdentifier}";
                    device.Connections = [shared.ToPlexApiDTO()];
                }
                if (reverseOrder)
                    devices.Reverse();
                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                            FakePlexApiData
                                .GetPlexSignInResponse(new Seed(22459))
                                .Generate()
                                .ToJsonHttpResponse(request, HttpStatusCode.OK)
                    );
                handler
                    .SetupRequestAnyQuery(HttpMethod.Get, new Uri("https://plex.tv/api/v2/resources"))
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                            devices.ToJsonHttpResponse(request, HttpStatusCode.OK)
                    );
                handler
                    .SetupRequest(HttpMethod.Get, $"{shared.Url}/identity")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            Interlocked.Increment(ref probes);
                            request.Headers.Contains("X-Plex-Token").ShouldBeFalse();
                            request.RequestUri!.Query.ShouldNotContain("X-Plex-Token");
                            return new { MediaContainer = new { machineIdentifier } }.ToJsonHttpResponse(
                                request,
                                HttpStatusCode.OK
                            );
                        }
                    );
                handler
                    .SetupRequest(HttpMethod.Get, request =>
                        request.RequestUri!.AbsolutePath == "/library/sections/all"
                    )
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            libraryTokens.Add(request.Headers.GetValues("X-Plex-Token").Single());
                            return new
                            {
                                MediaContainer = new { size = 0, Directory = Array.Empty<object>() },
                            }.ToJsonHttpResponse(request, HttpStatusCode.OK);
                        }
                    );
            };
        });
        using var client = container.GetApiClient();
        await client.SignIn();
        using var before = container.DbContext;
        var accountId = before.PlexAccounts.Single().Id;
        var servers = before.PlexServers.OrderBy(x => x.Id).ToList();
        servers.Count.ShouldBe(2);
        before.PlexAccountServers.Select(x => x.PlexServerId).Order().ToList().ShouldBe(servers.Select(x => x.Id));
        before.PlexServerConnections.Any().ShouldBeFalse();
        shared.PlexServerId = servers[1].Id;
        before.PlexServerConnections.Add(shared);
        await before.SaveChangesAsync(CancellationToken);
        var updates = container.MockProgressHubService.JobStatusUpdateList;

        // Act
        var response = await client.GETAsync<
            RefreshPlexAccountAccessEndpoint,
            RefreshPlexAccountAccessEndpointRequest,
            ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
        >(new RefreshPlexAccountAccessEndpointRequest(accountId));

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.ShouldBeEmpty();
        var report = response.Result.Value.ShouldNotBeNull().Single();
        report.PlexAccountId.ShouldBe(accountId);
        report
            .Access.OrderBy(x => x.PlexServerId)
            .Select(x => (x.PlexServerId, x.State))
            .ShouldBe(servers.Select(x => (x.Id, PlexAccessState.Updated)));
        await WaitForDatabaseConditionAsync(() =>
            updates.Count(x => x.JobType == JobTypes.InspectPlexServerJob && x.Status != JobStatus.Started) == 2
        );
        using var after = container.DbContext;
        var connections = after
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .OrderBy(x => x.PlexServerId)
            .ToList();
        connections.Select(x => (x.PlexServerId, x.Url)).ShouldBe(servers.Select(x => (x.Id, shared.Url)));
        connections[1].Id.ShouldBe(shared.Id);
        connections[0].LatestConnectionStatus.ShouldNotBeNull().IsSuccessful.ShouldBeFalse();
        connections[1].LatestConnectionStatus.ShouldNotBeNull().IsSuccessful.ShouldBeTrue();
        probes.ShouldBe(2);
        libraryTokens.ShouldBe([$"token-{servers[1].MachineIdentifier}"]);
        var inspections = updates.Where(x => x.JobType == JobTypes.InspectPlexServerJob).ToList();
        foreach (var server in servers)
        {
            var statuses = inspections.Where(x =>
                System
                    .Text.Json.JsonSerializer.Deserialize<InspectPlexServerJobUpdateDTO>(x.JsonString)!
                    .PlexServerIds.Single() == server.Id
            );
            statuses
                .Select(x => x.Status)
                .ShouldBe([JobStatus.Started, server.Id == servers[1].Id ? JobStatus.Completed : JobStatus.Failed]);
        }
    }

    [Test]
    [Arguments("bulk")]
    [Arguments("disabled")]
    [Arguments("missing")]
    public async Task ShouldRefreshOnlySelectedAccounts_WhenDisabledAccountSharesAccess(string selection)
    {
        var validations = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var container = await CreateContainer(22457, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 2;
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
            };
            config.HttpClientOptions = (handler, _) =>
                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            validations.Enqueue(request.Headers.GetValues("X-Plex-Token").Single());
                            return FakePlexApiData.GetPlexUnauthorizedResponseMessage(request);
                        }
                    );
        });
        using var client = container.GetApiClient();
        await client.SignIn();
        using var db = container.DbContext;
        var disabledId = await db.PlexAccounts.MaxAsync(x => x.Id, CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == disabledId)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);
        var accounts = await db.PlexAccounts.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        accounts.Select(x => (x.IsValidated, x.IsEnabled)).ShouldBe([(true, true), (true, false)]);
        accounts[1].GetAuthToken.ShouldNotBe(accounts[0].GetAuthToken);
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var target = selection switch
        {
            "bulk" => accounts[0],
            "disabled" => accounts[1],
            _ => null,
        };
        var requested = selection switch
        {
            "bulk" => 0,
            "disabled" => accounts[1].Id,
            _ => accounts[1].Id + 1,
        };
        var hub = (MockNotificationHubService)container.Resolve<INotificationHubService>();
        var previousRefreshes = hub.RefreshNotificationList.Count;

        var response = await client.GETAsync<
            RefreshPlexAccountAccessEndpoint,
            RefreshPlexAccountAccessEndpointRequest,
            ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
        >(new RefreshPlexAccountAccessEndpointRequest(requested));

        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (response.Result.StatusCode, response.Result.IsSuccess, response.Result.Errors.Count).ShouldBe((200, true, 0));
        var reports = response.Result.Value.ShouldNotBeNull();
        if (target is null)
        {
            reports.ShouldBeEmpty();
            validations.ShouldBeEmpty();
            hub.RefreshNotificationList.Skip(previousRefreshes).ShouldBeEmpty();
        }
        else
        {
            validations.ToArray().ShouldBe([target.GetAuthToken]);
            var report = reports.Single();
            (report.PlexAccountId, report.PlexAccountName).ShouldBe((target.Id, target.DisplayName));
            var revoked = report.Access.Single();
            (revoked.PlexServerId, revoked.State).ShouldBe((server.Id, PlexAccessState.Revoked));
            var lost = revoked.LibraryAccess.Single();
            (lost.PlexServerId, lost.PlexLibraryId, lost.State).ShouldBe(
                (server.Id, library.Id, PlexAccessState.Revoked)
            );
        }
        using var after = container.DbContext;
        var saved = await after.PlexAccounts.AsNoTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        saved
            .Select(x => (x.Id, x.IsEnabled, x.IsValidated, x.ValidatedAt))
            .ShouldBe(
                accounts.Select(x => (x.Id, x.IsEnabled, x.Id != target?.Id, x.Id == target?.Id ? null : x.ValidatedAt))
            );
        var survivors = accounts.Where(x => x.Id != target?.Id).ToList();
        var grants = await after.PlexAccountServers.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        grants.Select(x => (x.PlexAccountId, x.PlexServerId)).ShouldBe(survivors.Select(x => (x.Id, server.Id)));
        var links = await after.PlexAccountLibraries.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        links
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(survivors.Select(x => (x.Id, server.Id, library.Id)));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCancelQueuedSyncOnlyAfterLastGrantIsLost_WhenOneAccountIsRejected(bool shared)
    {
        // Arrange
        var validations = 0;
        using var container = await CreateContainer(22456, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = shared ? 2 : 1;
                x.PlexServerCount = 1;
                x.PlexMovieLibraryCount = 1;
                x.MovieCount = 2;
            };
            config.HttpClientOptions = (handler, _) =>
                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            Interlocked.Increment(ref validations);
                            return FakePlexApiData
                                .GetPlexUnauthorizedResponseMessage(request)
                                .ToJsonHttpResponse(request, HttpStatusCode.Unauthorized);
                        }
                    );
        });
        using var client = container.GetApiClient();
        await client.SignIn();
        using var db = container.DbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        accounts.Count.ShouldBe(shared ? 2 : 1);
        accounts.ShouldAllBe(x => x.IsValidated && x.IsEnabled);
        var target = accounts[0];
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        library.PlexServerId.ShouldBe(server.Id);
        var grants = await db.PlexAccountServers.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        grants.Select(x => (x.PlexAccountId, x.PlexServerId)).ShouldBe(accounts.Select(x => (x.Id, server.Id)));
        grants.ShouldAllBe(x => !string.IsNullOrWhiteSpace(x.AuthToken));
        var links = await db.PlexAccountLibraries.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        links
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(accounts.Select(x => (x.Id, server.Id, library.Id)));
        var movies = await db
            .PlexMovies.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.PlexLibraryId,
                x.Title,
            })
            .ToListAsync(CancellationToken);
        movies.Select(x => x.PlexLibraryId).ShouldBe([library.Id, library.Id]);
        var created = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = server.Id,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = created,
                ForceMediaRefresh = true,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        (await db.LibrarySyncJobQueues.SingleAsync(CancellationToken)).Status.ShouldBe(LibrarySyncJobStatus.Queued);
        var hub = (MockNotificationHubService)container.Resolve<INotificationHubService>();
        var previousRefreshes = hub.RefreshNotificationList.Count;

        // Act
        var response = await client.GETAsync<
            RefreshPlexAccountAccessEndpoint,
            RefreshPlexAccountAccessEndpointRequest,
            ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
        >(new RefreshPlexAccountAccessEndpointRequest(target.Id));

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.ShouldBeEmpty();
        var report = response.Result.Value.ShouldNotBeNull().Single();
        (report.PlexAccountId, report.PlexAccountName).ShouldBe((target.Id, target.DisplayName));
        var lost = report.Access.Single();
        (lost.PlexServerId, lost.State, lost.IsServerOffline, lost.LibraryRefreshFailed).ShouldBe(
            (server.Id, PlexAccessState.Revoked, false, false)
        );
        var row = lost.LibraryAccess.Single();
        (row.PlexServerId, row.PlexLibraryId, row.PlexLibraryName, row.State).ShouldBe(
            (server.Id, library.Id, library.Name, PlexAccessState.Revoked)
        );
        validations.ShouldBe(1);
        using var after = container.DbContext;
        var saved = await after.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        saved.Select(x => (x.Id, x.IsValidated)).ShouldBe(accounts.Select(x => (x.Id, x.Id != target.Id)));
        saved[0].ValidatedAt.ShouldBeNull();
        var remaining = await after.PlexAccountServers.ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.AuthToken))
            .ShouldBe(grants.Skip(1).Select(x => (x.PlexAccountId, x.PlexServerId, x.AuthToken)));
        var retained = await after.PlexAccountLibraries.ToListAsync(CancellationToken);
        retained
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(links.Skip(1).Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId)));
        (await after.PlexLibraryAccessHistoryEvents.AnyAsync(CancellationToken)).ShouldBeFalse();
        (
            await after
                .PlexMovies.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PlexLibraryId,
                    x.Title,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(movies);
        var queue = await after.LibrarySyncJobQueues.SingleAsync(CancellationToken);
        (queue.PlexServerId, queue.PlexLibraryId, queue.CreatedAt, queue.ForceMediaRefresh).ShouldBe(
            (server.Id, library.Id, created, true)
        );
        queue.Status.ShouldBe(shared ? LibrarySyncJobStatus.Queued : LibrarySyncJobStatus.Cancelled);
        queue.CompletedAt.HasValue.ShouldBe(!shared);
        queue.StartedAt.ShouldBeNull();
        queue.ErrorMessage.ShouldBeNull();
        container
            .MockProgressHubService.JobStatusUpdateList.Where(x => x.JobType == JobTypes.LibrarySyncJob)
            .ShouldBeEmpty();
        var refreshes = hub.RefreshNotificationList.Skip(previousRefreshes).ToList();
        refreshes.Count(x => x == RefreshDataType.PlexLibrarySyncStatus).ShouldBe(shared ? 0 : 1);
        refreshes
            .Where(x => x is RefreshDataType.PlexAccount or RefreshDataType.PlexLibrary)
            .ShouldBe([RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary]);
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
