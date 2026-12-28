namespace Reaparr.Application.UnitTests;

public class AddOrUpdatePlexLibrariesCommandUnitTests : BaseUnitTest<AddOrUpdatePlexLibrariesCommandHandler>
{
    [Before(Test)]
    public void SetupComparisonJobLifecycle()
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<InvalidateLibraryComparisonJobsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
    }

    [Test]
    public async Task ShouldCanonicalizeOnlyRefreshedLibraryTypeAndRestoreMediaCount_WhenStoredTypeIsLegacyArtist()
    {
        // Arrange
        await SetupDatabase(62614, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMusicLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        var targetId = libraries[0].Id;
        var controlId = libraries[1].Id;
        var updatedAt = new DateTime(2026, 10, 8, 12, 0, 0, DateTimeKind.Utc);
        await dbContext
            .PlexLibraries.Where(x => x.Id == targetId)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.MusicArtistCount, 7)
                        .SetProperty(x => x.UpdatedAt, updatedAt)
                        .SetProperty(x => x.SyncedContentChangedAt, x => x.ContentChangedAt)
                        .SetProperty(x => x.Outdated, false),
                CancellationToken
            );
        await dbContext.ExecuteSqlInterpolatedAsync(
            $"UPDATE PlexLibraries SET Type = 'Artist' WHERE Id = {targetId} OR Id = {controlId}",
            CancellationToken
        );
        var target = await dbContext.PlexLibraries.SingleAsync(x => x.Id == targetId, CancellationToken);
        target.Type.ShouldBe(PlexMediaType.MusicArtist);
        target.MusicArtistCount.ShouldBe(7);
        target.MediaCount.ShouldBe(-1);
        (
            await dbContext
                .PlexLibraries.Where(x => x.Type == PlexMediaType.MusicArtist)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBeEmpty();
        var beforeAccess = await dbContext
            .PlexAccountLibraries.OrderBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(CancellationToken);
        beforeAccess
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe([
                (account.Id, target.PlexServerId, targetId),
                (account.Id, libraries[1].PlexServerId, controlId),
            ]);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = account.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [target.PlexServerId] = new List<PlexLibrary> { target }.ToApiLibraries(updatedAt),
            },
        };
        var pipeline = new ValidationPipeline<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>([
            new AddOrUpdatePlexLibrariesValidator(),
        ]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<InvalidateLibraryComparisonJobsCommand>(), CancellationToken))
            .Returns(
                (ICommand<Result> command, CancellationToken token) =>
                    new ValidationPipeline<InvalidateLibraryComparisonJobsCommand, Result>([
                        new InvalidateLibraryComparisonJobsCommandValidator(),
                    ]).ExecuteAsync(
                        (InvalidateLibraryComparisonJobsCommand)command,
                        () => Task.FromResult(Result.Ok()),
                        token
                    )
            )
            .Verifiable(Times.Never());

        // Act
        var result = await pipeline.ExecuteAsync(
            request,
            () => Sut.ExecuteAsync(request, CancellationToken),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var rapport = result.Value.Single();
        rapport.PlexServerId.ShouldBe(target.PlexServerId);
        rapport.Data.ShouldBe([
            new PlexLibraryAccessRow(PlexAccessState.Updated, target.PlexServerId, targetId, target.Name),
        ]);
        (await dbContext.PlexLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(
            new[] { targetId, controlId }.Order()
        );
        (
            await dbContext
                .PlexLibraries.Where(x => x.Type == PlexMediaType.MusicArtist)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe([targetId]);
        var refreshed = await dbContext.PlexLibraries.SingleAsync(x => x.Id == targetId, CancellationToken);
        (
            refreshed.Id,
            refreshed.PlexServerId,
            refreshed.Uuid,
            refreshed.MusicArtistCount,
            refreshed.MediaCount
        ).ShouldBe((targetId, target.PlexServerId, target.Uuid, 7, 7));
        refreshed.SyncedAt.ShouldBe(target.SyncedAt);
        refreshed.DefaultDestinationId.ShouldBe(target.DefaultDestinationId);
        refreshed.Outdated.ShouldBeFalse();
        (await dbContext.PlexLibraries.SingleAsync(x => x.Id == controlId, CancellationToken)).MediaCount.ShouldBe(-1);
        (
            await dbContext
                .PlexAccountLibraries.OrderBy(x => x.PlexServerId)
                .Select(x => new
                {
                    x.PlexAccountId,
                    x.PlexServerId,
                    x.PlexLibraryId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(beforeAccess);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.LibraryAccessChanged(
                        account.Id,
                        It.IsAny<Guid>(),
                        It.Is<IReadOnlyCollection<PlexLibraryAccessRapport>>(reports =>
                            reports.Count == 1
                            && reports.Single().Data.Count == 1
                            && reports.Single().Data.Single().State == PlexAccessState.Updated
                            && reports.Single().Data.Single().PlexServerId == target.PlexServerId
                            && reports.Single().Data.Single().PlexLibraryId == targetId
                        )
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldCancelOnlyRevokedLibraryWithoutEnabledAccountAccess_WhenLibrariesAreReconciled()
    {
        // Arrange
        await SetupDatabase(62615, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 3;
            config.PlexAccountCount = 2;
        });
        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var plexAccount = accounts[0];
        var otherAccount = accounts[1];
        var libraries = await dbContext.PlexLibraries.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var retainedLibrary = libraries[0];
        var retainedByOtherAccountLibrary = libraries[1];
        var revokedLibrary = libraries[2];
        var accessBefore = await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == plexAccount.Id || x.PlexAccountId == otherAccount.Id)
            .OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexLibraryId)
            .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        accessBefore.ShouldBe([
            new { PlexAccountId = plexAccount.Id, PlexLibraryId = retainedLibrary.Id },
            new { PlexAccountId = plexAccount.Id, PlexLibraryId = retainedByOtherAccountLibrary.Id },
            new { PlexAccountId = plexAccount.Id, PlexLibraryId = revokedLibrary.Id },
            new { PlexAccountId = otherAccount.Id, PlexLibraryId = retainedLibrary.Id },
            new { PlexAccountId = otherAccount.Id, PlexLibraryId = retainedByOtherAccountLibrary.Id },
            new { PlexAccountId = otherAccount.Id, PlexLibraryId = revokedLibrary.Id },
        ]);
        await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == otherAccount.Id && x.PlexLibraryId == revokedLibrary.Id)
            .ExecuteDeleteAsync(CancellationToken);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [retainedLibrary.PlexServerId] = new List<PlexLibrary> { retainedLibrary }.ToApiLibraries(
                    DateTime.UtcNow
                ),
            },
        };
        var commandExecutor = Mock.Mock<ICommandExecutor>();
        commandExecutor
            .Setup(x =>
                x.Send(
                    It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == revokedLibrary.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.LibraryAccessChanged(
                    plexAccount.Id,
                    It.IsAny<Guid>(),
                    It.Is<IReadOnlyCollection<PlexLibraryAccessRapport>>(reports =>
                        reports.Count == 1
                        && reports
                            .Single()
                            .GetUpdated.Select(row => row.PlexLibraryId)
                            .SequenceEqual(new[] { retainedLibrary.Id })
                        && reports
                            .Single()
                            .GetRevoked.Select(row => row.PlexLibraryId)
                            .OrderBy(id => id)
                            .SequenceEqual(
                                new[] { retainedByOtherAccountLibrary.Id, revokedLibrary.Id }.OrderBy(id => id)
                            )
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var accessAfter = await dbContext
            .PlexAccountLibraries.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexLibraryId)
            .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        accessAfter.ShouldBe([
            new { PlexAccountId = plexAccount.Id, PlexLibraryId = retainedLibrary.Id },
            new { PlexAccountId = otherAccount.Id, PlexLibraryId = retainedLibrary.Id },
            new { PlexAccountId = otherAccount.Id, PlexLibraryId = retainedByOtherAccountLibrary.Id },
        ]);
        Mock.Mock<ITelemetry>().Verify();
        commandExecutor.Verify();
        foreach (var library in libraries)
            commandExecutor.Verify(
                x =>
                    x.Send(
                        It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == library.Id),
                        It.IsAny<CancellationToken>()
                    ),
                library.Id == revokedLibrary.Id ? Times.Once() : Times.Never()
            );
    }

    [Test]
    [Arguments("disabled")]
    [Arguments("unvalidated")]
    [Arguments("missing-token")]
    public async Task ShouldCancelSync_WhenOnlyRemainingAccountCannotSync(string reason)
    {
        // Arrange
        await SetupDatabase(62618, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
            config.PlexAccountCount = 2;
        });
        var dbContext = IDbContext;
        var accountIds = await dbContext
            .PlexAccounts.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        var plexAccountId = accountIds[0];
        var otherAccountId = accountIds[1];
        var libraries = await dbContext.PlexLibraries.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var sharedLibrary = libraries[0];
        var exclusiveLibrary = libraries[1];

        (
            await dbContext
                .PlexAccountLibraries.OrderBy(x => x.PlexAccountId)
                .ThenBy(x => x.PlexLibraryId)
                .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
                .ToListAsync(CancellationToken)
        )
            .Select(x => (x.PlexAccountId, x.PlexLibraryId))
            .ShouldBe([
                (plexAccountId, sharedLibrary.Id),
                (plexAccountId, exclusiveLibrary.Id),
                (otherAccountId, sharedLibrary.Id),
                (otherAccountId, exclusiveLibrary.Id),
            ]);
        var otherGrant = dbContext.PlexAccountServers.Where(x =>
            x.PlexAccountId == otherAccountId && x.PlexServerId == sharedLibrary.PlexServerId
        );
        (await otherGrant.WhereHasSyncToken().CountAsync(CancellationToken)).ShouldBe(1);
        if (reason == "missing-token")
            await otherGrant.ExecuteUpdateAsync(x => x.SetProperty(y => y.AuthToken, " "), CancellationToken);
        else if (reason == "disabled")
            await dbContext
                .PlexAccounts.Where(x => x.Id == otherAccountId)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        else
            await dbContext
                .PlexAccounts.Where(x => x.Id == otherAccountId)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsValidated, false), CancellationToken);
        await dbContext
            .PlexAccountLibraries.Where(x =>
                x.PlexAccountId == otherAccountId && x.PlexLibraryId == exclusiveLibrary.Id
            )
            .ExecuteDeleteAsync(CancellationToken);

        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccountId,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>> { [sharedLibrary.PlexServerId] = [] },
        };
        var pipeline = new ValidationPipeline<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>([
            new AddOrUpdatePlexLibrariesValidator(),
        ]);
        foreach (var library in libraries)
            Mock.Mock<ICommandExecutor>()
                .Setup(x => x.Send(new CancelLibrarySyncJobCommand(library.Id), CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());

        // Act
        var result = await pipeline.ExecuteAsync(
            request,
            () => Sut.ExecuteAsync(request, CancellationToken),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result
            .Value.Single()
            .GetRevoked.Select(x => x.PlexLibraryId)
            .OrderBy(id => id)
            .ShouldBe(libraries.Select(x => x.Id).OrderBy(id => id));
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
                Times.Exactly(2)
            );
        (
            await dbContext
                .PlexLibraryAccessHistoryEvents.Where(x => x.State == PlexAccessState.Revoked)
                .OrderBy(x => x.PlexLibraryId)
                .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
                .ToListAsync(CancellationToken)
        )
            .Select(x => (x.PlexAccountId, x.PlexLibraryId))
            .ShouldBe([(plexAccountId, sharedLibrary.Id), (plexAccountId, exclusiveLibrary.Id)]);
        (
            await dbContext
                .PlexAccountLibraries.Select(x => new { x.PlexAccountId, x.PlexLibraryId })
                .ToListAsync(CancellationToken)
        ).ShouldBe([new { PlexAccountId = otherAccountId, PlexLibraryId = sharedLibrary.Id }]);
    }

    [Test]
    public async Task ShouldFinishRevocationBookkeeping_WhenSyncCancellationFails()
    {
        // Arrange
        await SetupDatabase(62616, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
            config.PlexAccountCount = 1;
        });
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var retained = libraries[0];
        var revoked = libraries[1];
        var links = dbContext.PlexAccountLibraries.Where(x => x.PlexAccountId == account.Id);
        (
            await links.OrderBy(x => x.PlexLibraryId).Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)
        ).ShouldBe([retained.Id, revoked.Id]);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = account.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [retained.PlexServerId] = new List<PlexLibrary> { retained }.ToApiLibraries(DateTime.UtcNow),
            },
        };
        var cancellationError = new Error("Sync interruption failed");
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(revoked.Id))
            .ReturnsAsync(Result.Fail(cancellationError))
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { revoked.Id })
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new ScheduleAffectedLibraryComparisonJobsCommand(revoked.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().ShouldBeSameAs(cancellationError);
        (await links.Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)).ShouldBe([retained.Id]);
        var history = await dbContext
            .PlexLibraryAccessHistoryEvents.Where(x => x.State == PlexAccessState.Revoked)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .SingleAsync(CancellationToken);
        history.ShouldBe(
            new
            {
                PlexAccountId = account.Id,
                PlexServerId = (int?)revoked.PlexServerId,
                PlexLibraryId = (int?)revoked.Id,
            }
        );
        executor.Verify();
    }

    [Test]
    [Arguments(true, false, false, null)]
    [Arguments(false, true, false, null)]
    [Arguments(true, true, false, null)]
    [Arguments(false, false, true, null)]
    [Arguments(true, false, true, null)]
    [Arguments(false, false, false, "failed")]
    [Arguments(true, false, false, "failed")]
    [Arguments(false, false, false, "cancelled")]
    public async Task ShouldReconcileSyncAndComparisonsIndependently_WhenRestoringAndRevokingAccess(
        bool syncFails,
        bool invalidationFails,
        bool schedulingFails,
        string? revocationError
    )
    {
        // Arrange
        await SetupDatabase(62617, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 3;
            config.PlexAccountCount = 1;
        });
        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var libraries = await db.PlexLibraries.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(3);
        var retained = libraries[0];
        var restored = libraries[1];
        var revoked = libraries[2];
        foreach (var library in new[] { retained, restored })
        {
            library.SyncedAt = DateTime.UnixEpoch;
            library.SyncedContentChangedAt = library.ContentChangedAt;
            library.Outdated = false;
            db.LibrarySyncJobQueues.Add(
                new LibrarySyncJobQueue
                {
                    PlexServerId = serverId,
                    PlexLibraryId = library.Id,
                    Status = LibrarySyncJobStatus.Cancelled,
                    CreatedAt = DateTime.UnixEpoch,
                    Priority = library.Id,
                }
            );
        }
        (
            await db
                .PlexAccountLibraries.Where(x => x.PlexLibraryId == restored.Id)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);
        await db.SaveChangesAsync(CancellationToken);
        var links = db.PlexAccountLibraries.OrderBy(x => x.PlexLibraryId);
        (await links.Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)).ShouldBe([retained.Id, revoked.Id]);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = accountId,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [serverId] = new List<PlexLibrary> { retained, restored }.ToApiLibraries(DateTime.UnixEpoch),
            },
        };
        var syncError = new Error("Sync admission failed");
        var invalidationError = new Error("Comparison invalidation failed");
        var schedulingError = new Error("Comparison scheduling failed");
        var executor = Mock.Mock<ICommandExecutor>();
        var interruption = revocationError switch
        {
            "failed" => Result.Fail("Could not interrupt the revoked sync"),
            "cancelled" => ResultExtensions.TaskIsCancelled("Interrupted refresh"),
            _ => Result.Ok(),
        };
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(revoked.Id))
            .ReturnsAsync(interruption)
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<QueueLibrarySyncJobCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { restored.Id })
                        && c.CancelledLibraryIdsToResume != null
                        && c.CancelledLibraryIdsToResume.SetEquals(new[] { restored.Id })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(syncFails ? Result.Fail(syncError) : Result.Ok())
            .Verifiable(revocationError == "cancelled" ? Times.Never() : Times.Once());
        var affected = new[] { restored.Id, revoked.Id };
        executor
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.Order().SequenceEqual(affected)
                    ),
                    It.Is<CancellationToken>(token =>
                        revocationError == null
                            ? token == CancellationToken
                            : token.CanBeCanceled && !token.IsCancellationRequested
                    )
                )
            )
            .ReturnsAsync(invalidationFails ? Result.Fail(invalidationError) : Result.Ok())
            .Verifiable(Times.Once());
        foreach (var id in affected)
            Mock.SetupCommand(() => new ScheduleAffectedLibraryComparisonJobsCommand(id))
                .ReturnsAsync(schedulingFails && id == revoked.Id ? Result.Fail(schedulingError) : Result.Ok())
                .Verifiable(invalidationFails ? Times.Never() : Times.Once());
        var pipeline = new ValidationPipeline<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>([
            new AddOrUpdatePlexLibrariesValidator(),
        ]);

        // Act
        var result = await pipeline.ExecuteAsync(
            request,
            () => Sut.ExecuteAsync(request, CancellationToken),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(revocationError == "cancelled");
        var expectedErrors = interruption.Errors.ToList();
        if (syncFails)
            expectedErrors.Add(syncError);
        if (invalidationFails)
            expectedErrors.Add(invalidationError);
        if (schedulingFails)
            expectedErrors.Add(schedulingError);
        result.Errors.ShouldBe(expectedErrors);
        (await db.PlexLibraries.SingleAsync(x => x.Id == restored.Id, CancellationToken)).Outdated.ShouldBeFalse();
        var saved = await links.ToListAsync(CancellationToken);
        saved
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe([(accountId, serverId, retained.Id), (accountId, serverId, restored.Id)]);
        var history = await db
            .PlexLibraryAccessHistoryEvents.OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        history.ShouldAllBe(x => x.PlexAccountId == accountId && x.PlexServerId == serverId);
        history
            .Select(x => (x.PlexLibraryId, x.State))
            .ShouldBe([
                (retained.Id, PlexAccessState.Granted),
                (restored.Id, PlexAccessState.Granted),
                (revoked.Id, PlexAccessState.Revoked),
            ]);
        executor.Verify();
        executor.VerifyNoOtherCalls();

        if (!syncFails || invalidationFails || schedulingFails || revocationError is not null)
            return;

        // The next unchanged refresh has no new grant to distinguish these two cancelled jobs.
        var jobs = db.LibrarySyncJobQueues.AsNoTracking().OrderBy(x => x.PlexLibraryId);
        var pending = await jobs.ToListAsync(CancellationToken);
        pending
            .Select(x => (x.PlexLibraryId, x.Status, x.ResumePending))
            .ShouldBe([
                (retained.Id, LibrarySyncJobStatus.Cancelled, false),
                (restored.Id, LibrarySyncJobStatus.Cancelled, true),
            ]);
        pending.ShouldAllBe(x => x.CreatedAt == DateTime.UnixEpoch && x.StartedAt == null && x.CompletedAt == null);
        var queue = Mock.Create<QueueLibrarySyncJobCommandHandler>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<QueueLibrarySyncJobCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { restored.Id })
                        && c.CancelledLibraryIdsToResume != null
                        && c.CancelledLibraryIdsToResume.Count == 0
                    ),
                    CancellationToken
                )
            )
            .Returns(
                (ICommand<Result> command, CancellationToken token) =>
                    queue.ExecuteAsync((QueueLibrarySyncJobCommand)command, token)
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        var recovery = await pipeline.ExecuteAsync(
            request,
            () => Sut.ExecuteAsync(request, CancellationToken),
            CancellationToken
        );

        recovery.IsSuccess.ShouldBeTrue();
        recovery.Errors.ShouldBeEmpty();
        recovery
            .Value.Single()
            .Data.OrderBy(x => x.PlexLibraryId)
            .Select(x => (x.PlexLibraryId, x.State))
            .ShouldBe([(retained.Id, PlexAccessState.Updated), (restored.Id, PlexAccessState.Updated)]);
        var resumed = await jobs.ToListAsync(CancellationToken);
        resumed
            .Select(x => (x.PlexLibraryId, x.Status, x.ResumePending))
            .ShouldBe([
                (retained.Id, LibrarySyncJobStatus.Cancelled, false),
                (restored.Id, LibrarySyncJobStatus.Queued, false),
            ]);
        resumed[0].CreatedAt.ShouldBe(DateTime.UnixEpoch);
        resumed[1].CreatedAt.ShouldBeGreaterThan(DateTime.UnixEpoch);
        resumed.ShouldAllBe(x => x.StartedAt == null && x.CompletedAt == null);
        (await links.Select(x => x.PlexLibraryId).ToListAsync(CancellationToken)).ShouldBe([retained.Id, restored.Id]);
        (
            await db
                .PlexLibraryAccessHistoryEvents.OrderBy(x => x.PlexLibraryId)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe(history.Select(x => x.Id));
        executor.Verify();
        executor.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldAddAllPlexLibraries_WhenNoneExistInTheDatabase()
    {
        // Arrange
        var serverCount = 5;
        var libraryCount = 5;
        var seed = await SetupDatabase(32, config =>
        {
            config.PlexServerCount = serverCount;
            config.PlexAccountCount = 1;
        });

        var plexAccount = IDbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexServers = await IDbContext.PlexServers.ToListAsync(CancellationToken);
        plexServers.ShouldNotBeNull();

        var plexLibraries = new List<PlexLibrary>();
        foreach (var plexServer in plexServers)
        {
            var list = FakeData.GetPlexLibrary(seed).Generate(libraryCount);
            foreach (var plexLibrary in list)
                plexLibrary.PlexServerId = plexServer.Id;

            plexLibraries.AddRange(list);
        }

        Mock.SetupCommand(() => It.IsAny<QueueLibrarySyncJobCommand>()).ReturnsAsync(Result.Ok());
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = plexLibraries
                .GroupBy(x => x.PlexServerId)
                .ToDictionary(group => group.Key, group => group.ToList()),
        };
        var discoveredIds = new List<int>();
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackPlexLibraryDiscoveredAsync(It.IsAny<int>()))
            .ReturnsAsync(
                (int id) =>
                {
                    IDbContext.PlexLibraries.Any(x => x.Id == id).ShouldBeTrue();
                    IDbContext.PlexAccountLibraries.Any(x => x.PlexLibraryId == id).ShouldBeFalse();
                    discoveredIds.Add(id);
                    return true;
                }
            )
            .Verifiable(Times.Exactly(serverCount * libraryCount));

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Count.ShouldBe(serverCount);
        foreach (var rapport in result.Value)
        {
            rapport.GetGranted.Count.ShouldBe(libraryCount);
            rapport.GetUpdated.Count.ShouldBe(0);
            rapport.GetRevoked.Count.ShouldBe(0);
        }

        var plexLibrariesDb = IDbContext.PlexLibraries.ToList();
        plexLibrariesDb.Count.ShouldBe(serverCount * libraryCount);
        var plexAccountLibrariesDb = IDbContext.PlexAccountLibraries.ToList();
        plexAccountLibrariesDb.Count.ShouldBe(serverCount * libraryCount);

        foreach (var expectedPlexLibrary in plexLibraries)
        {
            var plexLibraryDb = plexLibrariesDb.Find(x => x.Key == expectedPlexLibrary.Key);
            plexLibraryDb.ShouldNotBeNull();
        }

        foreach (var plexAccountLibrary in plexAccountLibrariesDb)
        {
            plexAccountLibrary.PlexAccountId.ShouldBe(plexAccount.Id);
            plexAccountLibrary.PlexServerId.ShouldBeInRange(1, serverCount);
            plexAccountLibrary.PlexLibraryId.ShouldBeInRange(1, serverCount * libraryCount);
        }

        var expectedLibraryIds = plexLibrariesDb.Select(x => x.Id).OrderBy(x => x).ToList();
        notifications.Verify();
        discoveredIds.Order().ShouldBe(expectedLibraryIds);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<QueueLibrarySyncJobCommand>(command =>
                            command.PlexLibraryIds.OrderBy(id => id).SequenceEqual(expectedLibraryIds)
                            && !command.ForceLibrarySync
                            && !command.ForceMediaRefresh
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<InvalidateLibraryComparisonJobsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPersistGrantedHistoryEvents_WhenNewLibraryAccessIsGranted()
    {
        // Arrange
        var serverCount = 1;
        var libraryCount = 2;
        var seed = await SetupDatabase(32, config =>
        {
            config.PlexServerCount = serverCount;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = dbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexServer = await dbContext.PlexServers.FirstAsync(CancellationToken);
        var plexLibraries = FakeData.GetPlexLibrary(seed).Generate(libraryCount);
        foreach (var plexLibrary in plexLibraries)
            plexLibrary.PlexServerId = plexServer.Id;

        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>> { [plexServer.Id] = plexLibraries },
        };

        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackPlexLibraryDiscoveredAsync(It.IsAny<int>()))
            .ReturnsAsync(true)
            .Verifiable(Times.Exactly(libraryCount));

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var historyEvents = await dbContext
            .PlexLibraryAccessHistoryEvents.OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);

        historyEvents.Count.ShouldBe(libraryCount);
        historyEvents.Select(x => x.State).ShouldAllBe(x => x == PlexAccessState.Granted);
        historyEvents.Select(x => x.PlexAccountId).ShouldAllBe(x => x == plexAccount.Id);
        historyEvents.Select(x => x.PlexAccountNameSnapshot).ShouldAllBe(x => x == plexAccount.DisplayName);
        historyEvents.Select(x => x.PlexServerId).ShouldAllBe(x => x == plexServer.Id);
        historyEvents.Select(x => x.PlexServerNameSnapshot).ShouldAllBe(x => x == plexServer.Name);
        historyEvents.Select(x => x.PlexLibraryNameSnapshot).ShouldBe(plexLibraries.Select(x => x.Name));
        historyEvents.Select(x => x.RefreshRunId).Distinct().Count().ShouldBe(1);
        historyEvents.Select(x => x.CreatedAt).ShouldAllBe(x => x > DateTime.MinValue);
        notifications.Verify();
    }

    [Test]
    public async Task ShouldPersistRevokedAndBackfillGrantedHistoryEvents_WhenLibraryAccessChangesWithoutPriorHistory()
    {
        // Arrange
        var serverCount = 1;
        var libraryCount = 3;
        await SetupDatabase(32, config =>
        {
            config.PlexServerCount = serverCount;
            config.PlexMovieLibraryCount = libraryCount;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = dbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexLibraries = dbContext.PlexLibraries.AsTracking().OrderBy(x => x.Id).ToList();
        var removedLibrary = plexLibraries.Last();
        var incomingLibraries = plexLibraries.Take(libraryCount - 1).ToList();
        var updatedTime = DateTime.UtcNow - TimeSpan.FromHours(2);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [removedLibrary.PlexServerId] = incomingLibraries.ToApiLibraries(updatedTime),
            },
        };

        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(removedLibrary.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
        var historyEvents = await dbContext.PlexLibraryAccessHistoryEvents.ToListAsync(CancellationToken);

        historyEvents.Count.ShouldBe(3);
        historyEvents.Count(x => x.State == PlexAccessState.Granted).ShouldBe(2);
        historyEvents.Count(x => x.State == PlexAccessState.Revoked).ShouldBe(1);

        var revokedEvent = historyEvents.Single(x => x.State == PlexAccessState.Revoked);
        revokedEvent.PlexAccountId.ShouldBe(plexAccount.Id);
        revokedEvent.PlexAccountNameSnapshot.ShouldBe(plexAccount.DisplayName);
        revokedEvent.PlexServerId.ShouldBe(removedLibrary.PlexServerId);
        revokedEvent.PlexLibraryId.ShouldBe(removedLibrary.Id);
        revokedEvent.PlexLibraryNameSnapshot.ShouldBe(removedLibrary.Name);

        var grantedLibraryIdsNullable = historyEvents
            .Where(x => x.State == PlexAccessState.Granted)
            .Select(x => x.PlexLibraryId)
            .ToList();
        grantedLibraryIdsNullable.ShouldAllBe(x => x.HasValue);

        var grantedLibraryIds = grantedLibraryIdsNullable.Select(x => x!.Value).OrderBy(x => x).ToList();
        grantedLibraryIds.ShouldBe(incomingLibraries.Select(x => x.Id).OrderBy(x => x).ToList());

        historyEvents.Select(x => x.RefreshRunId).Distinct().Count().ShouldBe(1);
        historyEvents.Select(x => x.CreatedAt).ShouldAllBe(x => x > DateTime.MinValue);
    }

    [Test]
    public async Task ShouldGrantAccessWithoutDiscovery_WhenAnotherAccountCanAlreadyAccessTheLibrary()
    {
        // Arrange
        await SetupDatabase(35, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 2;
        });

        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var plexAccount = accounts[1];
        var plexLibrary = await dbContext.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == plexAccount.Id && x.PlexLibraryId == plexLibrary.Id)
            .ExecuteDeleteAsync(CancellationToken);
        (await dbContext.PlexAccountLibraries.Select(x => x.PlexAccountId).ToListAsync(CancellationToken)).ShouldBe([
            accounts[0].Id,
        ]);

        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [plexLibrary.PlexServerId] = new List<PlexLibrary> { plexLibrary }.ToApiLibraries(DateTime.UtcNow),
            },
        };
        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var rapport = result.Value.Single();
        rapport.GetGranted.Count.ShouldBe(1);
        rapport.GetUpdated.Count.ShouldBe(0);
        rapport.GetRevoked.Count.ShouldBe(0);
        rapport.GetGranted.Single().PlexLibraryId.ShouldBe(plexLibrary.Id);

        var accountLibraryAccess = await dbContext
            .PlexAccountLibraries.OrderBy(x => x.PlexAccountId)
            .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        accountLibraryAccess.ShouldBe(
            accounts.Select(x => new { PlexAccountId = x.Id, PlexLibraryId = plexLibrary.Id })
        );
        Mock.Mock<INotificationIntegration>()
            .Verify(x => x.TrackPlexLibraryDiscoveredAsync(It.IsAny<int>()), Times.Never());

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>(), It.IsAny<CancellationToken>()),
                Times.Once
            );
    }

    [Test]
    public async Task ShouldUpdatePlexLibraries_WhenTheyExistInTheDatabase()
    {
        // Arrange
        var serverCount = 5;
        var libraryCount = 5;
        await SetupDatabase(32, config =>
        {
            config.PlexServerCount = serverCount;
            config.PlexMovieLibraryCount = libraryCount;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = dbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexServers = await dbContext.PlexServers.ToListAsync(CancellationToken);
        plexServers.ShouldNotBeNull();
        var destinationFolderId = await dbContext.FolderPaths.Select(x => x.Id).FirstAsync(CancellationToken);

        // Set values that should not be overwritten by refreshing the libraries
        var syncedAtDateTime = DateTime.UtcNow - TimeSpan.FromHours(6);
        var plexLibraries = dbContext.PlexLibraries.AsTracking().ToList();
        foreach (var plexLibrary in plexLibraries)
        {
            // Should not be overwritten because this happens when media is synced
            plexLibrary.SyncedAt = syncedAtDateTime;
            plexLibrary.DefaultDestinationId = destinationFolderId;
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexLibraries.ExecuteUpdateAsync(
            x =>
                x.SetProperty(y => y.MediaSize, 123_456_789)
                    .SetProperty(y => y.MovieCount, 11)
                    .SetProperty(y => y.TvShowCount, 12)
                    .SetProperty(y => y.SeasonCount, 13)
                    .SetProperty(y => y.EpisodeCount, 14)
                    .SetProperty(y => y.ActorsCount, 15)
                    .SetProperty(y => y.GenresCount, 16)
                    .SetProperty(y => y.CountriesCount, 17),
            CancellationToken
        );

        // Create API Data
        var updatedTime = DateTime.UtcNow - TimeSpan.FromHours(4);
        var changedContentChangedAt = plexLibraries.Max(x => x.ContentChangedAt) + 1;
        var refreshedLibraries = plexLibraries.ToApiLibraries(updatedTime, contentChangedAt: changedContentChangedAt);
        var successfulServerLibraries = refreshedLibraries
            .GroupBy(x => x.PlexServerId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = successfulServerLibraries,
        };

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Count.ShouldBe(serverCount);
        foreach (var rapport in result.Value)
        {
            rapport.GetGranted.Count.ShouldBe(0);
            rapport.GetUpdated.Count.ShouldBe(libraryCount);
            rapport.GetRevoked.Count.ShouldBe(0);
        }

        var plexLibrariesDb = IDbContext.PlexLibraries.ToList();
        plexLibrariesDb.Count.ShouldBe(serverCount * libraryCount);
        var plexAccountLibrariesDb = IDbContext.PlexAccountLibraries.ToList();
        plexAccountLibrariesDb.Count.ShouldBe(serverCount * libraryCount);

        foreach (var expectedPlexLibrary in plexLibraries)
        {
            var plexLibraryDb = plexLibrariesDb.Find(x => x.Uuid == expectedPlexLibrary.Uuid);
            plexLibraryDb.ShouldNotBeNull();
            plexLibraryDb.UpdatedAt.ShouldBe(updatedTime);
            plexLibraryDb.SyncedAt.ShouldBe(syncedAtDateTime);
            plexLibraryDb.Outdated.ShouldBeTrue();
            plexLibraryDb.DefaultDestinationId.ShouldBe(destinationFolderId);
            plexLibraryDb.MediaSize.ShouldBe(123_456_789);
            plexLibraryDb.MovieCount.ShouldBe(11);
            plexLibraryDb.TvShowCount.ShouldBe(12);
            plexLibraryDb.SeasonCount.ShouldBe(13);
            plexLibraryDb.EpisodeCount.ShouldBe(14);
            plexLibraryDb.ActorsCount.ShouldBe(15);
            plexLibraryDb.GenresCount.ShouldBe(16);
            plexLibraryDb.CountriesCount.ShouldBe(17);
        }

        foreach (var plexAccountLibrary in plexAccountLibrariesDb)
        {
            plexAccountLibrary.PlexAccountId.ShouldBe(plexAccount.Id);
            plexAccountLibrary.PlexServerId.ShouldBeInRange(1, serverCount);
            plexAccountLibrary.PlexLibraryId.ShouldBeInRange(1, serverCount * libraryCount);
        }

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<QueueLibrarySyncJobCommand>(command =>
                            command
                                .PlexLibraryIds.OrderBy(id => id)
                                .SequenceEqual(plexLibrariesDb.Select(y => y.Id).OrderBy(id => id))
                            && !command.ForceLibrarySync
                            && !command.ForceMediaRefresh
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once
            );
    }

    [Test]
    [Arguments(LibrarySyncJobStatus.Failed)]
    [Arguments(LibrarySyncJobStatus.Queued)]
    [Arguments(LibrarySyncJobStatus.Cancelled)]
    public async Task ShouldResumePendingSync_WhenAccessReturnsWithoutContentChanges(LibrarySyncJobStatus status)
    {
        await SetupDatabase(62615, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });
        var db = IDbContext;
        var library = await db.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        library.SyncedContentChangedAt = library.ContentChangedAt;
        library.Outdated = false;
        await db.PlexAccountLibraries.ExecuteDeleteAsync(CancellationToken);
        db.LibrarySyncJobQueues.Add(
            new LibrarySyncJobQueue
            {
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = status,
                CreatedAt = DateTime.UnixEpoch,
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var incoming = new List<PlexLibrary> { library }.ToApiLibraries(
            DateTime.UtcNow,
            contentChangedAt: library.ContentChangedAt
        );
        var command = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = accountId,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>> { [library.PlexServerId] = incoming },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Single().GetGranted.Single().PlexLibraryId.ShouldBe(library.Id);
        (await db.PlexAccountLibraries.SingleAsync(CancellationToken)).PlexAccountId.ShouldBe(accountId);
        (await db.PlexLibraries.SingleAsync(CancellationToken)).Outdated.ShouldBeFalse();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<QueueLibrarySyncJobCommand>(c =>
                            c.PlexLibraryIds.Count == 1
                            && c.PlexLibraryIds[0] == library.Id
                            && c.CancelledLibraryIdsToResume != null
                            && c.CancelledLibraryIdsToResume.SetEquals(new[] { library.Id })
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldNotMarkLibraryOutdated_WhenContentChangeWasAlreadySynced()
    {
        // Arrange
        await SetupDatabase(33, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.FirstAsync(CancellationToken);
        var plexLibrary = await dbContext.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        var syncedAt = DateTime.UtcNow - TimeSpan.FromHours(1);
        var incomingUpdatedAt = syncedAt - TimeSpan.FromMinutes(5);
        plexLibrary.SyncedAt = syncedAt;
        plexLibrary.SyncedContentChangedAt = plexLibrary.ContentChangedAt + 1;
        plexLibrary.Outdated = false;
        await dbContext.SaveChangesAsync(CancellationToken);

        var incomingLibrary = new List<PlexLibrary> { plexLibrary }
            .ToApiLibraries(incomingUpdatedAt, contentChangedAt: plexLibrary.SyncedContentChangedAt)
            .Single();
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [incomingLibrary.PlexServerId] = [incomingLibrary],
            },
        };

        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var updatedLibrary = await dbContext.PlexLibraries.AsNoTracking().SingleAsync(CancellationToken);
        updatedLibrary.UpdatedAt.ShouldBe(incomingUpdatedAt);
        updatedLibrary.SyncedAt.ShouldBe(syncedAt);
        updatedLibrary.ContentChangedAt.ShouldBe(incomingLibrary.ContentChangedAt);
        updatedLibrary.Outdated.ShouldBeFalse();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<QueueLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ShouldMarkLibraryOutdated_WhenContentChangedAfterLastSync()
    {
        // Arrange
        await SetupDatabase(34, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.FirstAsync(CancellationToken);
        var plexLibrary = await dbContext.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        var syncedAt = DateTime.UtcNow - TimeSpan.FromHours(2);
        var incomingUpdatedAt = syncedAt + TimeSpan.FromMinutes(5);
        plexLibrary.SyncedAt = syncedAt;
        plexLibrary.Outdated = false;
        await dbContext.SaveChangesAsync(CancellationToken);

        var incomingLibrary = new List<PlexLibrary> { plexLibrary }
            .ToApiLibraries(incomingUpdatedAt, contentChangedAt: plexLibrary.ContentChangedAt + 1)
            .Single();
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [incomingLibrary.PlexServerId] = [incomingLibrary],
            },
        };

        Mock.SetupCommand(() => It.IsAny<QueueLibrarySyncJobCommand>()).ReturnsAsync(Result.Ok());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var updatedLibrary = await dbContext.PlexLibraries.AsNoTracking().SingleAsync(CancellationToken);
        updatedLibrary.UpdatedAt.ShouldBe(incomingUpdatedAt);
        updatedLibrary.SyncedAt.ShouldBe(syncedAt);
        updatedLibrary.ContentChangedAt.ShouldBe(incomingLibrary.ContentChangedAt);
        updatedLibrary.Outdated.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<QueueLibrarySyncJobCommand>(command =>
                            command.PlexLibraryIds.SequenceEqual(new[] { updatedLibrary.Id })
                            && !command.ForceLibrarySync
                            && !command.ForceMediaRefresh
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once
            );
    }

    [Test]
    public async Task ShouldPreserveComputedLibraryMetrics_WhenIncomingPlexLibraryRefreshContainsDefaultMetrics()
    {
        // Arrange
        await SetupDatabase(32, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 3;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.FirstAsync(CancellationToken);
        var existingLibraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        existingLibraries.Count.ShouldBe(3);

        var expectedMetrics = new Dictionary<int, ExpectedLibraryMetrics>();
        for (var i = 0; i < existingLibraries.Count; i++)
        {
            var library = existingLibraries[i];
            var metrics = new ExpectedLibraryMetrics(
                MediaSize: 100_000_000 + i,
                MovieCount: 10 + i,
                TvShowCount: 20 + i,
                SeasonCount: 30 + i,
                EpisodeCount: 40 + i,
                ActorsCount: 50 + i,
                GenresCount: 60 + i,
                CountriesCount: 70 + i
            );
            expectedMetrics.Add(library.Id, metrics);

            await dbContext
                .PlexLibraries.Where(x => x.Id == library.Id)
                .ExecuteUpdateAsync(
                    x =>
                        x.SetProperty(y => y.MediaSize, metrics.MediaSize)
                            .SetProperty(y => y.MovieCount, metrics.MovieCount)
                            .SetProperty(y => y.TvShowCount, metrics.TvShowCount)
                            .SetProperty(y => y.SeasonCount, metrics.SeasonCount)
                            .SetProperty(y => y.EpisodeCount, metrics.EpisodeCount)
                            .SetProperty(y => y.ActorsCount, metrics.ActorsCount)
                            .SetProperty(y => y.GenresCount, metrics.GenresCount)
                            .SetProperty(y => y.CountriesCount, metrics.CountriesCount),
                    CancellationToken
                );
        }

        var updatedTime = DateTime.UtcNow - TimeSpan.FromHours(3);
        var changedContentChangedAt = existingLibraries.Max(x => x.ContentChangedAt) + 1;
        var incomingLibraries = existingLibraries.ToApiLibraries(
            updatedTime,
            contentChangedAt: changedContentChangedAt
        );
        for (var i = 0; i < incomingLibraries.Count; i++)
        {
            var incomingLibrary = incomingLibraries[i];
            incomingLibrary.Title = $"Updated Plex Library {i}";
            incomingLibrary.Key = $"updated-key-{i}";
            incomingLibrary.CreatedAt = DateTime.UtcNow - TimeSpan.FromDays(10 + i);
            incomingLibrary.ScannedAt = DateTime.UtcNow - TimeSpan.FromDays(5 + i);
            incomingLibrary.Language = $"updated-language-{i}";
        }

        incomingLibraries.ShouldAllBe(x => x.MediaSize == 0);
        incomingLibraries.ShouldAllBe(x => x.MovieCount == 0);
        incomingLibraries.ShouldAllBe(x => x.TvShowCount == 0);
        incomingLibraries.ShouldAllBe(x => x.SeasonCount == 0);
        incomingLibraries.ShouldAllBe(x => x.EpisodeCount == 0);
        incomingLibraries.ShouldAllBe(x => x.ActorsCount == 0);
        incomingLibraries.ShouldAllBe(x => x.GenresCount == 0);
        incomingLibraries.ShouldAllBe(x => x.CountriesCount == 0);

        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = incomingLibraries
                .GroupBy(x => x.PlexServerId)
                .ToDictionary(group => group.Key, group => group.ToList()),
        };

        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Single().GetUpdated.Count.ShouldBe(existingLibraries.Count);
        result.Value.Single().GetGranted.Count.ShouldBe(0);
        result.Value.Single().GetRevoked.Count.ShouldBe(0);

        var updatedLibraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        updatedLibraries.Count.ShouldBe(existingLibraries.Count);
        foreach (var updatedLibrary in updatedLibraries)
        {
            var metrics = expectedMetrics[updatedLibrary.Id];
            var incomingLibrary = incomingLibraries.Single(x => x.Id == updatedLibrary.Id);
            updatedLibrary.Title.ShouldBe(incomingLibrary.Title);
            updatedLibrary.Key.ShouldBe(incomingLibrary.Key);
            updatedLibrary.CreatedAt.ShouldBe(incomingLibrary.CreatedAt);
            updatedLibrary.UpdatedAt.ShouldBe(updatedTime);
            updatedLibrary.ScannedAt.ShouldBe(incomingLibrary.ScannedAt);
            updatedLibrary.ContentChangedAt.ShouldBe(changedContentChangedAt);
            updatedLibrary.Uuid.ShouldBe(incomingLibrary.Uuid);
            updatedLibrary.Language.ShouldBe(incomingLibrary.Language);
            updatedLibrary.Outdated.ShouldBeTrue();
            updatedLibrary.MediaSize.ShouldBe(metrics.MediaSize);
            updatedLibrary.MovieCount.ShouldBe(metrics.MovieCount);
            updatedLibrary.TvShowCount.ShouldBe(metrics.TvShowCount);
            updatedLibrary.SeasonCount.ShouldBe(metrics.SeasonCount);
            updatedLibrary.EpisodeCount.ShouldBe(metrics.EpisodeCount);
            updatedLibrary.ActorsCount.ShouldBe(metrics.ActorsCount);
            updatedLibrary.GenresCount.ShouldBe(metrics.GenresCount);
            updatedLibrary.CountriesCount.ShouldBe(metrics.CountriesCount);
        }
    }

    [Test]
    public async Task ShouldRevokeOnlyMissingGrants_WhenServersReturnDifferentLibrarySets()
    {
        // Arrange
        var serverCount = 5;
        var libraryCount = 6;
        await SetupDatabase(32, config =>
        {
            config.PlexServerCount = serverCount;
            config.PlexMovieLibraryCount = libraryCount;
            config.PlexAccountCount = 1;
        });

        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = libraries.GroupBy(x => x.PlexServerId).OrderBy(x => x.Key).ToList();
        servers.Count.ShouldBe(serverCount);
        servers.ShouldAllBe(group => group.Count() == libraryCount);
        var grants = db
            .PlexAccountLibraries.OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            });
        var expectedGrants = libraries
            .Select(x => new
            {
                PlexAccountId = accountId,
                x.PlexServerId,
                PlexLibraryId = x.Id,
            })
            .ToList();
        (await grants.ToListAsync(CancellationToken)).ShouldBe(expectedGrants);

        // One server loses all access; each subsequent server retains a different subset.
        var retained = servers.SelectMany((group, index) => group.Take(index)).Select(x => x.Id).ToHashSet();
        var removed = libraries.Where(x => !retained.Contains(x.Id)).Select(x => x.Id).ToArray();
        var updatedAt = new DateTime(2026, 10, 8, 12, 0, 0, DateTimeKind.Utc);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = accountId,
            SuccessfulServerLibraries = servers.ToDictionary(
                group => group.Key,
                group => group.Where(x => retained.Contains(x.Id)).ToList().ToApiLibraries(updatedAt)
            ),
        };
        var pipeline = new ValidationPipeline<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>([
            new AddOrUpdatePlexLibrariesValidator(),
        ]);
        var executor = Mock.Mock<ICommandExecutor>();
        foreach (var libraryId in removed)
            executor
                .Setup(x => x.Send(new CancelLibrarySyncJobCommand(libraryId), CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());

        // Act
        var result = await pipeline.ExecuteAsync(
            request,
            () => Sut.ExecuteAsync(request, CancellationToken),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Select(x => x.PlexServerId).Order().ShouldBe(servers.Select(x => x.Key));
        foreach (var group in servers)
        {
            var report = result.Value.Single(x => x.PlexServerId == group.Key);
            report
                .Data.OrderBy(x => x.PlexLibraryId)
                .ShouldBe(
                    group.Select(x => new PlexLibraryAccessRow(
                        retained.Contains(x.Id) ? PlexAccessState.Updated : PlexAccessState.Revoked,
                        group.Key,
                        x.Id,
                        x.Title
                    ))
                );
        }
        (await grants.ToListAsync(CancellationToken)).ShouldBe(
            expectedGrants.Where(x => retained.Contains(x.PlexLibraryId))
        );
        (
            await db
                .PlexLibraries.OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.PlexServerId })
                .ToListAsync(CancellationToken)
        ).ShouldBe(libraries.Select(x => new { x.Id, x.PlexServerId }));
        executor.Verify();
        executor.Verify(
            x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
            Times.Exactly(removed.Length)
        );
    }

    [Test]
    public async Task ShouldBackfillGrantedHistoryEventOnlyOnce_WhenLibraryIsUpdatedAcrossMultipleRefreshes()
    {
        // Arrange
        await SetupDatabase(32, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = dbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexLibrary = dbContext.PlexLibraries.AsTracking().Single();
        var updatedTime = DateTime.UtcNow - TimeSpan.FromMinutes(30);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [plexLibrary.PlexServerId] = new List<PlexLibrary> { plexLibrary }.ToApiLibraries(updatedTime),
            },
        };

        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());

        // Act
        var firstResult = await Sut.ExecuteAsync(request, CancellationToken);
        var secondResult = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        firstResult.IsSuccess.ShouldBeTrue();
        secondResult.IsSuccess.ShouldBeTrue();
        firstResult.Value.Single().GetUpdated.Count.ShouldBe(1);
        firstResult.Value.Single().GetGranted.Count.ShouldBe(0);
        secondResult.Value.Single().GetUpdated.Count.ShouldBe(1);
        secondResult.Value.Single().GetGranted.Count.ShouldBe(0);

        var historyEvents = await dbContext.PlexLibraryAccessHistoryEvents.ToListAsync(CancellationToken);
        historyEvents.Count.ShouldBe(1);

        var grantedEvent = historyEvents.Single();
        grantedEvent.State.ShouldBe(PlexAccessState.Granted);
        grantedEvent.PlexAccountId.ShouldBe(plexAccount.Id);
        grantedEvent.PlexServerId.ShouldBe(plexLibrary.PlexServerId);
        grantedEvent.PlexLibraryId.ShouldBe(plexLibrary.Id);
        grantedEvent.CreatedAt.ShouldBeGreaterThan(DateTime.MinValue);
    }

    [Test]
    public async Task ShouldNotBackfillGrantedHistoryEvent_WhenLibraryAlreadyHasAnyHistory()
    {
        // Arrange
        await SetupDatabase(32, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = dbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexServer = dbContext.PlexServers.Single();
        var plexLibrary = dbContext.PlexLibraries.AsTracking().Single();

        await dbContext.PlexLibraryAccessHistoryEvents.AddAsync(
            new PlexLibraryAccessHistoryEvent
            {
                RefreshRunId = Guid.NewGuid(),
                PlexAccountId = plexAccount.Id,
                PlexAccountNameSnapshot = plexAccount.DisplayName,
                PlexServerId = plexServer.Id,
                PlexServerNameSnapshot = plexServer.Name,
                PlexLibraryId = plexLibrary.Id,
                PlexLibraryNameSnapshot = plexLibrary.Name,
                State = PlexAccessState.Revoked,
                CreatedAt = DateTime.UtcNow - TimeSpan.FromHours(1),
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        var updatedTime = DateTime.UtcNow - TimeSpan.FromMinutes(30);
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [plexLibrary.PlexServerId] = new List<PlexLibrary> { plexLibrary }.ToApiLibraries(updatedTime),
            },
        };

        Mock.SetupCommand(It.IsAny<ScheduleAffectedLibraryComparisonJobsCommand>).ReturnsAsync(Result.Ok());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var historyEvents = await dbContext.PlexLibraryAccessHistoryEvents.ToListAsync(CancellationToken);
        historyEvents.Count.ShouldBe(1);
        historyEvents.Single().State.ShouldBe(PlexAccessState.Revoked);
    }

    [Test]
    public async Task ShouldDeduplicateIncomingLibrariesByServerAndUuid_WhenPlexReturnsDuplicateRows()
    {
        // Arrange
        var seed = await SetupDatabase(32, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
        });

        var dbContext = IDbContext;
        var plexAccount = dbContext.PlexAccounts.FirstOrDefault();
        plexAccount.ShouldNotBeNull();
        var plexServer = dbContext.PlexServers.Single();
        var plexLibrary = FakeData.GetPlexLibrary(seed).Generate();
        plexLibrary.PlexServerId = plexServer.Id;
        plexLibrary.Uuid = "duplicate-library-uuid";
        var duplicateLibrary = FakeData.GetPlexLibrary(seed).Generate();
        duplicateLibrary.PlexServerId = plexServer.Id;
        duplicateLibrary.Uuid = plexLibrary.Uuid;
        duplicateLibrary.Title = "Duplicate payload winner";
        duplicateLibrary.Key = "duplicate-payload-winner";

        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = plexAccount.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>>
            {
                [plexServer.Id] = [plexLibrary, duplicateLibrary],
            },
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ICommand<Result>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackPlexLibraryDiscoveredAsync(It.Is<int>(id => id == duplicateLibrary.Id && id > 0)))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var plexLibrariesDb = await dbContext.PlexLibraries.ToListAsync(CancellationToken);
        plexLibrariesDb.Count.ShouldBe(1);
        plexLibrariesDb.Single().Uuid.ShouldBe(plexLibrary.Uuid);
        plexLibrariesDb.Single().Title.ShouldBe(duplicateLibrary.Title);
        var plexAccountLibrariesDb = await dbContext.PlexAccountLibraries.ToListAsync(CancellationToken);
        plexAccountLibrariesDb.Count.ShouldBe(1);
        result.Value.Single().GetGranted.Count.ShouldBe(1);
        notifications.Verify();
    }

    [Test]
    public async Task ShouldRevokeOnlyObservedServerAccessOnce_WhenSuccessfulSnapshotIsEmpty()
    {
        // Arrange
        await SetupDatabase(68781, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var links = await db.PlexAccountLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        links.Count.ShouldBe(2);
        var revoked = links[0];
        var retained = links[1];
        var request = new AddOrUpdatePlexLibrariesCommand
        {
            PlexAccountId = account.Id,
            SuccessfulServerLibraries = new Dictionary<int, List<PlexLibrary>> { [revoked.PlexServerId] = [] },
        };
        Mock.SetupCommand(() => new CancelLibrarySyncJobCommand(revoked.PlexLibraryId))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        // Act
        var first = await Sut.ExecuteAsync(request, CancellationToken);
        var second = await Sut.ExecuteAsync(request, CancellationToken);

        // Assert
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        second.IsSuccess.ShouldBeTrue();
        second.Errors.Count.ShouldBe(0);
        first.Value.Single().GetRevoked.Select(x => x.PlexLibraryId).ShouldBe([revoked.PlexLibraryId]);
        second.Value.SelectMany(x => x.GetRevoked).ShouldBeEmpty();
        (
            await db
                .PlexAccountLibraries.Select(x => new
                {
                    x.PlexAccountId,
                    x.PlexServerId,
                    x.PlexLibraryId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe([
            new
            {
                retained.PlexAccountId,
                retained.PlexServerId,
                retained.PlexLibraryId,
            },
        ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    private sealed record ExpectedLibraryMetrics(
        long MediaSize,
        int MovieCount,
        int TvShowCount,
        int SeasonCount,
        int EpisodeCount,
        int ActorsCount,
        int GenresCount,
        int CountriesCount
    );
}
