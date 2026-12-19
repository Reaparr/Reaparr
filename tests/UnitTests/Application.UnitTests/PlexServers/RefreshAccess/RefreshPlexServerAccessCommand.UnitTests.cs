namespace Reaparr.Application.UnitTests;

public class RefreshPlexServerAccessCommandUnitTests : BaseCommandUnitTest<RefreshPlexServerAccessCommand>
{
    [Test]
    public async Task ShouldRemoveServerAndLibraryAccess_WhenNoAccessiblePlexServersAreReturned()
    {
        // Arrange
        await SetupDatabase(66197, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.FirstAsync(CancellationToken);
        var libraryId = await dbContext.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        (
            await dbContext.PlexAccountLibraries.AnyAsync(
                x => x.PlexAccountId == plexAccount.Id && x.PlexLibraryId == libraryId,
                CancellationToken
            )
        ).ShouldBeTrue();
        dbContext.PlexLibraryAccessHistoryEvents.Add(
            new PlexLibraryAccessHistoryEvent
            {
                RefreshRunId = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow.AddDays(-1),
                State = PlexAccessState.Granted,
                PlexAccountId = plexAccount.Id,
                PlexServerId = library.PlexServerId,
                PlexLibraryId = libraryId,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var discoveries = new Queue<PlexServerDiscoveryResult>(
            new PlexServerDiscoveryResult[]
            {
                new([], null),
                new([], new HashSet<string>()),
                new([], new HashSet<string>()),
            }
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<AddOrUpdatePlexAccountServersCommand>(command =>
                        command.PlexAccountId == plexAccount.Id
                        && command.ServerAccessTokens.Count == 0
                        && command.ObservedServerIdentifiers == null
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new RefreshPlexServerAccessRapport(plexAccount.Id, plexAccount.DisplayName)))
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetAccessiblePlexServersCommand>(command => command.PlexAccountId == plexAccount.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(() => Result.Ok(discoveries.Dequeue()))
            .Verifiable(Times.Exactly(3));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == libraryId),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        // Server access refresh reports changes to its caller; notification handoff belongs to the account refresh.
        // Act
        var partial = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );
        partial.IsSuccess.ShouldBeTrue();
        partial.Value.RevokedLibraryAccess.ShouldBeEmpty();
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == plexAccount.Id, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.PlexAccountLibraries.AnyAsync(
                x => x.PlexAccountId == plexAccount.Id && x.PlexLibraryId == libraryId,
                CancellationToken
            )
        ).ShouldBeTrue();

        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Access.Count.ShouldBe(1);
        result
            .Value.RevokedLibraryAccess.SelectMany(x =>
                x.GetRevoked.Select(row => (x.PlexServerId, row.PlexLibraryId, row.PlexLibraryName))
            )
            .ShouldBe([(library.PlexServerId, library.Id, library.Name)]);
        var repeated = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Value.RevokedLibraryAccess.ShouldBeEmpty();
        var history = await dbContext
            .PlexLibraryAccessHistoryEvents.Where(x =>
                x.PlexAccountId == plexAccount.Id && x.PlexLibraryId == libraryId
            )
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .Select(x => x.State)
            .ToListAsync(CancellationToken);
        history.ShouldBe([PlexAccessState.Granted, PlexAccessState.Revoked]);
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == plexAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexAccountLibraries.AnyAsync(x => x.PlexAccountId == plexAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        (await dbContext.PlexLibraries.CountAsync(CancellationToken)).ShouldBe(1);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == libraryId),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRemoveOnlyTargetAccountAccess_WhenAllAccessibleServersAreRevoked()
    {
        // Arrange
        await SetupDatabase(66198, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
            config.PlexTvShowLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var plexAccounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var revokedAccount = plexAccounts[0];
        var retainedAccount = plexAccounts[1];
        (
            await dbContext.PlexAccountLibraries.CountAsync(
                x => x.PlexAccountId == revokedAccount.Id,
                CancellationToken
            )
        ).ShouldBeGreaterThan(0);

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetAccessiblePlexServersCommand>(command => command.PlexAccountId == revokedAccount.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexServerDiscoveryResult([], new HashSet<string>())))
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(revokedAccount.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Access.Count.ShouldBe(2);
        var historicalOwners = await dbContext
            .PlexLibraryAccessHistoryEvents.Where(x => x.State == PlexAccessState.Revoked)
            .Select(x => x.PlexAccountId)
            .Distinct()
            .ToListAsync(CancellationToken);
        historicalOwners.ShouldBe([revokedAccount.Id]);
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == revokedAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexAccountLibraries.AnyAsync(x => x.PlexAccountId == revokedAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == retainedAccount.Id, CancellationToken)
        ).ShouldBeTrue();
        (
            await dbContext.PlexAccountLibraries.AnyAsync(x => x.PlexAccountId == retainedAccount.Id, CancellationToken)
        ).ShouldBeTrue();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldRemoveServerAndLibraryAccess_WhenPlexReturnsUnauthorized()
    {
        // Arrange
        await SetupDatabase(66199, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 2;
            config.PlexTvShowLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.FirstAsync(CancellationToken);
        var targetLibraryIds = await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == plexAccount.Id)
            .Select(x => x.PlexLibraryId)
            .OrderBy(x => x)
            .ToListAsync(CancellationToken);
        targetLibraryIds.Count.ShouldBe(8);

        var commandExecutor = Mock.Mock<ICommandExecutor>();
        commandExecutor
            .Setup(x =>
                x.Send(
                    It.Is<GetAccessiblePlexServersCommand>(command => command.PlexAccountId == plexAccount.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<PlexServerDiscoveryResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());
        foreach (var libraryId in targetLibraryIds)
        {
            commandExecutor
                .Setup(x =>
                    x.Send(
                        It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == libraryId),
                        It.IsAny<CancellationToken>()
                    )
                )
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Access.Count.ShouldBe(2);
        result.Value.RevokedLibraryAccess.ShouldBeEmpty();
        (
            await dbContext.PlexAccountServers.CountAsync(x => x.PlexAccountId == plexAccount.Id, CancellationToken)
        ).ShouldBe(0);
        (
            await dbContext.PlexAccountLibraries.CountAsync(x => x.PlexAccountId == plexAccount.Id, CancellationToken)
        ).ShouldBe(0);
        foreach (var libraryId in targetLibraryIds)
            commandExecutor.Verify(
                x =>
                    x.Send(
                        It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == libraryId),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    public async Task ShouldReturnOkResult_WhenThereAreAccessiblePlexServers()
    {
        // Arrange
        var seed = await SetupDatabase(65148, config =>
        {
            config.PlexAccountCount = 1;
        });

        var plexAccount = await IDbContext.PlexAccounts.FirstOrDefaultAsync(CancellationToken);
        plexAccount.ShouldNotBeNull();

        var plexServers = FakeData.GetPlexServer(seed).Generate(10);
        var serverAccessTokens = FakeData.GetServerAccessTokenDTO(seed, plexAccount, plexServers);

        var list = plexServers
            .Select(x => new PlexServerAccessDTO
            {
                PlexServer = x,
                AccessToken = serverAccessTokens.FirstOrDefault(y => y.MachineIdentifier == x.MachineIdentifier)!,
            })
            .ToList();

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetAccessiblePlexServersCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                Result.Ok(
                    new PlexServerDiscoveryResult(
                        list,
                        new HashSet<string>(list.Select(x => x.PlexServer.MachineIdentifier))
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.SetupCommand<Result<PlexServerRapport>>(x => x is AddOrUpdatePlexServersCommand)
            .ReturnsAsync(Result.Ok(new PlexServerRapport()))
            .Verifiable(Times.Once());
        Mock.SetupCommand<Result<RefreshPlexServerAccessRapport>>(x => x is AddOrUpdatePlexAccountServersCommand)
            .ReturnsAsync(Result.Ok(new RefreshPlexServerAccessRapport(plexAccount.Id, plexAccount.DisplayName)))
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldPreserveMissingConnections_WhenServerDiscoveryIsPartial()
    {
        // Arrange
        await SetupDatabase(66199, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var access = new PlexServerAccessDTO
        {
            PlexServer = server,
            AccessToken = new ServerAccessTokenDTO
            {
                PlexAccountId = plexAccount.Id,
                MachineIdentifier = server.MachineIdentifier,
                AccessToken = "token-1",
                IsServerOwned = true,
            },
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetAccessiblePlexServersCommand>(c => c.PlexAccountId == plexAccount.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexServerDiscoveryResult([access], ObservedServerIdentifiers: null)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<AddOrUpdatePlexServersCommand>(c => c.PreserveMissingConnections && c.PlexServers.Count == 1),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexServerRapport()))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<AddOrUpdatePlexAccountServersCommand>(c =>
                        c.PlexAccountId == plexAccount.Id && c.ObservedServerIdentifiers == null
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new RefreshPlexServerAccessRapport(plexAccount.Id, plexAccount.DisplayName)))
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveAccessAndNotNotify_WhenAccessibleServerRetrievalFails(bool cancelled)
    {
        // Arrange
        await SetupDatabase(66200, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });
        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var before = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
            })
            .ToListAsync(CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetAccessiblePlexServersCommand>(command => command.PlexAccountId == plexAccount.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                cancelled
                    ? ResultExtensions.TaskIsCancelled("Plex retrieval").ToResult<PlexServerDiscoveryResult>()
                    : Result.Fail<PlexServerDiscoveryResult>("Plex retrieval failed")
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(plexAccount.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        var after = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe(before);
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
