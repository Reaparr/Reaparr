namespace Reaparr.IntegrationTests;

public class PlexServerManagementIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldReturnOnlyActiveServersWithEffectiveOwnership_WhenListingServers()
    {
        // Arrange
        using var container = await CreateServerContainerAsync();
        var before = await ReadServersAsync(container);
        before
            .Select(x => (x.Id, x.State))
            .ShouldBe([
                (1, PlexServerDeletionState.Active),
                (2, PlexServerDeletionState.Active),
                (3, PlexServerDeletionState.Pending),
                (4, PlexServerDeletionState.Deleting),
                (5, PlexServerDeletionState.Failed),
                (6, PlexServerDeletionState.Failed),
            ]);
        before
            .Take(2)
            .Select(x => (x.Enabled, x.OwnedOverride, x.AccountOwns, x.Paused))
            .ShouldBe([(true, (bool?)false, true, false), (false, null, true, true)]);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        using var response = await client.GetAsync(ApiRoutes.PlexServerController);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Deserialize<List<PlexServerDTO>>();
        result.IsSuccess.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Errors.Count.ShouldBe(0);
        result
            .Value.ShouldNotBeNull()
            .OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Name, x.MachineIdentifier, x.IsEnabled, x.Owned, x.IsDownloadsPausedByUser))
            .ShouldBe([
                (1, before[0].Name, before[0].Machine, true, false, false),
                (2, before[1].Name, before[1].Machine, false, true, true),
            ]);
        (await ReadServersAsync(container)).ShouldBe(before);
    }

    [Test]
    [Arguments(1, true, false)]
    [Arguments(2, false, true)]
    public async Task ShouldReturnRequestedActiveServerWithEffectiveOwnership_WhenReadingById(
        int id,
        bool enabled,
        bool owned
    )
    {
        // Arrange
        using var container = await CreateServerContainerAsync();
        var before = await ReadServersAsync(container);
        var target = before.Single(x => x.Id == id);
        target.State.ShouldBe(PlexServerDeletionState.Active);
        target.Enabled.ShouldBe(enabled);
        target.AccountOwns.ShouldBeTrue();
        target.OwnedOverride.ShouldBe(owned ? null : false);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        using var response = await client.GetAsync($"{ApiRoutes.PlexServerController}/{id}");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Deserialize<PlexServerDTO>();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var value = result.Value.ShouldNotBeNull();
        (
            value.Id,
            value.Name,
            value.MachineIdentifier,
            value.IsEnabled,
            value.Owned,
            value.IsDownloadsPausedByUser
        ).ShouldBe((id, target.Name, target.Machine, enabled, owned, target.Paused));
        (await ReadServersAsync(container)).ShouldBe(before);
    }

    [Test]
    [Arguments(3, PlexServerDeletionState.Pending)]
    [Arguments(4, PlexServerDeletionState.Deleting)]
    [Arguments(5, PlexServerDeletionState.Failed)]
    [Arguments(99, null)]
    public async Task ShouldReturnNotFound_WhenReadingMissingOrNonActiveServer(
        int id,
        PlexServerDeletionState? expectedState
    )
    {
        // Arrange
        using var container = await CreateServerContainerAsync();
        var before = await ReadServersAsync(container);
        (before.SingleOrDefault(x => x.Id == id)?.State).ShouldBe(expectedState);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        using var response = await client.GetAsync($"{ApiRoutes.PlexServerController}/{id}");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var result = await response.Deserialize<PlexServerDTO>();
        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        result.Errors.Single().Metadata[ResultExtensions.StatusCodeName].ShouldBe(StatusCodes.Status404NotFound);
        result.Value.ShouldBeNull();
        (await ReadServersAsync(container)).ShouldBe(before);
    }

    [Test]
    [Arguments(3, false)]
    [Arguments(4, false)]
    [Arguments(6, false)]
    [Arguments(99, false)]
    [Arguments(3, true)]
    [Arguments(4, true)]
    [Arguments(6, true)]
    [Arguments(99, true)]
    public async Task ShouldReturnNotFoundInsteadOfRefreshingAccount_WhenServerIsDeletingOrMissing(
        int id,
        bool refreshAccess
    )
    {
        // Arrange
        using var container = await CreateServerContainerAsync();
        var before = await ReadServersAsync(container);
        var deleting = before.Single(x => x.Id == 4);
        deleting.State.ShouldBe(PlexServerDeletionState.Deleting);
        deleting.AccountOwns.ShouldBeTrue();
        before.Select(x => x.Id).ShouldBe([1, 2, 3, 4, 5, 6]);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        using var response = refreshAccess
            ? await client.PostAsync($"{ApiRoutes.PlexServerController}/{id}/refresh-access", null)
            : await client.GetAsync($"{ApiRoutes.PlexServerController}/{id}/refresh");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var result = await response.Deserialize<object>();
        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        result.Errors.Single().Metadata[ResultExtensions.StatusCodeName].ShouldBe(StatusCodes.Status404NotFound);
        result.Value.ShouldBeNull();
        (await ReadServersAsync(container)).ShouldBe(before);
    }

    [Test]
    [Arguments(1, false, HttpStatusCode.BadRequest, "no libraries")]
    [Arguments(2, false, HttpStatusCode.BadRequest, "disabled")]
    [Arguments(2, true, HttpStatusCode.BadRequest, "No enabled")]
    [Arguments(3, true, HttpStatusCode.NotFound, "could not be found")]
    [Arguments(4, false, HttpStatusCode.NotFound, "could not be found")]
    [Arguments(6, true, HttpStatusCode.NotFound, "could not be found")]
    [Arguments(6, false, HttpStatusCode.NotFound, "could not be found")]
    [Arguments(99, true, HttpStatusCode.NotFound, "could not be found")]
    [Arguments(99, false, HttpStatusCode.NotFound, "could not be found")]
    public async Task ShouldRejectUnavailableServerWork_WithoutSchedulingJobs(
        int id,
        bool inspect,
        HttpStatusCode status,
        string message
    )
    {
        // Arrange
        using var container = await CreateServerContainerAsync();
        var before = await ReadServersAsync(container);
        before.Select(x => x.Id).ShouldBe([1, 2, 3, 4, 5, 6]);
        before[1].Enabled.ShouldBeFalse();
        before[2].State.ShouldBe(PlexServerDeletionState.Pending);
        before[3].State.ShouldBe(PlexServerDeletionState.Deleting);
        (before[5].Enabled, before[5].State).ShouldBe((false, PlexServerDeletionState.Failed));
        using var db = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (await db.PlexLibraries.IgnoreQueryFilters().AnyAsync()).ShouldBeFalse();
        using var client = container.GetApiClient();
        await client.SignIn();
        var route = $"{ApiRoutes.PlexServerController}/{id}";

        // Act
        using var response = inspect
            ? await client.GetAsync($"{route}/inspect")
            : await client.PostAsJsonAsync(
                $"{route}/sync",
                new SyncPlexServerMediaEndpointRequest { PlexServerId = id }
            );

        // Assert
        response.StatusCode.ShouldBe(status);
        var result = (await response.Content.ReadFromJsonAsync<BaseResultDTO>()).ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe((int)status);
        result.Errors.Single().Message.ShouldContain(message);
        (await ReadServersAsync(container)).ShouldBe(before);
        (await db.LibrarySyncJobQueues.AnyAsync()).ShouldBeFalse();
        (
            await container.BackgroundJobScheduler.Exists(InspectPlexServerJob.GetJobKey(id), CancellationToken)
        ).ShouldBeFalse();
        container.MockProgressHubService.JobStatusUpdateList.ShouldNotContain(x =>
            x.JobType == JobTypes.InspectPlexServerJob || x.JobType == JobTypes.LibrarySyncJob
        );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReturnOnlyFailedDeletionsInIdOrder_IncludingDisabledServers(bool includeFailed)
    {
        // Arrange
        using var container = await CreateServerContainerAsync(includeFailed);
        var before = await ReadServersAsync(container);
        before
            .Where(x => x.State == PlexServerDeletionState.Failed)
            .Select(x => (x.Id, x.Enabled))
            .ShouldBe(includeFailed ? [(5, true), (6, false)] : Array.Empty<(int, bool)>());
        before.Single(x => x.Id == 3).State.ShouldBe(PlexServerDeletionState.Pending);
        before.Single(x => x.Id == 4).State.ShouldBe(PlexServerDeletionState.Deleting);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        using var response = await client.GetAsync($"{ApiRoutes.PlexServerController}/deletions");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Deserialize<List<PlexServerDeletionDTO>>();
        result.IsSuccess.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Errors.Count.ShouldBe(0);
        result
            .Value.ShouldNotBeNull()
            .ShouldBe(
                includeFailed
                    ? [new PlexServerDeletionDTO(5, before[4].Name), new PlexServerDeletionDTO(6, before[5].Name)]
                    : new List<PlexServerDeletionDTO>()
            );
        (await ReadServersAsync(container)).ShouldBe(before);
    }

    [Test]
    public async Task ShouldReturnSavedOverride_WhenChangingOwnershipBeforeAnyLibraryIsSynced()
    {
        // Arrange
        using var container = await CreateServerContainerAsync();
        var before = await ReadServersAsync(container);
        var target = before.Single(x => x.Id == 2);
        target.OwnedOverride.ShouldBeNull();
        target.AccountOwns.ShouldBeTrue();
        target.Enabled.ShouldBeFalse();
        using var db = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (await db.PlexLibraries.IgnoreQueryFilters().CountAsync()).ShouldBe(0);
        using var client = container.GetApiClient();
        await client.SignIn();
        var request = new SetServerOwnedRequest { PlexServerId = target.Id, IsOwned = false };

        // Act
        using var response = await client.PutAsJsonAsync(
            $"{ApiRoutes.PlexServerController}/{target.Id}/set-server-owned",
            request
        );

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Deserialize<PlexServerDTO>();
        result.IsSuccess.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Errors.Count.ShouldBe(0);
        var value = result.Value.ShouldNotBeNull();
        (value.Id, value.MachineIdentifier, value.Owned, value.IsEnabled, value.IsDownloadsPausedByUser).ShouldBe(
            (target.Id, target.Machine, false, false, true)
        );
        (await ReadServersAsync(container)).ShouldBe(
            before.Select(x => x.Id == target.Id ? x with { OwnedOverride = false } : x).ToArray()
        );
    }

    private async Task<BaseContainer> CreateServerContainerAsync(bool includeFailed = true)
    {
        var container = await CreateContainer(44201, config =>
        {
            config.DatabaseOptions = data =>
            {
                data.PlexServerCount = 6;
                data.PlexServerConnectionPerServerCount = 1;
                data.PlexAccountCount = 1;
            };
        });
        using var db = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToArrayAsync();
        servers[0].OwnedOverride = false;
        servers[1].IsEnabled = false;
        servers[1].IsDownloadsPausedByUser = true;
        servers[2].DeletionState = PlexServerDeletionState.Pending;
        servers[3].DeletionState = PlexServerDeletionState.Deleting;
        servers[5].IsEnabled = false;
        if (includeFailed)
        {
            servers[4].DeletionState = PlexServerDeletionState.Failed;
            servers[5].DeletionState = PlexServerDeletionState.Failed;
        }
        await db.SaveChangesAsync();
        return container;
    }

    private static async Task<ServerState[]> ReadServersAsync(BaseContainer container)
    {
        using var db = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        return await db
            .PlexServers.IgnoreIsEnabledAndDeletionStateFilters()
            .OrderBy(x => x.Id)
            .Select(x => new ServerState(
                x.Id,
                x.Name,
                x.MachineIdentifier,
                x.DeletionState,
                x.IsEnabled,
                x.OwnedOverride,
                x.PlexAccountServers.Single().IsServerOwned,
                x.IsDownloadsPausedByUser
            ))
            .ToArrayAsync();
    }

    private sealed record ServerState(
        int Id,
        string Name,
        string Machine,
        PlexServerDeletionState State,
        bool Enabled,
        bool? OwnedOverride,
        bool AccountOwns,
        bool Paused
    );
}
