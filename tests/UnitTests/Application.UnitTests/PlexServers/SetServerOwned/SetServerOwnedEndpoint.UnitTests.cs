namespace Reaparr.Application.UnitTests;

public class SetServerOwnedEndpointUnitTests
    : BaseEndpointUnitTest<SetServerOwnedEndpoint, SetServerOwnedRequest, ResultDTO<PlexServerDTO>>
{
    [Test]
    [Arguments(null, true, true)]
    [Arguments(null, false, true)]
    [Arguments(true, false, true)]
    [Arguments(false, true, false)]
    [Arguments(true, true, true)]
    [Arguments(false, false, false)]
    public async Task ShouldPersistOnlyRequestedOverrideWithoutComparisonWork_WhenServerHasNoLibraries(
        bool? previous,
        bool owned,
        bool enabled
    )
    {
        // Arrange
        await SetupDatabase(91103, config => config.PlexServerCount = 2);
        var db = IDbContext;
        await db
            .PlexServers.Where(x => x.Id == 2)
            .ExecuteUpdateAsync(
                x => x.SetProperty(y => y.IsEnabled, enabled).SetProperty(y => y.OwnedOverride, previous),
                CancellationToken
            );
        var before = await ReadServersAsync();
        before.ShouldBe([
            new ServerState(1, true, null, PlexServerDeletionState.Active),
            new ServerState(2, enabled, previous, PlexServerDeletionState.Active),
        ]);
        (await db.PlexLibraries.IgnoreQueryFilters().CountAsync(CancellationToken)).ShouldBe(0);

        // Act
        var result = await TestEndpointHandleAsync(new SetServerOwnedRequest { PlexServerId = 2, IsOwned = owned });

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.Errors.Count.ShouldBe(0);
        var server = response.Value.ShouldNotBeNull();
        (server.Id, server.Owned, server.IsEnabled).ShouldBe((2, owned, enabled));
        (await ReadServersAsync()).ShouldBe([before[0], before[1] with { OwnedOverride = owned }]);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexServerChanged(
                    TelemetryAction.Owned,
                    2,
                    It.Is<PlexServer>(s => s.Id == 2 && s.OwnedOverride == owned)
                ),
            previous == owned ? Times.Never() : Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexServerDeletionState.Active, 9999)]
    [Arguments(PlexServerDeletionState.Pending, 2)]
    [Arguments(PlexServerDeletionState.Deleting, 2)]
    [Arguments(PlexServerDeletionState.Failed, 2)]
    public async Task ShouldRejectOwnershipChangeWithoutSideEffects_WhenServerIsMissingOrDeleting(
        PlexServerDeletionState state,
        int serverId
    )
    {
        // Arrange
        await SetupDatabase(91110, config => config.PlexServerCount = 2);
        await IDbContext
            .PlexServers.Where(x => x.Id == 2)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.DeletionState, state), CancellationToken);
        var before = await ReadServersAsync();
        before.ShouldBe([
            new ServerState(1, true, null, PlexServerDeletionState.Active),
            new ServerState(2, true, null, state),
        ]);

        // Act
        var result = await TestEndpointHandleAsync(
            new SetServerOwnedRequest { PlexServerId = serverId, IsOwned = true }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        response.Errors.Count.ShouldBe(1);
        response.Value.ShouldBeNull();
        (await ReadServersAsync()).ShouldBe(before);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(false, false, false)]
    [Arguments(true, false, true)]
    public async Task ShouldInvalidateAllTargetLibrariesAndScheduleOnlyEnabledOnes_WhenChangingOwnedOverride(
        bool serverEnabled,
        bool failScheduling,
        bool alreadyCommitted
    )
    {
        // Arrange
        await SetupDatabase(91116, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 3;
        });
        var db = IDbContext;
        if (!serverEnabled)
            await db
                .PlexServers.Where(x => x.Id == 2)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        if (alreadyCommitted)
            await db
                .PlexServers.Where(x => x.Id == 2)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.OwnedOverride, true), CancellationToken);
        var before = await ReadServersAsync();
        before.ShouldBe([
            new ServerState(1, true, null, PlexServerDeletionState.Active),
            new ServerState(2, serverEnabled, alreadyCommitted ? true : null, PlexServerDeletionState.Active),
        ]);
        var targetLibraries = db.PlexLibraries.IgnoreIsEnabledFilter().Where(x => x.PlexServerId == 2);
        var ids = await targetLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        ids.Length.ShouldBe(3);
        await targetLibraries
            .Where(x => x.Id == ids[1])
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        var enabledIds = new[] { ids[0], ids[2] };
        (
            await targetLibraries
                .Where(x => x.IsEnabled)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToArrayAsync(CancellationToken)
        ).ShouldBe(enabledIds);
        var executor = Mock.Mock<ICommandExecutor>();
        var invalidated = false;
        executor
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c => c.PlexLibraryIds.Order().SequenceEqual(ids)),
                    CancellationToken
                )
            )
            .Callback(() => invalidated = true)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        foreach (var id in enabledIds)
        {
            executor
                .Setup(x => x.Send(new ScheduleAffectedLibraryComparisonJobsCommand(id), CancellationToken))
                .ReturnsAsync(() =>
                    invalidated
                        ? failScheduling
                            ? Result.Fail($"failed {id}")
                            : Result.Ok()
                        : Result.Fail("scheduled before invalidation")
                )
                .Verifiable(serverEnabled ? Times.Once() : Times.Never());
        }

        // Act
        var result = await TestEndpointHandleAsync(new SetServerOwnedRequest { PlexServerId = 2, IsOwned = true });

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(failScheduling ? StatusCodes.Status500InternalServerError : StatusCodes.Status200OK);
        var response = result.Response.ShouldNotBeNull();
        response.StatusCode.ShouldBe(result.StatusCode);
        response.IsSuccess.ShouldBe(!failScheduling);
        if (failScheduling)
        {
            response.Value.ShouldBeNull();
            response.Errors.Select(x => x.Message).Order().ShouldBe(enabledIds.Select(id => $"failed {id}").Order());
        }
        else
        {
            response.Errors.Count.ShouldBe(0);
            var server = response.Value.ShouldNotBeNull();
            (server.Id, server.Owned, server.IsEnabled).ShouldBe((2, true, serverEnabled));
        }
        (await ReadServersAsync()).ShouldBe([before[0], before[1] with { OwnedOverride = true }]);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x => x.PlexServerChanged(TelemetryAction.Owned, 2, It.Is<PlexServer>(s => s.Id == 2 && s.Owned)),
            alreadyCommitted ? Times.Never() : Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepCommittedOverrideAndStopComparisonWork_WhenInvalidationFailsOrSchedulingIsCancelled(
        bool cancelScheduling
    )
    {
        // Arrange
        await SetupDatabase(91117, config => config.PlexMovieLibraryCount = 2);
        var before = await ReadServersAsync();
        var target = before.Single();
        (target.Id, target.IsEnabled, target.OwnedOverride, target.DeletionState).ShouldBe(
            (1, true, (bool?)null, PlexServerDeletionState.Active)
        );
        var ids = await IDbContext.PlexLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        ids.Length.ShouldBe(2);
        var failure = cancelScheduling
            ? ResultExtensions.TaskIsCancelled("scheduling")
            : ResultExtensions.Create404NotFoundResult("invalidation failed");
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c => c.PlexLibraryIds.Order().SequenceEqual(ids)),
                    CancellationToken
                )
            )
            .ReturnsAsync(cancelScheduling ? Result.Ok() : failure)
            .Verifiable(Times.Once());
        if (cancelScheduling)
        {
            executor
                .Setup(x =>
                    x.Send(
                        It.Is<ScheduleAffectedLibraryComparisonJobsCommand>(c => ids.Contains(c.PlexLibraryId)),
                        CancellationToken
                    )
                )
                .ReturnsAsync(failure)
                .Verifiable(Times.Once());
        }

        // Act
        var result = await TestEndpointHandleAsync(new SetServerOwnedRequest { PlexServerId = 1, IsOwned = false });

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(
            cancelScheduling ? StatusCodes.Status500InternalServerError : StatusCodes.Status404NotFound
        );
        var response = result.Response.ShouldNotBeNull();
        response.StatusCode.ShouldBe(result.StatusCode);
        response.IsSuccess.ShouldBeFalse();
        response.Value.ShouldBeNull();
        response.Errors.Single().Message.ShouldBe(failure.Errors.Single().Message);
        (await ReadServersAsync()).ShouldBe([target with { OwnedOverride = false }]);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexServerChanged(
                    TelemetryAction.Owned,
                    1,
                    It.Is<PlexServer>(s => s.Id == 1 && s.OwnedOverride == false)
                ),
            Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRetainEarlierSchedulingErrorsAndStop_WhenNextComparisonIsCancelled()
    {
        // Arrange
        await SetupDatabase(91118, config => config.PlexMovieLibraryCount = 3);
        var target = (await ReadServersAsync()).Single();
        target.OwnedOverride.ShouldBeNull();
        var ids = await IDbContext.PlexLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        ids.Length.ShouldBe(3);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c => c.PlexLibraryIds.Order().SequenceEqual(ids)),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var attempted = new List<int>();
        var cancelled = ResultExtensions.TaskIsCancelled("comparison scheduling");
        executor
            .Setup(x => x.Send(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>(), CancellationToken))
            .Returns<ICommand<Result>, CancellationToken>(
                (command, _) =>
                {
                    var id = ((ScheduleAffectedLibraryComparisonJobsCommand)command).PlexLibraryId;
                    attempted.Add(id);
                    return Task.FromResult(attempted.Count == 1 ? Result.Fail($"failed {id}") : cancelled);
                }
            )
            .Verifiable(Times.Exactly(2));

        // Act
        var result = await TestEndpointHandleAsync(
            new SetServerOwnedRequest { PlexServerId = target.Id, IsOwned = true }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var response = result.Response.ShouldNotBeNull();
        response.StatusCode.ShouldBe(result.StatusCode);
        response.IsSuccess.ShouldBeFalse();
        response.Value.ShouldBeNull();
        attempted.Distinct().Count().ShouldBe(2);
        attempted.ShouldAllBe(id => ids.Contains(id));
        response.Errors.Select(x => x.Message).ShouldBe([$"failed {attempted[0]}", cancelled.Errors.Single().Message]);
        (await ReadServersAsync()).ShouldBe([target with { OwnedOverride = true }]);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexServerChanged(
                    TelemetryAction.Owned,
                    target.Id,
                    It.Is<PlexServer>(s => s.Id == target.Id && s.Owned)
                ),
            Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldRejectInvalidServerId_WhenValidatingSetOwnedRequest(int serverId)
    {
        // Arrange
        var request = new SetServerOwnedRequest { PlexServerId = serverId, IsOwned = true };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Response.ShouldBeNull();
        result.ValidationErrors.Single().PropertyName.ShouldBe(nameof(SetServerOwnedRequest.PlexServerId));
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    private Task<ServerState[]> ReadServersAsync() =>
        IDbContext
            .PlexServers.IgnoreIsEnabledAndDeletionStateFilters()
            .OrderBy(x => x.Id)
            .Select(x => new ServerState(x.Id, x.IsEnabled, x.OwnedOverride, x.DeletionState))
            .ToArrayAsync(CancellationToken);

    private sealed record ServerState(
        int Id,
        bool IsEnabled,
        bool? OwnedOverride,
        PlexServerDeletionState DeletionState
    );
}
