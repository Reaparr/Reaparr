namespace Reaparr.Data.UnitTests;

public class DbContextExtensionsPlexAccountUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldGetAccessibleServers_WhenAccountHasServers(bool hasVisibleGrant)
    {
        // Arrange
        await SetupDatabase(12200, cfg =>
        {
            cfg.PlexServerCount = 4;
            cfg.PlexAccountCount = 2;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers[1].IsEnabled = false;
        servers[2].DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        await db
            .PlexAccountServers.Where(x =>
                x.PlexAccountId == accounts[1].Id && (x.PlexServerId == servers[0].Id || !hasVisibleGrant)
            )
            .ExecuteDeleteAsync(CancellationToken);

        // Act
        var result = await db.GetAccessiblePlexServers(accounts[1].Id, CancellationToken);
        var control = await db.GetAccessiblePlexServers(accounts[0].Id, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Select(x => x.Id).ShouldBe(hasVisibleGrant ? [servers[3].Id] : []);
        control.Value.Select(x => x.Id).Order().ShouldBe([servers[0].Id, servers[3].Id]);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldFail_GetAccessibleServers_WhenAccountMissingOrDisabled(bool disabled)
    {
        // Arrange
        await SetupDatabase(12201, cfg => cfg.PlexAccountCount = 1);
        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        await db.PlexAccounts.ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);
        var requested = disabled ? accountId : accountId + 1;

        // Act
        var result = await db.GetAccessiblePlexServers(requested, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ValueOrDefault.ShouldBeNull();
        var error = result.Errors.Single();
        error.Message.ShouldBe($"The entity of type PlexAccount with id {requested} could not be found");
        error.Metadata[Reaparr.FluentResultExtensions.ResultExtensions.StatusCodeName].ShouldBe(404);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreferNonMainAccountOnlyWhenEnabled(bool enabled)
    {
        // Arrange
        await SetupDatabase(12202, cfg => cfg.PlexAccountCount = 2);
        using var db = IDbContext;
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var ids = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        await db.PlexAccounts.ExecuteUpdateAsync(
            p =>
                p.SetProperty(x => x.IsMain, x => x.Id == ids[0])
                    .SetProperty(x => x.IsEnabled, x => x.Id == ids[0] || enabled),
            CancellationToken
        );

        // Act
        var result = await db.ChoosePlexAccountToConnect(server.Id, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Id.ShouldBe(enabled ? ids[1] : ids[0]);
    }

    [Test]
    public async Task ShouldReturnDisplayName_WhenAccountExists()
    {
        // Arrange
        await SetupDatabase(12203, cfg =>
        {
            cfg.PlexAccountCount = 1;
        });
        var account = IDbContext.PlexAccounts.First();

        // Act
        var displayName = await IDbContext.GetPlexAccountDisplayName(account.Id, CancellationToken);
        var missing = await IDbContext.GetPlexAccountDisplayName(account.Id + 1, CancellationToken);

        // Assert
        displayName.ShouldBe(account.DisplayName);
        missing.ShouldBe("MISSING DISPLAY NAME");
    }

    [Test]
    public async Task ShouldDetectTakenUsername_WhenAccountExists()
    {
        // Arrange
        await SetupDatabase(12204, cfg =>
        {
            cfg.PlexAccountCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        await db.PlexAccounts.ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);

        // Act
        var available = await db.IsUsernameAvailable(account.Username, CancellationToken);
        var unused = await db.IsUsernameAvailable(account.Username + "-other", CancellationToken);

        // Assert
        available.ShouldBeFalse();
        unused.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturnAccountsWithAccess_WhenServerHasAssociations()
    {
        // Arrange
        await SetupDatabase(12205, cfg =>
        {
            cfg.PlexServerCount = 2;
            cfg.PlexAccountCount = 3;
        });
        using var db = IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var ids = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        await db
            .PlexAccounts.Where(x => x.Id == ids[2])
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken);
        await db
            .PlexAccountServers.Where(x => x.PlexAccountId == ids[1] && x.PlexServerId == servers[1])
            .ExecuteDeleteAsync(CancellationToken);

        // Act
        var result = await db.GetPlexAccountsWithAccessAsync(servers[1], CancellationToken);
        var control = await db.GetPlexAccountsWithAccessAsync(servers[0], CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.OrderBy(x => x.Id).Select(x => (x.Id, x.IsEnabled)).ShouldBe([(ids[0], true), (ids[2], false)]);
        control.Value.Select(x => x.Id).Order().ShouldBe(ids);
    }
}
