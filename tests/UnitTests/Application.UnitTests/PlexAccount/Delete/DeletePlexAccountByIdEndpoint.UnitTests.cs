namespace Reaparr.Application.UnitTests;

public class DeletePlexAccountByIdEndpointUnitTests
    : BaseEndpointUnitTest<DeletePlexAccountByIdEndpoint, DeletePlexAccountByIdRequest, BaseResultDTO>
{
    [Test]
    public async Task ShouldDeleteAllRelatedDataWhenAccountIsDeleted()
    {
        // Arrange
        await SetupDatabase(1223, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 5;
            config.PlexMovieLibraryCount = 3;
            config.MovieCount = 10;
            config.TvShowCount = 10;
        });

        var testAccount = IDbContext.PlexAccounts.IncludeServerAccess().IncludeLibraryAccess().FirstOrDefault();
        testAccount.ShouldNotBeNull();
        testAccount.PlexServers.ShouldNotBeEmpty();
        testAccount.PlexLibraries.ShouldNotBeEmpty();
        IDbContext.PlexMovies.ShouldNotBeEmpty();
        IDbContext.PlexTvShows.ShouldNotBeEmpty();

        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(new DeletePlexAccountByIdRequest(testAccount.Id));

        // Assert
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeTrue();
        result.Response.Errors.ShouldBeEmpty();
        using var after = IDbContext;
        (await after.PlexAccounts.ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await after.PlexAccountServers.ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await after.PlexAccountLibraries.ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await after.PlexServers.IgnoreQueryFilters().ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await after.PlexLibraries.IgnoreQueryFilters().ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await after.PlexMovies.ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await after.PlexTvShows.ToListAsync(CancellationToken)).ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccountChanged(
                        TelemetryAction.Delete,
                        testAccount.Id,
                        It.Is<PlexAccount?>(account => account != null && account.Id == testAccount.Id)
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.Downloading)]
    public async Task ShouldDeleteOnlyUnreferencedServersAndLibraries_AfterRemovingDeletedAccountAccess(
        DownloadStatus status
    )
    {
        // Arrange
        await SetupDatabase(91102, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 3;
            config.PlexMovieLibraryCount = 3;
            config.MovieCount = 1;
        });

        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);

        var deleteAccountId = accounts[0].Id;
        var keepAccountId = accounts[1].Id;

        var deleteOnlyServerId = servers[0].Id;
        var sharedServerId = servers[1].Id;
        var unrelatedServerId = servers[2].Id;
        var deleteOnlyLibraryId = libraries.First(x => x.PlexServerId == deleteOnlyServerId).Id;
        var sharedLibraries = libraries.Where(x => x.PlexServerId == sharedServerId).ToList();
        sharedLibraries.Count.ShouldBe(3);
        var sharedLibraryId = sharedLibraries[0].Id;
        var exclusiveLibraryId = sharedLibraries[1].Id;
        var unrelatedLibraryId = sharedLibraries[2].Id;
        var preservedIds = libraries
            .Where(x => x.PlexServerId == unrelatedServerId || x.Id == sharedLibraryId || x.Id == unrelatedLibraryId)
            .Select(x => x.Id)
            .ToList();
        var retainedMovies = await dbContext
            .PlexMovies.Where(x => preservedIds.Contains(x.PlexLibraryId))
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        retainedMovies.Select(x => x.PlexLibraryId).Order().ShouldBe(preservedIds);
        (
            await dbContext
                .PlexLibraries.Where(x => x.Id == sharedLibraryId || x.Id == exclusiveLibraryId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(2);

        await dbContext.PlexAccountServers.ExecuteDeleteAsync(CancellationToken);
        await dbContext.PlexAccountLibraries.ExecuteDeleteAsync(CancellationToken);

        await dbContext.PlexAccountServers.AddRangeAsync(
            [
                new PlexAccountServer
                {
                    PlexAccountId = deleteAccountId,
                    PlexServerId = deleteOnlyServerId,
                    AuthToken = "token-delete-only-server",
                    AuthTokenCreationDate = DateTime.UtcNow,
                    IsServerOwned = true,
                },
                new PlexAccountServer
                {
                    PlexAccountId = deleteAccountId,
                    PlexServerId = sharedServerId,
                    AuthToken = "token-delete-shared-server",
                    AuthTokenCreationDate = DateTime.UtcNow,
                    IsServerOwned = false,
                },
                new PlexAccountServer
                {
                    PlexAccountId = keepAccountId,
                    PlexServerId = sharedServerId,
                    AuthToken = "token-keep-shared-server",
                    AuthTokenCreationDate = DateTime.UtcNow,
                    IsServerOwned = false,
                },
            ],
            CancellationToken
        );

        await dbContext.PlexAccountLibraries.AddRangeAsync(
            [
                new PlexAccountLibrary
                {
                    PlexAccountId = deleteAccountId,
                    PlexLibraryId = deleteOnlyLibraryId,
                    PlexServerId = deleteOnlyServerId,
                    IsLibraryOwned = true,
                },
                new PlexAccountLibrary
                {
                    PlexAccountId = deleteAccountId,
                    PlexLibraryId = sharedLibraryId,
                    PlexServerId = sharedServerId,
                    IsLibraryOwned = false,
                },
                new PlexAccountLibrary
                {
                    PlexAccountId = deleteAccountId,
                    PlexLibraryId = exclusiveLibraryId,
                    PlexServerId = sharedServerId,
                    IsLibraryOwned = false,
                },
                new PlexAccountLibrary
                {
                    PlexAccountId = keepAccountId,
                    PlexLibraryId = sharedLibraryId,
                    PlexServerId = sharedServerId,
                    IsLibraryOwned = false,
                },
            ],
            CancellationToken
        );

        var removedTasks = FakeData.GetMovieDownloadTask(new Seed(147)).Generate(1);
        var retainedTasks = FakeData.GetMovieDownloadTask(new Seed(148)).Generate(1);
        removedTasks.SetRelationshipIds(deleteOnlyServerId, deleteOnlyLibraryId);
        retainedTasks.SetRelationshipIds(sharedServerId, sharedLibraryId);
        foreach (var task in removedTasks.Concat(retainedTasks))
        {
            task.DownloadStatus = status;
            foreach (var file in task.Children)
                file.DownloadStatus = status;
            dbContext.DownloadTaskMovie.Add(task);
        }

        await dbContext.SaveChangesAsync(CancellationToken);

        var retainedFile = retainedTasks.Single().Children.Single();
        foreach (var file in new[] { removedTasks.Single().Children.Single(), retainedFile })
            await dbContext.CreateDownloadClientLog(file.ToKey(), NotificationLevel.Information, status, file.FileName);
        (await dbContext.DownloadTaskMovieFileLogs.CountAsync(CancellationToken)).ShouldBe(2);
        (await dbContext.PlexAccountLibraries.CountAsync(CancellationToken)).ShouldBe(4);
        (await dbContext.PlexAccountServers.CountAsync(CancellationToken)).ShouldBe(3);
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var endpoint = await TestEndpointHandleAsync(new DeletePlexAccountByIdRequest(deleteAccountId));

        // Assert
        endpoint.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpoint.Response.ShouldNotBeNull();
        endpoint.Response.IsSuccess.ShouldBeTrue();
        endpoint.Response.Errors.ShouldBeEmpty();
        using var after = IDbContext;
        (await after.PlexAccounts.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([keepAccountId]);
        (
            await after
                .PlexServers.IgnoreQueryFilters()
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe([sharedServerId, unrelatedServerId]);
        var remainingLibraries = await after
            .PlexLibraries.IgnoreQueryFilters()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.IsEnabled })
            .ToListAsync(CancellationToken);
        remainingLibraries.Select(x => x.Id).ShouldBe(preservedIds);
        remainingLibraries.Single(x => x.Id == sharedLibraryId).IsEnabled.ShouldBeFalse();
        (
            await after
                .PlexMovies.OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.PlexLibraryId })
                .ToListAsync(CancellationToken)
        ).ShouldBe(retainedMovies);
        var remainingTask = await after.DownloadTaskMovie.IgnoreQueryFilters().SingleAsync(CancellationToken);
        (remainingTask.Id, remainingTask.DownloadStatus).ShouldBe((retainedTasks.Single().Id, status));
        var survivor = await after.DownloadTaskMovieFile.IgnoreQueryFilters().SingleAsync(CancellationToken);
        (survivor.ToKey(), survivor.ParentId, survivor.DownloadStatus, survivor.DataReceived).ShouldBe(
            (retainedFile.ToKey(), remainingTask.Id, status, retainedFile.DataReceived)
        );
        var log = await after.DownloadTaskMovieFileLogs.IgnoreQueryFilters().SingleAsync(CancellationToken);
        (log.DownloadTaskMovieId, log.DownloadTaskFileId, log.Status, log.Message).ShouldBe(
            (remainingTask.Id, retainedFile.Id, status, retainedFile.FileName)
        );
        var serverLink = await after.PlexAccountServers.SingleAsync(CancellationToken);
        (serverLink.PlexAccountId, serverLink.PlexServerId, serverLink.AuthToken).ShouldBe(
            (keepAccountId, sharedServerId, "token-keep-shared-server")
        );
        var libraryLink = await after.PlexAccountLibraries.SingleAsync(CancellationToken);
        (libraryLink.PlexAccountId, libraryLink.PlexServerId, libraryLink.PlexLibraryId).ShouldBe(
            (keepAccountId, sharedServerId, sharedLibraryId)
        );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccountChanged(
                        TelemetryAction.Delete,
                        deleteAccountId,
                        It.Is<PlexAccount?>(account => account != null && account.Id == deleteAccountId)
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreserveServerWithOnlyOneSurvivingGrant_WhenDeletingAccount(bool libraryOnly)
    {
        // Arrange
        await SetupDatabase(91104, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);

        var deleteAccountId = accounts[0].Id;
        var keepAccountId = accounts[1].Id;
        var targetServerId = servers[0].Id;
        var unrelatedServerId = servers[1].Id;
        var sharedLibraryId = libraries.Single(x => x.PlexServerId == targetServerId).Id;
        var unrelatedLibraryId = libraries.Single(x => x.PlexServerId == unrelatedServerId).Id;

        await dbContext
            .PlexAccountServers.Where(x =>
                (libraryOnly && x.PlexAccountId == keepAccountId) || x.PlexServerId == unrelatedServerId
            )
            .ExecuteDeleteAsync(CancellationToken);
        await dbContext
            .PlexAccountLibraries.Where(x =>
                (!libraryOnly && x.PlexAccountId == keepAccountId) || x.PlexServerId == unrelatedServerId
            )
            .ExecuteDeleteAsync(CancellationToken);
        var connections = await dbContext
            .PlexServerConnections.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        connections.ShouldNotBeEmpty();
        var serverGrants = await dbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .ToListAsync(CancellationToken);
        serverGrants
            .Select(x => x.PlexAccountId)
            .ShouldBe(libraryOnly ? [deleteAccountId] : [deleteAccountId, keepAccountId]);
        serverGrants.ShouldAllBe(x => x.PlexServerId == targetServerId);
        var grants = await dbContext.PlexAccountLibraries.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        grants
            .Select(x => x.PlexAccountId)
            .ShouldBe(libraryOnly ? [deleteAccountId, keepAccountId] : [deleteAccountId]);
        grants.ShouldAllBe(x => x.PlexServerId == targetServerId && x.PlexLibraryId == sharedLibraryId);

        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(list =>
                        list.SequenceEqual(
                            new List<RefreshDataType>
                            {
                                RefreshDataType.PlexAccount,
                                RefreshDataType.PlexServer,
                                RefreshDataType.PlexServerConnection,
                                RefreshDataType.PlexLibrary,
                            }
                        )
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Fail("Rebuild unavailable after deletion"))
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(new DeletePlexAccountByIdRequest(deleteAccountId));

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Response.ShouldNotBeNull();
        result.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.Response.IsSuccess.ShouldBeTrue();
        result.Response.Errors.ShouldBeEmpty();
        using var after = IDbContext;
        (await after.PlexAccounts.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe([keepAccountId]);
        (
            await after
                .PlexServers.IgnoreQueryFilters()
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe([targetServerId, unrelatedServerId]);
        (
            await after
                .PlexLibraries.IgnoreQueryFilters()
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe(libraryOnly ? [sharedLibraryId, unrelatedLibraryId] : [unrelatedLibraryId]);
        (
            await after.PlexServerConnections.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)
        ).ShouldBe(connections);
        var survivingServers = await after.PlexAccountServers.ToListAsync(CancellationToken);
        survivingServers
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.AuthToken, x.IsServerOwned, x.AuthTokenCreationDate))
            .ShouldBe(
                serverGrants
                    .Skip(1)
                    .Select(x =>
                        (x.PlexAccountId, x.PlexServerId, x.AuthToken, x.IsServerOwned, x.AuthTokenCreationDate)
                    )
            );
        var survivingLibraries = await after.PlexAccountLibraries.ToListAsync(CancellationToken);
        survivingLibraries
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(grants.Skip(1).Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId)));
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccountChanged(
                        TelemetryAction.Delete,
                        deleteAccountId,
                        It.Is<PlexAccount?>(account =>
                            account != null
                            && account.Id == deleteAccountId
                            && account.IsEnabled == accounts[0].IsEnabled
                            && account.IsMain == accounts[0].IsMain
                            && account.IsValidated == accounts[0].IsValidated
                        )
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreserveCatalogAndPublishNothing_WhenAccountIsMissingOrDeletionFails(bool missing)
    {
        // Arrange
        await SetupDatabase(91103, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var movie = await db.PlexMovies.SingleAsync(CancellationToken);
        library.PlexServerId.ShouldBe(server.Id);
        movie.PlexLibraryId.ShouldBe(library.Id);
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        (grant.PlexAccountId, grant.PlexServerId).ShouldBe((account.Id, server.Id));
        var access = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        (access.PlexAccountId, access.PlexLibraryId).ShouldBe((account.Id, library.Id));
        if (!missing)
            await ((DbContext)db).Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER RejectAccountDelete BEFORE DELETE ON PlexAccounts "
                    + "WHEN NOT EXISTS (SELECT 1 FROM PlexServers) BEGIN SELECT RAISE(ABORT, 'Late delete failure'); END;",
                CancellationToken
            );

        // Act
        var result = await TestEndpointHandleAsync(
            new DeletePlexAccountByIdRequest(missing ? account.Id + 1 : account.Id)
        );

        // Assert
        result.StatusCode.ShouldBe(missing ? StatusCodes.Status404NotFound : StatusCodes.Status500InternalServerError);
        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeFalse();
        result.Response.Errors.Count.ShouldBe(1);
        using var after = IDbContext;
        (await after.PlexAccounts.SingleAsync(CancellationToken)).Id.ShouldBe(account.Id);
        (await after.PlexServers.SingleAsync(CancellationToken)).Id.ShouldBe(server.Id);
        (await after.PlexLibraries.SingleAsync(CancellationToken)).Id.ShouldBe(library.Id);
        (await after.PlexMovies.SingleAsync(CancellationToken)).Id.ShouldBe(movie.Id);
        var retained = await after.PlexAccountServers.SingleAsync(CancellationToken);
        (retained.PlexAccountId, retained.PlexServerId, retained.AuthToken).ShouldBe(
            (account.Id, server.Id, grant.AuthToken)
        );
        var retainedAccess = await after.PlexAccountLibraries.SingleAsync(CancellationToken);
        (retainedAccess.PlexAccountId, retainedAccess.PlexServerId, retainedAccess.PlexLibraryId).ShouldBe(
            (account.Id, server.Id, library.Id)
        );
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
