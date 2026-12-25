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
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldRemoveOnlyTargetAccountAccess_WhenAllAccessibleServersAreRevoked(
        bool tokenMissing,
        bool cancellationFails
    )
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
        var links = dbContext
            .PlexAccountLibraries.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            });
        var target = await links.Where(x => x.PlexAccountId == revokedAccount.Id).ToListAsync(CancellationToken);
        var retained = await links.Where(x => x.PlexAccountId == retainedAccount.Id).ToListAsync(CancellationToken);
        target.Count.ShouldBe(8);
        retained
            .Select(x => (x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(target.Select(x => (x.PlexServerId, x.PlexLibraryId)));
        var affectedServer = target[0].PlexServerId;
        if (tokenMissing)
            (
                await dbContext
                    .PlexAccountServers.Where(x =>
                        x.PlexAccountId == retainedAccount.Id && x.PlexServerId == affectedServer
                    )
                    .ExecuteUpdateAsync(p => p.SetProperty(x => x.AuthToken, string.Empty), CancellationToken)
            ).ShouldBe(1);
        var attemptedIds = new List<int>();
        var failure = new Error("First sync did not stop");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), CancellationToken.None))
            .ReturnsAsync(
                (ICommand<Result> cmd, CancellationToken _) =>
                {
                    attemptedIds.Add(((CancelLibrarySyncJobCommand)cmd).PlexLibraryId);
                    return cancellationFails && attemptedIds.Count == 1 ? Result.Fail(failure) : Result.Ok();
                }
            )
            .Verifiable(Times.Exactly(tokenMissing ? 4 : 0));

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
        result.IsSuccess.ShouldBe(!cancellationFails);
        result.IsCancelled.ShouldBeFalse();
        if (cancellationFails)
            result.Errors.Single().ShouldBeSameAs(failure);
        else
            result.Errors.ShouldBeEmpty();
        var report = result.ValueOrDefault.ShouldNotBeNull();
        (report.PlexAccountId, report.PlexAccountName).ShouldBe((revokedAccount.Id, revokedAccount.DisplayName));
        report
            .Access.Select(x => (x.PlexServerId, x.State))
            .Order()
            .ShouldBe(
                target.Select(x => x.PlexServerId).Distinct().Order().Select(id => (id, PlexAccessState.Revoked))
            );
        var history = await dbContext
            .PlexLibraryAccessHistoryEvents.Where(x => x.State == PlexAccessState.Revoked)
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        history
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(target.Select(x => (x.PlexAccountId, (int?)x.PlexServerId, (int?)x.PlexLibraryId)));
        report
            .RevokedLibraryAccess.SelectMany(x => x.Data)
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => (x.PlexServerId, x.PlexLibraryId, x.State))
            .ShouldBe(target.Select(x => (x.PlexServerId, x.PlexLibraryId, PlexAccessState.Revoked)));
        (await links.ToListAsync(CancellationToken)).ShouldBe(retained);
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == revokedAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexAccountLibraries.AnyAsync(x => x.PlexAccountId == revokedAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        (
            await dbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == retainedAccount.Id, CancellationToken)
        ).ShouldBeTrue();
        attemptedIds
            .Order()
            .ShouldBe(target.Where(x => tokenMissing && x.PlexServerId == affectedServer).Select(x => x.PlexLibraryId));
        Mock.Mock<ICommandExecutor>().Verify();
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
        (await dbContext.PlexLibraryAccessHistoryEvents.CountAsync(CancellationToken)).ShouldBe(0);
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
        commandExecutor.Verify();
    }

    [Test]
    [Arguments(false, "unauthorized")]
    [Arguments(true, "unauthorized")]
    [Arguments(false, "empty")]
    [Arguments(true, "empty")]
    [Arguments(false, "granted")]
    [Arguments(true, "granted")]
    public async Task ShouldDiscardDiscovery_WhenAccountIsDeletedOrTokenChanges(bool deleted, string response)
    {
        // Arrange
        await SetupDatabase(66201, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var link = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var library = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        (link.PlexAccountId, link.PlexServerId).ShouldBe((account.Id, server.Id));
        (library.PlexAccountId, library.PlexServerId).ShouldBe((account.Id, server.Id));
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetAccessiblePlexServersCommand(account.Id), CancellationToken))
            .Returns(async () =>
            {
                using var editor = IDbContext;
                if (deleted)
                    (await editor.PlexAccounts.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
                else
                    (
                        await editor.PlexAccounts.ExecuteUpdateAsync(
                            p =>
                                p.SetProperty(x => x.Password, string.Empty)
                                    .SetProperty(x => x.CustomAuthenticationToken, "replacement-token"),
                            CancellationToken
                        )
                    ).ShouldBe(1);
                if (response == "unauthorized")
                    return Result.Fail<PlexServerDiscoveryResult>("Unauthorized").AddPlex401UnauthorizedError();
                if (response == "empty")
                    return Result.Ok(new PlexServerDiscoveryResult([], new HashSet<string>()));
                var token = FakeData.GetServerAccessTokenDTO(new Seed(66202), account, [server]).Single();
                return Result.Ok(
                    new PlexServerDiscoveryResult(
                        [new PlexServerAccessDTO { PlexServer = server, AccessToken = token }],
                        new HashSet<string> { server.MachineIdentifier }
                    )
                );
            })
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(account.Id)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ToResultDTO().StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        result.Errors.Count.ShouldBe(1);
        result.ValueOrDefault.ShouldBeNull();
        using var after = IDbContext;
        (await after.PlexServers.SingleAsync(CancellationToken)).Id.ShouldBe(server.Id);
        (await after.PlexLibraries.SingleAsync(CancellationToken)).Id.ShouldBe(library.PlexLibraryId);
        (await after.PlexLibraryAccessHistoryEvents.CountAsync(CancellationToken)).ShouldBe(0);
        if (deleted)
        {
            (await after.PlexAccounts.CountAsync(CancellationToken)).ShouldBe(0);
            (await after.PlexAccountServers.CountAsync(CancellationToken)).ShouldBe(0);
            (await after.PlexAccountLibraries.CountAsync(CancellationToken)).ShouldBe(0);
        }
        else
        {
            (await after.PlexAccounts.SingleAsync(CancellationToken)).GetAuthToken.ShouldBe("replacement-token");
            var grant = await after.PlexAccountServers.SingleAsync(CancellationToken);
            (grant.PlexAccountId, grant.PlexServerId, grant.AuthToken).ShouldBe(
                (account.Id, server.Id, link.AuthToken)
            );
            var retained = await after.PlexAccountLibraries.SingleAsync(CancellationToken);
            (retained.PlexAccountId, retained.PlexServerId, retained.PlexLibraryId).ShouldBe(
                (account.Id, server.Id, library.PlexLibraryId)
            );
        }
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRollbackAllGrantsAndHistory_WhenServerUnlinkFailsAfterLibraryRemoval()
    {
        // Arrange
        await SetupDatabase(66203, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        using var db = IDbContext;
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var access = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        (access.PlexAccountId, access.PlexServerId).ShouldBe((grant.PlexAccountId, grant.PlexServerId));
        await ((DbContext)db).Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectServerUnlink BEFORE DELETE ON PlexAccountServers "
                + "WHEN NOT EXISTS (SELECT 1 FROM PlexAccountLibraries) BEGIN SELECT RAISE(ABORT, 'Late unlink failure'); END;",
            CancellationToken
        );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetAccessiblePlexServersCommand(grant.PlexAccountId), CancellationToken))
            .ReturnsAsync(Result.Ok(new PlexServerDiscoveryResult([], new HashSet<string>())))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new RefreshPlexServerAccessCommand(grant.PlexAccountId)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().ShouldBeOfType<ExceptionalError>();
        result.ValueOrDefault.ShouldBeNull();
        using var after = IDbContext;
        var retained = await after.PlexAccountServers.SingleAsync(CancellationToken);
        (retained.PlexAccountId, retained.PlexServerId, retained.AuthToken).ShouldBe(
            (grant.PlexAccountId, grant.PlexServerId, grant.AuthToken)
        );
        var link = await after.PlexAccountLibraries.SingleAsync(CancellationToken);
        (link.PlexAccountId, link.PlexServerId, link.PlexLibraryId).ShouldBe(
            (access.PlexAccountId, access.PlexServerId, access.PlexLibraryId)
        );
        (await after.PlexLibraryAccessHistoryEvents.CountAsync(CancellationToken)).ShouldBe(0);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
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

        var expectedMachineIdentifiers = list.Select(x => x.PlexServer.MachineIdentifier).ToList();
        var expectedObservedIdentifiers = new HashSet<string>(expectedMachineIdentifiers);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetAccessiblePlexServersCommand>(command => command.PlexAccountId == plexAccount.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexServerDiscoveryResult(list, expectedObservedIdentifiers)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<AddOrUpdatePlexServersCommand>(command =>
                        command
                            .PlexServers.Select(server => server.MachineIdentifier)
                            .SequenceEqual(expectedMachineIdentifiers) && !command.PreserveMissingConnections
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok(new PlexServerRapport()))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<AddOrUpdatePlexAccountServersCommand>(command =>
                        command.PlexAccountId == plexAccount.Id
                        && command
                            .ServerAccessTokens.Select(token => token.MachineIdentifier)
                            .SequenceEqual(expectedMachineIdentifiers)
                        && command.ObservedServerIdentifiers != null
                        && command.ObservedServerIdentifiers.SetEquals(expectedObservedIdentifiers)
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
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<INotificationHubService>()
            .Verify(
                x =>
                    x.SendRefreshNotificationAsync(
                        It.Is<List<RefreshDataType>>(types =>
                            types.SequenceEqual(
                                new[] { RefreshDataType.PlexServer, RefreshDataType.PlexServerConnection }
                            )
                        )
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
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
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<AddOrUpdatePlexServersCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<AddOrUpdatePlexAccountServersCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
