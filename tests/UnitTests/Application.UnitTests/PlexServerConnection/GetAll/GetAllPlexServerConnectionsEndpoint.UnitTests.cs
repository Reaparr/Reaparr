using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Reaparr.Application.UnitTests;

public class GetAllPlexServerConnectionsEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<GetAllPlexServerConnectionsEndpoint, List<PlexServerConnectionDTO>>
{
    [Test]
    [Arguments(1)]
    [Arguments(20)]
    public async Task ShouldChooseEachPreferredConnectionWithOneQuery_WhenServerCountChanges(int serverCount)
    {
        // Arrange
        var fixture = await ArrangePreferredConnectionsAsync(serverCount);
        var commands = new ConcurrentQueue<string>();
        var commandSubscriptions = new System.Reactive.Disposables.CompositeDisposable();
        var listeners = DiagnosticListener.AllListeners.Subscribe(listener =>
        {
            if (listener.Name != "Microsoft.EntityFrameworkCore")
                return;

            commandSubscriptions.Add(
                listener
                    .Select(entry => entry.Value!)
                    .OfType<CommandExecutedEventData>()
                    .Where(command => command.Context?.Database.GetConnectionString() == fixture.ConnectionString)
                    .Subscribe(command => commands.Enqueue(command.Command.CommandText))
            );
        });
        using var subscriptions = new System.Reactive.Disposables.CompositeDisposable(listeners, commandSubscriptions);

        // Act
        var result = await TestEndpointHandleAsync();

        // Assert
        result.IsValid.ShouldBeTrue();
        result.Endpoint.HttpContext.Response.StatusCode.ShouldBe(200);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<List<PlexServerConnectionDTO>>>(
            result.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        var actual = value.OrderBy(x => x.Id).Select(Snapshot).ToList();
        actual
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.ChosenConnection,
                    x.StatusId,
                    x.IsSuccessful,
                    x.StatusCode,
                    x.StatusMessage,
                    x.LastChecked,
                    x.StatusPlexServerId,
                    x.StatusPlexServerConnectionId
                )
            )
            .ShouldBe(
                fixture
                    .Expected.OrderBy(x => x.Id)
                    .Select(x =>
                        (
                            x.Id,
                            x.PlexServerId,
                            x.ChosenConnection,
                            x.StatusId,
                            x.IsSuccessful,
                            x.StatusCode,
                            x.StatusMessage,
                            x.LastChecked,
                            x.StatusPlexServerId,
                            x.StatusPlexServerConnectionId
                        )
                    )
            );
        actual
            .Where(x => x.ChosenConnection)
            .Select(x => x.Id)
            .OrderBy(x => x)
            .ShouldBe(fixture.ChosenIds.OrderBy(x => x));
        commands.Count.ShouldBe(1);
    }

    [Test]
    [Arguments(false, PlexServerDeletionState.Active)]
    [Arguments(true, PlexServerDeletionState.Pending)]
    [Arguments(true, PlexServerDeletionState.Deleting)]
    [Arguments(true, PlexServerDeletionState.Failed)]
    public async Task ShouldKeepPolicyFailureRowsVisible_WhenConnectionsCannotBeChosen(
        bool enabled,
        PlexServerDeletionState state
    )
    {
        // Arrange
        var fixture = await ArrangePolicyFailureGraphAsync(enabled, state);

        // Act
        var result = await TestEndpointHandleAsync();

        // Assert
        result.IsValid.ShouldBeTrue();
        result.Endpoint.HttpContext.Response.StatusCode.ShouldBe(200);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<List<PlexServerConnectionDTO>>>(
            result.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        var actual = value.OrderBy(x => x.Id).Select(Snapshot).ToList();
        actual
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.ChosenConnection,
                    x.StatusId,
                    x.IsSuccessful,
                    x.StatusCode,
                    x.StatusMessage,
                    x.LastChecked,
                    x.StatusPlexServerId,
                    x.StatusPlexServerConnectionId
                )
            )
            .ShouldBe(
                fixture
                    .Expected.OrderBy(x => x.Id)
                    .Select(x =>
                        (
                            x.Id,
                            x.PlexServerId,
                            x.ChosenConnection,
                            x.StatusId,
                            x.IsSuccessful,
                            x.StatusCode,
                            x.StatusMessage,
                            x.LastChecked,
                            x.StatusPlexServerId,
                            x.StatusPlexServerConnectionId
                        )
                    )
            );
        actual.Select(x => x.Id).Intersect(fixture.HiddenConnectionIds).ShouldBeEmpty();
        actual.Select(x => x.StatusId).OfType<int>().Intersect(fixture.HiddenStatusIds).ShouldBeEmpty();
    }

    private async Task<PreferredFixture> ArrangePreferredConnectionsAsync(int serverCount)
    {
        await SetupDatabase(72000 + serverCount, config =>
        {
            config.PlexServerCount = serverCount;
            config.PlexServerConnectionPerServerCount = 3;
        });

        var dbContext = IDbContext;
        var servers = await dbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var connections = await dbContext.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var chosenIds = new HashSet<int>();
        foreach (var server in servers)
        {
            var preferred = connections.Where(x => x.PlexServerId == server.Id).OrderBy(x => x.Id).Skip(1).First();
            chosenIds.Add(preferred.Id);
            await dbContext
                .PlexServers.IgnoreIsEnabledFilter()
                .Where(x => x.Id == server.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.PreferredConnectionId, preferred.Id), CancellationToken);
        }

        connections = await dbContext
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        return new(
            connections.Select(x => Snapshot(x, chosenIds.Contains(x.Id))).ToList(),
            chosenIds,
            ((DbContext)dbContext).Database.GetConnectionString()!
        );
    }

    private async Task<PolicyFixture> ArrangePolicyFailureGraphAsync(bool enabled, PlexServerDeletionState state)
    {
        await SetupDatabase(72005, config =>
        {
            config.PlexServerCount = 5;
            config.PlexServerConnectionPerServerCount = 3;
        });

        var dbContext = IDbContext;
        var servers = await dbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var connections = await dbContext.PlexServerConnections.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var preferred = connections.Where(x => x.PlexServerId == servers[0].Id).OrderBy(x => x.Id).Skip(1).First();
        await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == servers[0].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.PreferredConnectionId, preferred.Id), CancellationToken);
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == servers[1].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsSuccessful, false), CancellationToken);
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == servers[2].Id || x.PlexServerId == servers[4].Id)
            .ExecuteDeleteAsync(CancellationToken);
        await dbContext
            .PlexServerConnections.Where(x => x.PlexServerId == servers[4].Id)
            .ExecuteDeleteAsync(CancellationToken);
        var hidden = await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == servers[3].Id)
            .Select(x => new { x.Id, x.PlexServerConnectionId })
            .ToListAsync(CancellationToken);
        hidden.Count.ShouldBe(3);
        (
            await dbContext
                .PlexServers.Where(x => x.Id == servers[3].Id)
                .ExecuteUpdateAsync(
                    x => x.SetProperty(y => y.IsEnabled, enabled).SetProperty(y => y.DeletionState, state),
                    CancellationToken
                )
        ).ShouldBe(1);

        var returnedConnections = await dbContext
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var expected = returnedConnections
            .Where(x => x.PlexServerId != servers[3].Id)
            .Select(x => Snapshot(x, x.Id == preferred.Id))
            .ToList();
        expected.Count.ShouldBe(9);
        return new(
            expected,
            hidden.Select(x => x.PlexServerConnectionId).ToHashSet(),
            hidden.Select(x => x.Id).ToHashSet()
        );
    }

    private static ConnectionSnapshot Snapshot(PlexServerConnection source, bool chosen) =>
        new(
            source.Id,
            source.PlexServerId,
            chosen,
            source.LatestConnectionStatus?.Id,
            source.LatestConnectionStatus?.IsSuccessful,
            source.LatestConnectionStatus?.StatusCode,
            source.LatestConnectionStatus?.StatusMessage,
            source.LatestConnectionStatus?.LastChecked,
            source.LatestConnectionStatus?.PlexServerId,
            source.LatestConnectionStatus?.PlexServerConnectionId
        );

    private static ConnectionSnapshot Snapshot(PlexServerConnectionDTO source) =>
        new(
            source.Id,
            source.PlexServerId,
            source.ChosenConnection,
            source.LatestConnectionStatus?.Id,
            source.LatestConnectionStatus?.IsSuccessful,
            source.LatestConnectionStatus?.StatusCode,
            source.LatestConnectionStatus?.StatusMessage,
            source.LatestConnectionStatus?.LastChecked,
            source.LatestConnectionStatus?.PlexServerId,
            source.LatestConnectionStatus?.PlexServerConnectionId
        );

    private sealed record PreferredFixture(
        List<ConnectionSnapshot> Expected,
        HashSet<int> ChosenIds,
        string ConnectionString
    );

    private sealed record PolicyFixture(
        List<ConnectionSnapshot> Expected,
        HashSet<int> HiddenConnectionIds,
        HashSet<int> HiddenStatusIds
    );

    private sealed record ConnectionSnapshot(
        int Id,
        int PlexServerId,
        bool ChosenConnection,
        int? StatusId,
        bool? IsSuccessful,
        int? StatusCode,
        string? StatusMessage,
        DateTime? LastChecked,
        int? StatusPlexServerId,
        int? StatusPlexServerConnectionId
    );
}
