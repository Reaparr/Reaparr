using System.Collections.Concurrent;
using System.Text.Json;

namespace Reaparr.IntegrationTests;

public class CreatePlexAccountEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldCreatePlexAccountAndInspectServers_WhenValidDataProvided()
    {
        // Arrange
        var seed = new Seed(236234);
        const int libraryCount = 3;
        var syncs = new ConcurrentQueue<QueueLibrarySyncJobCommand>();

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
                x.MovieLibraryCount = libraryCount;
            };

            config.OverrideServices = builder =>
                builder
                    .Register(_ =>
                        new FakeCommandExecutor()
                            .Intercept<QueueLibrarySyncJobCommand, Result>(
                                (command, _) =>
                                {
                                    syncs.Enqueue(command);
                                    return Task.FromResult(Result.Ok());
                                }
                            )
                            .Intercept<QueueMediaOverviewRebuildCommand, Result>((_, _) => Task.FromResult(Result.Ok()))
                    )
                    .As<ICommandExecutor>()
                    .InstancePerDependency();
        });

        var plexAccount = FakeData.GetPlexAccount(4347564).Generate();
        var request = new CreatePlexAccountEndpointRequest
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
        >(request);

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Errors.Count.ShouldBe(0);
        var created = response.Result.Value.ShouldNotBeNull();
        (created.Uuid, created.Username, created.ClientId).ShouldBe((request.Uuid, request.Username, request.ClientId));
        created.PlexServerAccess.ShouldBeEmpty();
        created.PlexLibraryAccess.ShouldBeEmpty();

        var updates = container.MockProgressHubService.JobStatusUpdateList;
        await WaitForDatabaseConditionAsync(
            () => updates.Any(x => x.JobType == JobTypes.InspectPlexServerJob && x.Status != JobStatus.Started),
            maxRetries: 60,
            delayMs: 250
        );
        using var db = container.DbContext;
        var account = await db.PlexAccounts.SingleAsync();
        (account.Id, account.Uuid, account.IsValidated).ShouldBe((created.Id, request.Uuid, true));
        (account.DisplayName, account.Username, account.Password).ShouldBe(
            (request.DisplayName, request.Username, request.Password)
        );
        var server = await db.PlexServers.IgnoreQueryFilters().SingleAsync();
        server.MachineIdentifier.ShouldNotBeEmpty();
        var grant = await db.PlexAccountServers.SingleAsync();
        (grant.PlexAccountId, grant.PlexServerId).ShouldBe((account.Id, server.Id));
        grant.AuthToken.ShouldNotBeNullOrEmpty();
        (
            await db.PlexServerConnections.AnyAsync(x =>
                x.PlexServerId == server.Id && x.LatestConnectionStatus!.IsSuccessful
            )
        ).ShouldBeTrue();
        var libraries = await db.PlexLibraries.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync();
        libraries.Count.ShouldBe(libraryCount);
        libraries.ShouldAllBe(x => x.PlexServerId == server.Id && x.Type == PlexMediaType.Movie);
        libraries.Select(x => x.Uuid).Distinct().Count().ShouldBe(libraryCount);
        var links = await db.PlexAccountLibraries.OrderBy(x => x.PlexLibraryId).ToListAsync();
        links
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId, x.IsLibraryOwned))
            .ShouldBe(libraries.Select(x => (account.Id, server.Id, x.Id, grant.IsServerOwned)));
        var sync = syncs.Single();
        sync.PlexLibraryIds.Order().ShouldBe(libraries.Select(x => x.Id));
        sync.CancelledLibraryIdsToResume.ShouldNotBeNull().Order().ShouldBe(libraries.Select(x => x.Id));
        (sync.ForceLibrarySync, sync.ForceMediaRefresh).ShouldBe((false, false));
        var inspections = updates.Where(x => x.JobType == JobTypes.InspectPlexServerJob).ToArray();
        inspections.Select(x => x.Status).ShouldBe([JobStatus.Started, JobStatus.Completed]);
        inspections[0].Id.ShouldNotBeEmpty();
        inspections[1].Id.ShouldBe(inspections[0].Id);
        foreach (var update in inspections)
            JsonSerializer
                .Deserialize<InspectPlexServerJobUpdateDTO>(update.JsonString)
                .ShouldNotBeNull()
                .PlexServerIds.ShouldBe([server.Id]);
        var notifications = (MockNotificationHubService)container.Resolve<INotificationHubService>();
        notifications.AccountsWithoutServers.ShouldBeEmpty();
        notifications.FailedServerDiscoveries.ShouldBeEmpty();
        notifications
            .RefreshNotificationList.Where(x => x is RefreshDataType.PlexAccount or RefreshDataType.PlexLibrary)
            .ShouldBe([RefreshDataType.PlexAccount, RefreshDataType.PlexLibrary]);
    }

    [Test]
    public async Task ShouldReturn400_WhenUsernameAlreadyExists()
    {
        // Arrange
        var seed = new Seed(78901);
        using var container = await CreateContainer(seed.Next(), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexAccountCount = 1; // Pre-create one account
            };
        });

        // Get the existing account from the database
        var existingAccount = await container.DbContext.PlexAccounts.FirstAsync(CancellationToken);

        // Create request with the same username
        var plexAccount = FakeData.GetPlexAccount(seed.Next()).Generate();
        var request = new CreatePlexAccountEndpointRequest
        {
            DisplayName = plexAccount.DisplayName,
            Username = existingAccount.Username, // Use existing username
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

        // Act
        var client = container.GetApiClient();
        await client.SignIn();
        var response = await client.POSTAsync<
            CreatePlexAccountEndpoint,
            CreatePlexAccountEndpointRequest,
            ResultDTO<PlexAccountDTO>
        >(request);

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Result.IsSuccess.ShouldBeFalse();
        response.Result.Errors.ShouldNotBeEmpty();
        response.Result.Errors[0].Message.ShouldContain("username");
        response.Result.Errors[0].Message.ShouldContain("already existing");

        // Ensure no additional account was created
        container.DbContext.PlexAccounts.Count().ShouldBe(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturn400_WhenUuidAlreadyExists(bool tokenOnly)
    {
        // Arrange
        var seed = new Seed(45678);
        using var container = await CreateContainer(seed.Next(), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexAccountCount = 1; // Pre-create one account
            };
        });

        using var db = container.DbContext;
        var existingAccount = await db.PlexAccounts.SingleAsync(CancellationToken);
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        grant.PlexAccountId.ShouldBe(existingAccount.Id);
        var plexAccount = FakeData.GetPlexAccount(seed.Next()).Generate();
        plexAccount.Username.ShouldNotBe(existingAccount.Username);
        var request = new CreatePlexAccountEndpointRequest
        {
            DisplayName = plexAccount.DisplayName,
            Username = tokenOnly ? string.Empty : plexAccount.Username,
            Password = tokenOnly ? string.Empty : plexAccount.Password,
            IsEnabled = plexAccount.IsEnabled,
            IsMain = plexAccount.IsMain,
            IsValidated = plexAccount.IsValidated,
            ValidatedAt = plexAccount.ValidatedAt,
            SubscriptionStatus = plexAccount.SubscriptionStatus,
            Uuid = existingAccount.Uuid,
            PlexId = plexAccount.PlexId,
            Email = plexAccount.Email,
            Title = plexAccount.Title,
            ClientId = plexAccount.ClientId,
            Is2Fa = plexAccount.Is2Fa,
            CustomAuthenticationToken = tokenOnly ? "custom-token" : string.Empty,
            AuthenticationToken = tokenOnly ? string.Empty : plexAccount.AuthenticationToken,
        };
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var response = await client.POSTAsync<
            CreatePlexAccountEndpoint,
            CreatePlexAccountEndpointRequest,
            ResultDTO<PlexAccountDTO>
        >(request);

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Result.IsSuccess.ShouldBeFalse();
        response.Result.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        response.Result.Value.ShouldBeNull();
        var message = response.Result.Errors.Single().Message;
        message.ShouldContain("UUID");
        message.ShouldContain("already exists");
        message.ShouldNotContain("{plexAccount.Uuid}");
        using var after = container.DbContext;
        var saved = await after.PlexAccounts.SingleAsync(CancellationToken);
        (saved.Id, saved.Uuid, saved.Username, saved.GetAuthToken).ShouldBe(
            (existingAccount.Id, existingAccount.Uuid, existingAccount.Username, existingAccount.GetAuthToken)
        );
        var retained = await after.PlexAccountServers.SingleAsync(CancellationToken);
        (retained.PlexAccountId, retained.PlexServerId).ShouldBe((existingAccount.Id, grant.PlexServerId));
        container.MockProgressHubService.JobStatusUpdateList.ShouldNotContain(x =>
            x.JobType == JobTypes.InspectPlexServerJob
        );
    }

    [Test]
    public async Task ShouldReturn400_WhenValidationFails()
    {
        // Arrange
        var seed = new Seed(12345);
        using var container = await CreateContainer(seed.Next());

        var request = new CreatePlexAccountEndpointRequest
        {
            DisplayName = "", // Invalid - empty
            Username = "",
            Password = "",
            IsEnabled = false,
            IsMain = false,
            IsValidated = false, // Invalid - should be true
            ValidatedAt = null, // Invalid - should not be null
            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
            Uuid = "",
            PlexId = 0,
            Email = "",
            Title = "",
            ClientId = "",
            Is2Fa = false,
            CustomAuthenticationToken = "",
            AuthenticationToken = "",
        };

        // Act
        var client = container.GetApiClient();
        await client.SignIn();

        // Use PostAsync directly to get raw HTTP response
        var content = new StringContent(
            JsonSerializer.Serialize(request),
            System.Text.Encoding.UTF8,
            "application/json"
        );
        var httpResponse = await client.PostAsync(ApiRoutes.PlexAccountController + "/", content, CancellationToken);

        // Assert
        httpResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Read the response body to verify it contains validation errors
        var responseBody = await httpResponse.Content.ReadAsStringAsync(CancellationToken);
        responseBody.ShouldNotBeNullOrEmpty();
        responseBody.ShouldContain("errors"); // FastEndpoints validation response contains errors

        // Ensure no account was created
        container.DbContext.PlexAccounts.Count().ShouldBe(0);
    }

    [Test]
    public async Task ShouldUseProvidedClientId_WhenProvided()
    {
        // Arrange
        var seed = new Seed(55555);
        var expectedClientId = Guid.NewGuid().ToString();
        using var container = await CreateContainer(seed.Next(), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 0;
                x.PlexAccountCount = 0;
            };

            config.BaseMockHttpClientOptions = x =>
            {
                x.PlexServerAccessCount = 0; // No servers to inspect
            };
        });

        var plexAccount = FakeData.GetPlexAccount(seed.Next()).Generate();
        var request = new CreatePlexAccountEndpointRequest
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
            ClientId = expectedClientId, // Provide specific ClientId
            Is2Fa = plexAccount.Is2Fa,
            CustomAuthenticationToken = plexAccount.CustomAuthenticationToken,
            AuthenticationToken = plexAccount.AuthenticationToken,
        };

        // Act
        var client = container.GetApiClient();
        await client.SignIn();
        var response = await client.POSTAsync<
            CreatePlexAccountEndpoint,
            CreatePlexAccountEndpointRequest,
            ResultDTO<PlexAccountDTO>
        >(request);

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Value.ShouldNotBeNull();
        response.Result.Value.ClientId.ShouldBe(expectedClientId);

        // Verify in database
        var plexAccountDb = await container.DbContext.PlexAccounts.FirstAsync(CancellationToken);
        plexAccountDb.ClientId.ShouldBe(expectedClientId);
    }

    [Test]
    [Arguments(PlexSubscriptionStatus.PlexPass)]
    [Arguments(PlexSubscriptionStatus.RemoteWatchPass)]
    [Arguments(PlexSubscriptionStatus.None)]
    public async Task ShouldPersistSubscriptionWithoutRevalidating_WhenUsingAuthTokenMode(PlexSubscriptionStatus status)
    {
        // Arrange
        var seed = new Seed(99999);
        using var container = await CreateContainer(seed.Next(), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 0;
                x.PlexAccountCount = 0;
            };

            config.BaseMockHttpClientOptions = x =>
            {
                x.PlexServerAccessCount = 0;
            };
        });

        using var before = container.DbContext;
        (await before.PlexAccounts.AnyAsync(CancellationToken)).ShouldBeFalse();
        var plexAccount = FakeData.GetPlexAccount(seed.Next()).Generate();
        var request = new CreatePlexAccountEndpointRequest
        {
            DisplayName = plexAccount.DisplayName,
            Username = plexAccount.Username,
            Password = string.Empty,
            IsEnabled = plexAccount.IsEnabled,
            IsMain = plexAccount.IsMain,
            IsValidated = plexAccount.IsValidated,
            ValidatedAt = plexAccount.ValidatedAt,
            SubscriptionStatus = status,
            Uuid = plexAccount.Uuid,
            PlexId = plexAccount.PlexId,
            Email = plexAccount.Email,
            Title = plexAccount.Title,
            ClientId = plexAccount.ClientId,
            Is2Fa = plexAccount.Is2Fa,
            CustomAuthenticationToken = "custom-token-12345",
            AuthenticationToken = string.Empty,
        };

        // Act
        var client = container.GetApiClient();
        await client.SignIn();
        var response = await client.POSTAsync<
            CreatePlexAccountEndpoint,
            CreatePlexAccountEndpointRequest,
            ResultDTO<PlexAccountDTO>
        >(request);

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Value.ShouldNotBeNull();
        response.Result.Errors.ShouldBeEmpty();
        response.Result.Value.CustomAuthenticationToken.ShouldBe(request.CustomAuthenticationToken);
        response.Result.Value.AuthenticationToken.ShouldBeEmpty();
        response.Result.Value.SubscriptionStatus.ShouldBe(status);
        response.Result.Value.ValidatedAt.ShouldBe(request.ValidatedAt);
        container
            .Resolve<Mock<HttpMessageHandler>>()
            .Invocations.SelectMany(x => x.Arguments.OfType<HttpRequestMessage>())
            .ShouldNotContain(x => x.Method == HttpMethod.Get && x.RequestUri!.AbsolutePath == "/api/v2/user");

        using var after = container.DbContext;
        var plexAccountDb = await after.PlexAccounts.SingleAsync(CancellationToken);
        plexAccountDb.SubscriptionStatus.ShouldBe(status);
        plexAccountDb.ValidatedAt.ShouldBe(request.ValidatedAt);
        plexAccountDb.Id.ShouldBe(response.Result.Value.Id);
        plexAccountDb.GetAuthToken.ShouldBe(request.CustomAuthenticationToken);
        plexAccountDb.AuthenticationToken.ShouldBeEmpty();
        plexAccountDb.Username.ShouldBe(request.Username);
        plexAccountDb.Password.ShouldBeEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnCreatedAccount_WhenDiscoveryIsEmptyOrFails(bool discoveryFails)
    {
        // Arrange
        var seed = new Seed(33333);
        var queries = new ConcurrentBag<string>();
        using var container = await CreateContainer(seed.Next(), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 0;
                x.PlexAccountCount = 0;
            };

            config.HttpClientOptions = (handler, _) =>
                handler
                    .SetupRequestAnyQuery(HttpMethod.Get, new Uri("https://plex.tv/api/v2/resources"))
                    .ReturnsAsync(
                        (HttpRequestMessage request, CancellationToken _) =>
                        {
                            queries.Add(string.Join('&', request.RequestUri!.Query.TrimStart('?').Split('&').Order()));
                            return discoveryFails
                                ? new { error = "Discovery failed" }.ToJsonHttpResponse(
                                    request,
                                    HttpStatusCode.BadRequest
                                )
                                : Array.Empty<string>().ToJsonHttpResponse(request, HttpStatusCode.OK);
                        }
                    );
        });

        using var before = container.DbContext;
        (await before.PlexAccounts.AnyAsync()).ShouldBeFalse();
        (await before.PlexServers.IgnoreQueryFilters().AnyAsync()).ShouldBeFalse();
        var plexAccount = FakeData.GetPlexAccount(seed.Next()).Generate();
        var request = new CreatePlexAccountEndpointRequest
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

        // Act
        var client = container.GetApiClient();
        await client.SignIn();
        var response = await client.POSTAsync<
            CreatePlexAccountEndpoint,
            CreatePlexAccountEndpointRequest,
            ResultDTO<PlexAccountDTO>
        >(request);

        // Assert
        response.Response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Result.IsSuccess.ShouldBeTrue();
        response.Result.Value.ShouldNotBeNull();
        response.Result.Errors.ShouldBeEmpty();
        response.Result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        response.Result.Value.DisplayName.ShouldBe(request.DisplayName);
        response.Result.Value.Username.ShouldBe(request.Username);
        response.Result.Value.Email.ShouldBe(request.Email);
        response.Result.Value.Uuid.ShouldBe(request.Uuid);
        response.Result.Value.PlexId.ShouldBe(request.PlexId);
        response.Result.Value.IsEnabled.ShouldBe(request.IsEnabled);
        response.Result.Value.IsValidated.ShouldBe(request.IsValidated);
        response.Result.Value.IsMain.ShouldBe(request.IsMain);
        response.Result.Value.Is2Fa.ShouldBe(request.Is2Fa);
        response.Result.Value.Id.ShouldBeGreaterThan(0);

        var notifications = (MockNotificationHubService)container.Resolve<INotificationHubService>();
        await WaitForDatabaseConditionAsync(() =>
            notifications.AccountsWithoutServers.Count > 0 || notifications.FailedServerDiscoveries.Count > 0
        );
        queries.Order().ShouldBe(["", "includeHttps=1&includeIPv6=1&includeRelay=1"]);
        var accountId = response.Result.Value.Id;
        notifications.FailedServerDiscoveries.ToArray().ShouldBe(discoveryFails ? [accountId] : Array.Empty<int>());
        notifications.AccountsWithoutServers.ToArray().ShouldBe(discoveryFails ? Array.Empty<int>() : [accountId]);
        using var after = container.DbContext;
        var saved = await after.PlexAccounts.SingleAsync();
        (saved.Id, saved.Uuid).ShouldBe((accountId, request.Uuid));
        (await after.PlexAccountServers.AnyAsync()).ShouldBeFalse();
        (await after.PlexServers.IgnoreQueryFilters().AnyAsync()).ShouldBeFalse();
        container.MockProgressHubService.JobStatusUpdateList.ShouldNotContain(x =>
            x.JobType == JobTypes.InspectPlexServerJob
        );
    }
}
