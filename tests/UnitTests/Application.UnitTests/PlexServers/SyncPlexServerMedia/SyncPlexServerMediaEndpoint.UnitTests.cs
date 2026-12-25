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
    public async Task ShouldNotQueueLibrariesFromDifferentServer_WhenSyncingSingleServer()
    {
        // Arrange
        await SetupDatabase(91116, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
        });

        var db = IDbContext;
        var servers = await db.PlexServers.IgnoreIsEnabledFilter().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetServerId = servers[1].Id;
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetIds = libraries.Where(x => x.PlexServerId == targetServerId).Select(x => x.Id).ToArray();
        targetIds.Length.ShouldBe(2);
        libraries.Count(x => x.PlexServerId == servers[0].Id).ShouldBe(2);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new SyncPlexServerMediaEndpointRequest { PlexServerId = targetServerId, ForceMediaRefresh = true }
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
                        It.Is<QueueLibrarySyncJobCommand>(cmd =>
                            cmd.PlexLibraryIds.Order().SequenceEqual(targetIds)
                            && !cmd.ForceLibrarySync
                            && cmd.ForceMediaRefresh
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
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
