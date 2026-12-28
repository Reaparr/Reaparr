namespace Reaparr.Application.UnitTests;

public class SyncPlexServerMediaEndpointUnitTests
    : BaseEndpointUnitTest<SyncPlexServerMediaEndpoint, SyncPlexServerMediaEndpointRequest, BaseResultDTO>
{
    [Test]
    public async Task ShouldReturnBadRequestAndSkipQueue_WhenServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(91104, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var plexServer = await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken);

        await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == plexServer.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = plexServer.Id }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        endpointResult.Response.Errors.ShouldContain(x =>
            x.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase)
        );

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldQueueLibrarySyncJob_WhenServerIsEnabledAndLibrariesExist()
    {
        // Arrange
        await SetupDatabase(91106, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        ServerMediaSyncTelemetryDTO? telemetryRequest = null;
        ResultBase? telemetryResult = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ServerMediaSyncRequested(It.IsAny<ServerMediaSyncTelemetryDTO>(), It.IsAny<ResultBase>()))
            .Callback<ServerMediaSyncTelemetryDTO, ResultBase>(
                (request, result) =>
                {
                    telemetryRequest = request;
                    telemetryResult = result;
                }
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest
            {
                PlexServerId = plexServerId,
                ForceLibrarySync = true,
                ForceMediaRefresh = true,
            }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeTrue();
        endpointResult.Response.Errors.Count.ShouldBe(0);

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<QueueLibrarySyncJobCommand>(cmd =>
                            cmd.PlexLibraryIds.Count == 2 && cmd.ForceLibrarySync && cmd.ForceMediaRefresh
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
        telemetryRequest.ShouldNotBeNull();
        telemetryRequest.PlexServerId.ShouldBe(plexServerId);
        telemetryRequest.ForceLibrarySync.ShouldBeTrue();
        telemetryRequest.ForceMediaRefresh.ShouldBeTrue();
        telemetryResult.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldReturnBadRequestAndSkipQueue_WhenEnabledServerHasNoLibraries()
    {
        // Arrange
        await SetupDatabase(91107, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 0;
        });

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = plexServerId }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        endpointResult.Response.Errors.ShouldContain(x =>
            x.Message.Contains("no libraries", StringComparison.OrdinalIgnoreCase)
        );

        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public async Task ShouldNotQueueLibrariesFromDifferentServer_WhenSyncingSingleServer(int grantedCount)
    {
        // Arrange
        await SetupDatabase(91116, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
        });

        var db = IDbContext;
        var servers = await db.PlexServers.IgnoreIsEnabledFilter().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetServerId = servers[1].Id;
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetIds = libraries.Where(x => x.PlexServerId == targetServerId).Select(x => x.Id).ToArray();
        targetIds.Length.ShouldBe(2);
        var controlIds = libraries.Where(x => x.PlexServerId == servers[0].Id).Select(x => x.Id).ToArray();
        controlIds.Length.ShouldBe(2);
        var granted = targetIds.Take(grantedCount).ToArray();
        var revoked = targetIds.Skip(grantedCount).ToArray();
        if (revoked.Length > 0)
            (
                await db
                    .PlexAccountLibraries.Where(x => revoked.Contains(x.PlexLibraryId))
                    .ExecuteDeleteAsync(CancellationToken)
            ).ShouldBe(revoked.Length);
        var links = db.PlexAccountLibraries.OrderBy(x => x.PlexLibraryId).Select(x => x.PlexLibraryId);
        (await links.ToArrayAsync(CancellationToken)).ShouldBe(controlIds.Concat(granted).Order());
        (
            await db
                .PlexAccountServers.WhereHasSyncToken()
                .Select(x => x.PlexServerId)
                .OrderBy(x => x)
                .ToListAsync(CancellationToken)
        ).ShouldBe([servers[0].Id, targetServerId]);
        var eligible = grantedCount > 0;
        var force = grantedCount != 2;
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<QueueLibrarySyncJobCommand>(cmd =>
                        cmd.PlexLibraryIds.Order().SequenceEqual(granted)
                        && cmd.ForceLibrarySync == force
                        && cmd.ForceMediaRefresh
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(eligible ? Times.Once() : Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest
            {
                PlexServerId = targetServerId,
                ForceLibrarySync = force,
                ForceMediaRefresh = true,
            }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(eligible ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBe(eligible);
        response.Errors.Count.ShouldBe(eligible ? 0 : 1);
        if (!eligible)
            response.Errors.Single().Message.ShouldContain("no libraries available to sync");
        (await links.ToArrayAsync(CancellationToken)).ShouldBe(controlIds.Concat(granted).Order());
        (
            await db
                .PlexLibraries.Where(x => x.PlexServerId == targetServerId)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe(targetIds);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.ServerMediaSyncRequested(
                        It.Is<ServerMediaSyncTelemetryDTO>(request =>
                            request.PlexServerId == targetServerId
                            && request.ForceLibrarySync == force
                            && request.ForceMediaRefresh
                        ),
                        It.Is<ResultBase>(result =>
                            result.IsSuccess == eligible && result.Errors.Count == (eligible ? 0 : 1)
                        )
                    ),
                Times.Once()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRejectSync_WhenLibraryGrantsAndTokensBelongToDifferentAccountsOrServers()
    {
        // Arrange
        await SetupDatabase(91126, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var target = servers[1];
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        var grants = db.PlexAccountLibraries.Where(x => x.PlexServerId == target.Id);
        (await grants.Where(x => x.PlexAccountId == accounts[1]).ExecuteDeleteAsync(CancellationToken)).ShouldBe(2);
        (
            await db
                .PlexAccountServers.Where(x => x.PlexServerId == target.Id && x.PlexAccountId == accounts[0])
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AuthToken, ""), CancellationToken)
        ).ShouldBe(1);
        var tokens = db
            .PlexAccountServers.WhereHasSyncToken()
            .OrderBy(x => x.PlexServerId)
            .ThenBy(x => x.PlexAccountId)
            .Select(x => new { x.PlexServerId, x.PlexAccountId });
        var before = await tokens.ToArrayAsync(CancellationToken);
        before
            .Select(x => (x.PlexServerId, x.PlexAccountId))
            .ShouldBe([(servers[0].Id, accounts[0]), (servers[0].Id, accounts[1]), (target.Id, accounts[1])]);
        var links = db
            .PlexAccountLibraries.OrderBy(x => x.PlexLibraryId)
            .ThenBy(x => x.PlexAccountId)
            .Select(x => new
            {
                x.PlexServerId,
                x.PlexAccountId,
                x.PlexLibraryId,
            });
        var original = await links.ToArrayAsync(CancellationToken);
        original
            .Where(x => x.PlexServerId == target.Id)
            .Select(x => x.PlexAccountId)
            .ShouldBe([accounts[0], accounts[0]]);
        ResultBase? outcome = null;
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ServerMediaSyncRequested(
                    It.Is<ServerMediaSyncTelemetryDTO>(request =>
                        request.PlexServerId == target.Id && request.ForceLibrarySync && !request.ForceMediaRefresh
                    ),
                    It.IsAny<ResultBase>()
                )
            )
            .Callback<ServerMediaSyncTelemetryDTO, ResultBase>((_, captured) => outcome = captured)
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest
            {
                PlexServerId = target.Id,
                ForceLibrarySync = true,
                ForceMediaRefresh = false,
            }
        );

        // Assert
        result.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Single().Message.ShouldContain("no libraries available to sync");
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        outcome.ShouldNotBeNull().IsFailed.ShouldBeTrue();
        outcome.IsCancelled.ShouldBeFalse();
        outcome.Errors.Single().Message.ShouldBe(response.Errors.Single().Message);
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
        (await links.ToArrayAsync(CancellationToken)).ShouldBe(original);
        (await tokens.ToArrayAsync(CancellationToken)).ShouldBe(before);
    }

    [Test]
    public async Task ShouldReturnNotFoundAndSkipQueue_WhenServerDoesNotExist()
    {
        // Arrange
        await SetupDatabase(91117, config => config.PlexServerCount = 0);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = 9999 }
        );

        // Assert
        endpointResult.ShouldNotBeNull();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        endpointResult.Response.Errors.ShouldContain(x =>
            x.Message.Contains("could not be found", StringComparison.OrdinalIgnoreCase)
        );
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.ServerMediaSyncRequested(
                        It.Is<ServerMediaSyncTelemetryDTO>(request => request.PlexServerId == 9999),
                        It.Is<ResultBase>(result => result.IsFailed && result.Errors.Count == 1)
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldStillFailWhenServerDisabledEvenIfLibrariesExist()
    {
        // Arrange
        await SetupDatabase(91118, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var db = IDbContext;
        var serverId = (await db.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;
        await db
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == serverId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = serverId }
        );

        // Assert
        endpointResult.ShouldNotBeNull();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        endpointResult.Response.Errors.ShouldContain(x =>
            x.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase)
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldAllowSyncForEnabledServer_WhenAnotherServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(91119, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });

        var db = IDbContext;
        var servers = await db.PlexServers.IgnoreIsEnabledFilter().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var enabledServerId = servers[0].Id;
        var disabledServerId = servers[1].Id;

        await db
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == disabledServerId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = enabledServerId }
        );

        // Assert
        endpointResult.ShouldNotBeNull();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeTrue();
        endpointResult.Response.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Test]
    public void ShouldRejectInvalidServerId_WhenValidatingSyncRequest()
    {
        // Arrange
        var validator = new SyncPlexServerMediaEndpointRequestValidator();

        // Act
        var result = validator.Validate(new SyncPlexServerMediaEndpointRequest { PlexServerId = 0 });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.Single().PropertyName.ShouldBe(nameof(SyncPlexServerMediaEndpointRequest.PlexServerId));
    }

    [Test]
    public async Task ShouldQueueSingleLibrary_WhenServerHasExactlyOneLibrary()
    {
        // Arrange
        await SetupDatabase(91120, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var db = IDbContext;
        var serverId = (await db.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = serverId }
        );

        // Assert
        endpointResult.ShouldNotBeNull();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeTrue();
        endpointResult.Response.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<QueueLibrarySyncJobCommand>(cmd => cmd.PlexLibraryIds.Count == 1),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldPropagateFailure_WhenQueueCommandFails()
    {
        // Arrange
        await SetupDatabase(91121, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail(new Error("queue admission failed")))
            .Verifiable(Times.Once());
        ResultBase? telemetryResult = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ServerMediaSyncRequested(It.IsAny<ServerMediaSyncTelemetryDTO>(), It.IsAny<ResultBase>()))
            .Callback<ServerMediaSyncTelemetryDTO, ResultBase>((_, result) => telemetryResult = result)
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = plexServerId }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Single().Message.ShouldBe("queue admission failed");
        telemetryResult.ShouldNotBeNull().IsFailed.ShouldBeTrue();
        telemetryResult.IsCancelled.ShouldBeFalse();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldPropagateCancellation_WhenQueueCommandIsCancelled()
    {
        // Arrange
        await SetupDatabase(91122, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var plexServerId = (await dbContext.PlexServers.IgnoreIsEnabledFilter().FirstAsync(CancellationToken)).Id;

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultExtensions.TaskIsCancelled("server media sync"))
            .Verifiable(Times.Once());
        ResultBase? telemetryResult = null;
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ServerMediaSyncRequested(It.IsAny<ServerMediaSyncTelemetryDTO>(), It.IsAny<ResultBase>()))
            .Callback<ServerMediaSyncTelemetryDTO, ResultBase>((_, result) => telemetryResult = result)
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = plexServerId }
        );

        // Assert
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        telemetryResult.ShouldNotBeNull().IsCancelled.ShouldBeTrue();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
