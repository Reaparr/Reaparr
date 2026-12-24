using Moq.Contrib.HttpClient;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Reaparr.IntegrationTests;

public class RefreshPlexAccountAccessJobIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldRefreshExistingServers_WhenPlexListsAnOwnedDeviceWithANullAccessToken()
    {
        // Arrange
        var lastSeen = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        var queries = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var container = await CreateContainer(22771, config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexAccountCount = 1;
                x.PlexServerCount = 2;
                x.PlexServerConnectionPerServerCount = 1;
            };
            config.BaseMockHttpClientOptions = x =>
            {
                x.GenerateFromDatabase = true;
                x.PlexServerAccessCount = 0;
            };
            config.HttpClientOptions = (handler, db) =>
            {
                var account = db.PlexAccounts.Single();
                var devices = db.PlexServers.IncludeConnections().OrderBy(x => x.Id).ToList().ToPlexApiDTO();
                foreach (var device in devices)
                {
                    device.Provides = "server";
                    device.AccessToken = $"renewed-{device.ClientIdentifier}";
                    device.LastSeenAt = lastSeen;
                }

                // The normal fixture serializer omits nulls. Plex.tv sends an explicit null for Tautulli.
                var resources = JArray.Parse(JsonConvert.SerializeObject(devices, MockPlexApiJsonSerializer.Settings));
                var tautulli = resources[0].DeepClone();
                tautulli["clientIdentifier"] = "tautulli";
                tautulli["name"] = "Tautulli";
                tautulli["product"] = "Plex Web";
                tautulli["owned"] = true;
                tautulli["accessToken"] = JValue.CreateNull();
                tautulli["connections"] = new JArray();
                resources.Insert(1, tautulli);

                handler
                    .SetupRequest(HttpMethod.Get, "https://plex.tv/api/v2/user")
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                            FakePlexApiData
                                .GetPlexSignInResponse(new Seed(22772))
                                .Generate()
                                .ToJsonHttpResponse(request, HttpStatusCode.OK)
                    );
                handler
                    .SetupRequestAnyQuery(HttpMethod.Get, new Uri("https://plex.tv/api/v2/resources"))
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            request.RequestUri!.Host.ShouldBe("plex.tv");
                            request.Headers.GetValues("X-Plex-Token").Single().ShouldBe(account.GetAuthToken);
                            request.Headers.GetValues("X-Plex-Client-Identifier").Single().ShouldBe(account.ClientId);
                            queries.Add(string.Join('&', request.RequestUri.Query.TrimStart('?').Split('&').Order()));
                            return resources.ToJsonHttpResponse(request, HttpStatusCode.OK);
                        }
                    );
            };
        });
        var before = container.DbContext;
        var accountId = before.PlexAccounts.Single().Id;
        var servers = before.PlexServers.OrderBy(x => x.Id).ToList();
        servers.Count.ShouldBe(2);
        foreach (var server in servers)
            server.LastSeenAt.ShouldNotBe(lastSeen);
        var access = before.PlexAccountServers.OrderBy(x => x.PlexServerId).ToList();
        access.Select(x => (x.PlexAccountId, x.PlexServerId)).ShouldBe(servers.Select(x => (accountId, x.Id)));
        access.Select(x => x.AuthToken).ShouldBe(["FAKE_AUTH_TOKEN", "FAKE_AUTH_TOKEN"]);
        var scheduler = container.BackgroundJobScheduler;
        await scheduler.AddJob(
            JobBuilder
                .Create<MediaOverviewSnapshotJob>()
                .WithIdentity(MediaOverviewSnapshotJob.GetJobKey())
                .StoreDurably()
                .Build(),
            new AddJobOptions { Replace = true },
            CancellationToken
        );
        var key = RefreshPlexAccountAccessJob.GetJobKey();
        var updates = container.MockProgressHubService.JobStatusUpdateList;

        // Act
        await scheduler.ScheduleJob(
            JobBuilder.Create<RefreshPlexAccountAccessJob>().WithIdentity(key).Build(),
            TriggerBuilder.Create().ForJob(key).StartNow().Build(),
            cancellationToken: CancellationToken
        );
        await WaitForDatabaseConditionAsync(() =>
            updates.Any(x => x.JobType == JobTypes.RefreshPlexAccountAccessJob && x.Status != JobStatus.Started)
        );

        // Assert
        updates
            .Where(x => x.JobType == JobTypes.RefreshPlexAccountAccessJob)
            .Select(x => x.Status)
            .ShouldBe([JobStatus.Started, JobStatus.Completed]);
        queries.Order().ShouldBe(["", "includeHttps=1&includeIPv6=1&includeRelay=1"]);
        var after = container.DbContext;
        after
            .PlexServers.OrderBy(x => x.Id)
            .ToList()
            .Select(x => (x.Id, x.MachineIdentifier, x.LastSeenAt))
            .ShouldBe(servers.Select(x => (x.Id, x.MachineIdentifier, lastSeen)));
        after
            .PlexAccountServers.OrderBy(x => x.PlexServerId)
            .ToList()
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.AuthToken))
            .ShouldBe(servers.Select(x => (accountId, x.Id, $"renewed-{x.MachineIdentifier}")));
    }
}
