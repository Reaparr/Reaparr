namespace Reaparr.Application.UnitTests;

public class AddOrUpdatePlexAccountServersCommandHandlerUnitTests
    : BaseCommandUnitTest<AddOrUpdatePlexAccountServersCommand>
{
    [Test]
    public async Task ShouldRejectCommand_WhenPlexAccountIdIsInvalid()
    {
        // Arrange
        var command = new AddOrUpdatePlexAccountServersCommand(0, [], null);

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }

    [Test]
    public async Task ShouldReturnNotFoundAndPreserveAccess_WhenPlexAccountDoesNotExist()
    {
        // Arrange
        await SetupDatabase(71001, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        var plexServers = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync();
        var missingPlexAccountId = 999;
        var before = await IDbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        var command = new AddOrUpdatePlexAccountServersCommand(
            missingPlexAccountId,
            [
                new ServerAccessTokenDTO
                {
                    PlexAccountId = missingPlexAccountId,
                    MachineIdentifier = plexServers[0].MachineIdentifier,
                    AccessToken = "missing-account-token",
                    IsServerOwned = true,
                },
            ],
            null
        );

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();
        var after = await IDbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        after.ShouldBe(before);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }

    [Test]
    public async Task ShouldAddExactAssociations_WhenAccountHasNoServerAccess()
    {
        // Arrange
        await SetupDatabase(71002, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 3;
        });
        var plexAccounts = await IDbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync();
        var plexServers = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync();
        var targetAccount = plexAccounts[0];
        var controlAccount = plexAccounts[1];
        await IDbContext.PlexAccountServers.Where(x => x.PlexAccountId == targetAccount.Id).ExecuteDeleteAsync();
        var targetBefore = await IDbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == targetAccount.Id)
            .ToListAsync();
        targetBefore.ShouldBeEmpty();
        var controlBefore = await IDbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == controlAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        controlBefore.Count.ShouldBe(plexServers.Count);
        var serverAccessTokens = plexServers
            .Select(
                (server, index) =>
                    new ServerAccessTokenDTO
                    {
                        PlexAccountId = targetAccount.Id,
                        MachineIdentifier = server.MachineIdentifier,
                        AccessToken = $"new-token-{server.Id}",
                        IsServerOwned = index % 2 == 0,
                    }
            )
            .ToList();
        var cancellationToken = CancellationToken;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<QueueMediaOverviewRebuildCommand>(command =>
                        command == new QueueMediaOverviewRebuildCommand()
                    ),
                    It.Is<CancellationToken>(token => token == cancellationToken)
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var startedAt = DateTime.UtcNow;

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new AddOrUpdatePlexAccountServersCommand(targetAccount.Id, serverAccessTokens, null)
        );
        var completedAt = DateTime.UtcNow;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.PlexAccountId.ShouldBe(targetAccount.Id);
        result.Value.PlexAccountName.ShouldBe(targetAccount.DisplayName);
        var expectedRapport = plexServers
            .Select(server => new RefreshPlexServerAccessRapportRow(PlexAccessState.Granted, server.Id, server.Name))
            .OrderBy(x => x.PlexServerId)
            .ToList();
        result.Value.Access.OrderBy(x => x.PlexServerId).ToList().ShouldBe(expectedRapport);

        var targetAfter = await IDbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == targetAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.AuthTokenCreationDate,
                x.IsServerOwned,
            })
            .ToListAsync();
        var expectedTargetAfter = serverAccessTokens
            .Join(
                plexServers,
                token => token.MachineIdentifier,
                server => server.MachineIdentifier,
                (token, server) =>
                    new
                    {
                        PlexAccountId = targetAccount.Id,
                        PlexServerId = server.Id,
                        AuthToken = token.AccessToken,
                        token.IsServerOwned,
                    }
            )
            .OrderBy(x => x.PlexServerId)
            .ToList();
        targetAfter
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToList()
            .ShouldBe(expectedTargetAfter);
        targetAfter.ShouldAllBe(x => x.AuthTokenCreationDate >= startedAt && x.AuthTokenCreationDate <= completedAt);
        var controlAfter = await IDbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == controlAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        controlAfter.ShouldBe(controlBefore);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldUpdateRetainedAndRevokeOnlyConfirmedMissingAssociations_WhenAccessSetChanges(bool complete)
    {
        // Arrange
        await SetupDatabase(71003, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 3;
        });
        var dbContext = IDbContext;
        var plexAccounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync();
        var plexServers = await dbContext.PlexServers.OrderBy(x => x.Id).ToListAsync();
        var targetAccount = plexAccounts[0];
        var controlAccount = plexAccounts[1];
        var targetLinks = await dbContext
            .PlexAccountServers.AsTracking()
            .Where(x => x.PlexAccountId == targetAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync();
        targetLinks.Count.ShouldBe(plexServers.Count);
        foreach (var link in targetLinks)
        {
            link.AuthToken = $"old-token-{link.PlexServerId}";
            link.AuthTokenCreationDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            link.IsServerOwned = true;
        }
        await dbContext.SaveChangesAsync();
        var targetBefore = await dbContext
            .PlexAccountServers.AsNoTracking()
            .Where(x => x.PlexAccountId == targetAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        targetBefore.Select(x => x.PlexServerId).ShouldBe(plexServers.Select(x => x.Id));
        var controlBefore = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == controlAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        controlBefore.Count.ShouldBe(plexServers.Count);
        (
            await dbContext
                .PlexServers.Where(x => x.Id == plexServers[1].Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        var retainedServers = new[] { plexServers[0], plexServers[2] };
        var serverAccessTokens = retainedServers
            .Select(
                (server, index) =>
                    new ServerAccessTokenDTO
                    {
                        PlexAccountId = targetAccount.Id,
                        MachineIdentifier = server.MachineIdentifier,
                        AccessToken = $"updated-token-{server.Id}",
                        IsServerOwned = index == 1,
                    }
            )
            .ToList();
        var observed = complete ? retainedServers.Select(x => x.MachineIdentifier).ToHashSet() : null;
        var cancellationToken = CancellationToken;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<QueueMediaOverviewRebuildCommand>(command =>
                        command == new QueueMediaOverviewRebuildCommand()
                    ),
                    It.Is<CancellationToken>(token => token == cancellationToken)
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var startedAt = DateTime.UtcNow;

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new AddOrUpdatePlexAccountServersCommand(targetAccount.Id, serverAccessTokens, observed)
        );
        var completedAt = DateTime.UtcNow;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.PlexAccountId.ShouldBe(targetAccount.Id);
        result.Value.PlexAccountName.ShouldBe(targetAccount.DisplayName);
        var expectedRapport = new List<RefreshPlexServerAccessRapportRow>
        {
            new(PlexAccessState.Updated, plexServers[0].Id, plexServers[0].Name),
            new(PlexAccessState.Updated, plexServers[2].Id, plexServers[2].Name),
        };
        if (complete)
            expectedRapport.Insert(1, new(PlexAccessState.Revoked, plexServers[1].Id, plexServers[1].Name));
        result.Value.Access.OrderBy(x => x.PlexServerId).ToList().ShouldBe(expectedRapport);

        var targetAfter = await dbContext
            .PlexAccountServers.AsNoTracking()
            .Where(x => x.PlexAccountId == targetAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.AuthTokenCreationDate,
                x.IsServerOwned,
            })
            .ToListAsync();
        var expectedTargetAfter = serverAccessTokens
            .Join(
                retainedServers,
                token => token.MachineIdentifier,
                server => server.MachineIdentifier,
                (token, server) =>
                    new
                    {
                        PlexAccountId = targetAccount.Id,
                        PlexServerId = server.Id,
                        AuthToken = token.AccessToken,
                        token.IsServerOwned,
                    }
            )
            .OrderBy(x => x.PlexServerId)
            .ToList();
        if (!complete)
            expectedTargetAfter.Insert(1, targetBefore[1]);
        targetAfter
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToList()
            .ShouldBe(expectedTargetAfter);
        targetAfter
            .Where(x => x.PlexServerId != plexServers[1].Id)
            .ShouldAllBe(x => x.AuthTokenCreationDate >= startedAt && x.AuthTokenCreationDate <= completedAt);
        var controlAfter = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == controlAccount.Id)
            .OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        controlAfter.ShouldBe(controlBefore);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldIgnoreInvalidAndUnknownTokens_WhenMixedWithValidToken()
    {
        // Arrange
        await SetupDatabase(71004, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        var plexAccount = await IDbContext.PlexAccounts.SingleAsync();
        var plexServers = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync();
        await IDbContext.PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id).ExecuteDeleteAsync();
        var serverAccessTokens = new List<ServerAccessTokenDTO>
        {
            new()
            {
                PlexAccountId = plexAccount.Id,
                MachineIdentifier = plexServers[0].MachineIdentifier,
                AccessToken = "valid-token",
                IsServerOwned = true,
            },
            new()
            {
                PlexAccountId = plexAccount.Id,
                MachineIdentifier = plexServers[1].MachineIdentifier,
                AccessToken = " ",
                IsServerOwned = false,
            },
            new()
            {
                PlexAccountId = plexAccount.Id,
                MachineIdentifier = "unknown-machine-identifier",
                AccessToken = "unknown-server-token",
                IsServerOwned = true,
            },
        };
        var cancellationToken = CancellationToken;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<QueueMediaOverviewRebuildCommand>(command =>
                        command == new QueueMediaOverviewRebuildCommand()
                    ),
                    It.Is<CancellationToken>(token => token == cancellationToken)
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new AddOrUpdatePlexAccountServersCommand(plexAccount.Id, serverAccessTokens, null)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Access.ShouldBe([
            new RefreshPlexServerAccessRapportRow(PlexAccessState.Granted, plexServers[0].Id, plexServers[0].Name),
        ]);
        var associations = await IDbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        associations.ShouldBe([
            new
            {
                PlexAccountId = plexAccount.Id,
                PlexServerId = plexServers[0].Id,
                AuthToken = "valid-token",
                IsServerOwned = true,
            },
        ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRecoverInterruptedLibraryUnlinkOnlyAfterCompleteDiscovery(bool complete)
    {
        // Arrange
        await SetupDatabase(71008, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var account = accounts[0];
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var retained = servers[0];
        var missing = servers[1];
        var libraries = db.PlexLibraries.OrderBy(x => x.Id).Select(x => new { x.Id, x.PlexServerId });
        var catalog = await libraries.ToArrayAsync(CancellationToken);
        var orphanId = catalog.Single(x => x.PlexServerId == missing.Id).Id;
        (
            await db
                .PlexAccountServers.Where(x => x.PlexAccountId == account.Id && x.PlexServerId == missing.Id)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);
        var grants = db
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
            });
        var existing = await grants.ToArrayAsync(CancellationToken);
        existing
            .Select(x => (x.PlexAccountId, x.PlexServerId))
            .ShouldBe([(account.Id, retained.Id), (accounts[1].Id, retained.Id), (accounts[1].Id, missing.Id)]);
        var links = db
            .PlexAccountLibraries.IgnoreQueryFilters()
            .OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            });
        var before = await links.ToArrayAsync(CancellationToken);
        before.Length.ShouldBe(4);
        var orphan = before.Single(x => x.PlexAccountId == account.Id && x.PlexLibraryId == orphanId);
        var command = new AddOrUpdatePlexAccountServersCommand(
            account.Id,
            [
                new ServerAccessTokenDTO
                {
                    PlexAccountId = account.Id,
                    MachineIdentifier = retained.MachineIdentifier,
                    AccessToken = "updated-server-token",
                    IsServerOwned = true,
                },
            ],
            complete ? new HashSet<string> { retained.MachineIdentifier } : null
        );
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var report = result.Value;
        var expected = new List<RefreshPlexServerAccessRapportRow>
        {
            new(PlexAccessState.Updated, retained.Id, retained.Name),
        };
        if (complete)
            expected.Add(new(PlexAccessState.Revoked, missing.Id, missing.Name));
        report.Access.ShouldBe(expected);
        if (complete)
        {
            var revoked = report
                .Access.Where(x => x.State == PlexAccessState.Revoked)
                .Select(x => x.PlexServerId)
                .ToArray();
            var removal = await RevokeServerLibraryLinks.ExecuteAsync(
                Mock.Container.Resolve<IReaparrDbContextFactory>(),
                report,
                revoked,
                CancellationToken
            );
            removal.IsSuccess.ShouldBeTrue();
            removal.Value.Single().Data.Single().PlexLibraryId.ShouldBe(orphanId);
            (
                await RevokeServerLibraryLinks.CancelSyncJobsWithoutEnabledAccessAsync(
                    db,
                    Mock.Mock<ICommandExecutor>().Object,
                    removal.Value,
                    CancellationToken
                )
            ).IsSuccess.ShouldBeTrue();
            var history = await db.PlexLibraryAccessHistoryEvents.SingleAsync(CancellationToken);
            (history.PlexAccountId, history.PlexServerId, history.PlexLibraryId, history.State).ShouldBe(
                (account.Id, missing.Id, orphanId, PlexAccessState.Revoked)
            );
        }
        else
            (await db.PlexLibraryAccessHistoryEvents.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await links.ToArrayAsync(CancellationToken)).ShouldBe(complete ? before.Except([orphan]) : before);
        (await libraries.ToArrayAsync(CancellationToken)).ShouldBe(catalog);
        (await grants.ToArrayAsync(CancellationToken)).ShouldBe([
            existing[0] with
            {
                AuthToken = "updated-server-token",
            },
            existing[1],
            existing[2],
        ]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreserveAllGrants_WhenCredentialChangesOrLateRemovalFails(bool replaced)
    {
        // Arrange
        await SetupDatabase(71006, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var retained = await db.PlexServers.OrderBy(x => x.Id).FirstAsync(CancellationToken);
        var grants = db
            .PlexAccountServers.OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.AuthTokenCreationDate,
                x.IsServerOwned,
            });
        var before = await grants.ToListAsync(CancellationToken);
        before.Count.ShouldBe(2);
        before[0].PlexServerId.ShouldBe(retained.Id);
        var command = new AddOrUpdatePlexAccountServersCommand(
            account.Id,
            [
                new ServerAccessTokenDTO
                {
                    PlexAccountId = account.Id,
                    MachineIdentifier = retained.MachineIdentifier,
                    AccessToken = "new-server-token",
                    IsServerOwned = !before[0].IsServerOwned,
                },
            ],
            new HashSet<string> { retained.MachineIdentifier }
        )
        {
            ExpectedAccountToken = account.GetAuthToken,
        };
        if (replaced)
            (
                await db.PlexAccounts.ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.Password, string.Empty)
                            .SetProperty(x => x.CustomAuthenticationToken, "replacement-token"),
                    CancellationToken
                )
            ).ShouldBe(1);
        else
            await ((DbContext)db).Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER RejectLateRemoval BEFORE DELETE ON PlexAccountServers "
                    + "WHEN EXISTS (SELECT 1 FROM PlexAccountServers WHERE AuthToken = 'new-server-token') "
                    + "BEGIN SELECT RAISE(ABORT, 'Late grant removal failed'); END;",
                CancellationToken
            );

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ValueOrDefault.ShouldBeNull();
        if (replaced)
            result.ToResultDTO().StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        else
            result
                .Errors.Single()
                .ShouldBeOfType<ExceptionalError>()
                .Exception.Message.ShouldContain("Late grant removal failed");
        (await grants.ToListAsync(CancellationToken)).ShouldBe(before);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRestoreOnlyTheLostGrant_WhenSharedServerReturns(bool rebuildCancelled)
    {
        // Arrange
        await SetupDatabase(71007, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 1;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = accounts[0];
        var control = accounts[1];
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var grants = db
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.AuthTokenCreationDate,
                x.IsServerOwned,
            });
        var before = await grants.ToListAsync(CancellationToken);
        before
            .Select(x => (x.PlexAccountId, x.PlexServerId))
            .ShouldBe([(target.Id, server.Id), (control.Id, server.Id)]);
        var rebuild = rebuildCancelled ? ResultExtensions.TaskIsCancelled("Rebuild") : Result.Ok();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .SetupSequence(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .ReturnsAsync(rebuild);
        var removal = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new AddOrUpdatePlexAccountServersCommand(target.Id, [], new HashSet<string>())
            {
                ExpectedAccountToken = target.GetAuthToken,
            }
        );
        removal.IsSuccess.ShouldBeTrue();
        removal.Errors.ShouldBeEmpty();
        removal.Value.Access.ShouldBe([
            new RefreshPlexServerAccessRapportRow(PlexAccessState.Revoked, server.Id, server.Name),
        ]);
        (await grants.ToListAsync(CancellationToken)).ShouldBe([before[1]]);
        var restored = new ServerAccessTokenDTO
        {
            PlexAccountId = target.Id,
            MachineIdentifier = server.MachineIdentifier,
            AccessToken = "restored-server-token",
            IsServerOwned = !before[0].IsServerOwned,
        };
        var started = DateTime.UtcNow;

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new AddOrUpdatePlexAccountServersCommand(
                target.Id,
                [restored],
                new HashSet<string> { server.MachineIdentifier }
            )
            {
                ExpectedAccountToken = target.GetAuthToken,
            }
        );

        // Assert
        result.IsSuccess.ShouldBe(!rebuildCancelled);
        result.IsCancelled.ShouldBe(rebuildCancelled);
        result.Errors.ShouldBe(rebuild.Errors);
        var report = result.ValueOrDefault.ShouldNotBeNull();
        (report.PlexAccountId, report.PlexAccountName).ShouldBe((target.Id, target.DisplayName));
        report.Access.ShouldBe([
            new RefreshPlexServerAccessRapportRow(PlexAccessState.Granted, server.Id, server.Name),
        ]);
        var after = await grants.ToListAsync(CancellationToken);
        after.Count.ShouldBe(2);
        after[1].ShouldBe(before[1]);
        var grant = after[0];
        (grant.PlexAccountId, grant.PlexServerId, grant.AuthToken, grant.IsServerOwned).ShouldBe(
            (target.Id, server.Id, restored.AccessToken, restored.IsServerOwned)
        );
        grant.AuthTokenCreationDate.ShouldBeInRange(started, DateTime.UtcNow);
        executor.Verify(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken), Times.Exactly(2));
        executor.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPersistAccessAndReturnFailure_WhenMediaOverviewRebuildFails()
    {
        // Arrange
        await SetupDatabase(71005, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
        });
        var plexAccount = await IDbContext.PlexAccounts.SingleAsync();
        var plexServer = await IDbContext.PlexServers.SingleAsync();
        await IDbContext.PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id).ExecuteDeleteAsync();
        var serverAccessToken = new ServerAccessTokenDTO
        {
            PlexAccountId = plexAccount.Id,
            MachineIdentifier = plexServer.MachineIdentifier,
            AccessToken = "persisted-before-rebuild-failure",
            IsServerOwned = false,
        };
        var cancellationToken = CancellationToken;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<QueueMediaOverviewRebuildCommand>(command =>
                        command == new QueueMediaOverviewRebuildCommand()
                    ),
                    It.Is<CancellationToken>(token => token == cancellationToken)
                )
            )
            .ReturnsAsync(Result.Fail("Rebuild failed"))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<RefreshPlexServerAccessRapport>(
            new AddOrUpdatePlexAccountServersCommand(plexAccount.Id, [serverAccessToken], null)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldBe("Rebuild failed");
        var report = result.ValueOrDefault.ShouldNotBeNull();
        report.PlexAccountId.ShouldBe(plexAccount.Id);
        report.Access.ShouldBe([
            new RefreshPlexServerAccessRapportRow(PlexAccessState.Granted, plexServer.Id, plexServer.Name),
        ]);
        var associations = await IDbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccount.Id)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
                x.IsServerOwned,
            })
            .ToListAsync();
        associations.ShouldBe([
            new
            {
                PlexAccountId = plexAccount.Id,
                PlexServerId = plexServer.Id,
                AuthToken = serverAccessToken.AccessToken,
                serverAccessToken.IsServerOwned,
            },
        ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
