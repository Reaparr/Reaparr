namespace Reaparr.Application.UnitTests;

public class ResetFailedLibrarySyncJobsCommandHandlerUnitTests : BaseUnitTest<ResetFailedLibrarySyncJobsCommandHandler>
{
    [Test]
    public async Task ShouldResetFailedJobsToQueued_WhenFailedJobsExistForServer()
    {
        // Arrange
        await SetupDatabase(4001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });

        var dbContext = IDbContext;
        var server = dbContext.PlexServers.First();
        var libraries = dbContext.PlexLibraries.ToList();

        var failedItem1 = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = libraries[0].Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow.AddHours(-1),
            CompletedAt = DateTime.UtcNow,
            ErrorMessage = "Connection failed",
            IsServerOffline = true,
        };

        var failedItem2 = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = libraries[1].Id,
            Priority = 2,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow.AddHours(-1),
            CompletedAt = DateTime.UtcNow,
            ErrorMessage = "Timeout error",
            IsServerOffline = true,
        };

        await dbContext.LibrarySyncJobQueues.AddRangeAsync([failedItem1, failedItem2], CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.Count == 1 && types[0] == RefreshDataType.PlexLibrarySyncStatus
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var command = new ResetFailedLibrarySyncJobsCommand(server.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var updatedItems = await dbContext.LibrarySyncJobQueues.AsNoTracking().ToListAsync(CancellationToken);
        updatedItems.Count.ShouldBe(2);

        foreach (var item in updatedItems)
        {
            item.Status.ShouldBe(LibrarySyncJobStatus.Queued);
            item.StartedAt.ShouldBeNull();
            item.CompletedAt.ShouldBeNull();
            item.ErrorMessage.ShouldBeNull();
            item.IsServerOffline.ShouldBeFalse();
        }
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldKeepResetAdmission_WhenCheckerFails()
    {
        // Arrange
        await SetupDatabase(4008, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var server = dbContext.PlexServers.Single();
        var library = dbContext.PlexLibraries.Single();
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = server.Id,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Failed,
                CreatedAt = DateTime.UtcNow,
                StartedAt = DateTime.UtcNow.AddMinutes(-5),
                CompletedAt = DateTime.UtcNow.AddMinutes(-1),
                ErrorMessage = "failed sync",
                IsServerOffline = true,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("checker failed"))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.Count == 1 && types[0] == RefreshDataType.PlexLibrarySyncStatus
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new ResetFailedLibrarySyncJobsCommand(server.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var queueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        queueItem.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        queueItem.StartedAt.ShouldBeNull();
        queueItem.CompletedAt.ShouldBeNull();
        queueItem.ErrorMessage.ShouldBeNull();
        queueItem.IsServerOffline.ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldOnlyResetFailedJobsForSpecificServer_WhenMultipleServersExist()
    {
        // Arrange
        await SetupDatabase(4002, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var servers = dbContext.PlexServers.ToList();
        var libraries = dbContext.PlexLibraries.ToList();

        var server1Library = libraries.First(x => x.PlexServerId == servers[0].Id);
        var server2Library = libraries.First(x => x.PlexServerId == servers[1].Id);

        var failedItemServer1 = new LibrarySyncJobQueue
        {
            PlexServerId = servers[0].Id,
            PlexLibraryId = server1Library.Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow,
            ErrorMessage = "Error",
            IsServerOffline = true,
        };

        var failedItemServer2 = new LibrarySyncJobQueue
        {
            PlexServerId = servers[1].Id,
            PlexLibraryId = server2Library.Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow,
            ErrorMessage = "Error",
            IsServerOffline = true,
        };

        await dbContext.LibrarySyncJobQueues.AddRangeAsync([failedItemServer1, failedItemServer2], CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        // Only reset failed jobs for server 1
        var command = new ResetFailedLibrarySyncJobsCommand(servers[0].Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var updatedItems = await dbContext.LibrarySyncJobQueues.AsNoTracking().ToListAsync(CancellationToken);

        var server1Item = updatedItems.First(x => x.PlexServerId == servers[0].Id);
        server1Item.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        server1Item.IsServerOffline.ShouldBeFalse();

        var server2Item = updatedItems.First(x => x.PlexServerId == servers[1].Id);
        server2Item.Status.ShouldBe(LibrarySyncJobStatus.Failed); // Should remain failed
        server2Item.IsServerOffline.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldNotResetQueuedOrProcessingJobs_WhenOnlyFailedShouldBeReset()
    {
        // Arrange
        await SetupDatabase(4003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 3;
        });

        var dbContext = IDbContext;
        var server = dbContext.PlexServers.First();
        var libraries = dbContext.PlexLibraries.ToList();

        var failedItem = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = libraries[0].Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow,
            ErrorMessage = "Error",
        };

        var queuedItem = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = libraries[1].Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Queued,
            CreatedAt = DateTime.UtcNow,
        };

        var processingItem = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = libraries[2].Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Processing,
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow,
        };

        await dbContext.LibrarySyncJobQueues.AddRangeAsync([failedItem, queuedItem, processingItem], CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        var command = new ResetFailedLibrarySyncJobsCommand(server.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var updatedItems = await dbContext.LibrarySyncJobQueues.AsNoTracking().ToListAsync(CancellationToken);

        var resetItem = updatedItems.First(x => x.PlexLibraryId == libraries[0].Id);
        resetItem.Status.ShouldBe(LibrarySyncJobStatus.Queued);

        var stillQueued = updatedItems.First(x => x.PlexLibraryId == libraries[1].Id);
        stillQueued.Status.ShouldBe(LibrarySyncJobStatus.Queued);

        var stillProcessing = updatedItems.First(x => x.PlexLibraryId == libraries[2].Id);
        stillProcessing.Status.ShouldBe(LibrarySyncJobStatus.Processing);
    }

    [Test]
    public async Task ShouldCallCheckQueuedCommand_AfterResettingFailedJobs()
    {
        // Arrange
        await SetupDatabase(4004, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var server = dbContext.PlexServers.First();
        var library = dbContext.PlexLibraries.First();

        var failedItem = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = library.Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow,
            ErrorMessage = "Error",
        };

        await dbContext.LibrarySyncJobQueues.AddAsync(failedItem, CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        var command = new ResetFailedLibrarySyncJobsCommand(server.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldNotCallCheckQueuedCommand_WhenNoFailedJobsExist()
    {
        // Arrange
        await SetupDatabase(4005, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var server = IDbContext.PlexServers.First();

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        var command = new ResetFailedLibrarySyncJobsCommand(server.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        // CheckQueuedCommand should not be called when no jobs were reset
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldCheckQueuedJobs_WhenNoFailedJobsNeedReset()
    {
        // Arrange
        await SetupDatabase(4007, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var server = dbContext.PlexServers.Single();
        var library = dbContext.PlexLibraries.Single();
        await dbContext.LibrarySyncJobQueues.AddAsync(
            new LibrarySyncJobQueue
            {
                PlexServerId = server.Id,
                PlexLibraryId = library.Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Queued,
                CreatedAt = DateTime.UtcNow,
                IsServerOffline = true,
            },
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new ResetFailedLibrarySyncJobsCommand(server.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var queueItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().SingleAsync(CancellationToken);
        queueItem.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        queueItem.IsServerOffline.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldClearErrorMessageAndTimestamps_WhenResettingFailedJobs()
    {
        // Arrange
        await SetupDatabase(4006, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
        });

        var dbContext = IDbContext;
        var server = dbContext.PlexServers.First();
        var library = dbContext.PlexLibraries.First();

        var failedItem = new LibrarySyncJobQueue
        {
            PlexServerId = server.Id,
            PlexLibraryId = library.Id,
            Priority = 1,
            Status = LibrarySyncJobStatus.Failed,
            CreatedAt = DateTime.UtcNow.AddHours(-2),
            StartedAt = DateTime.UtcNow.AddHours(-1),
            CompletedAt = DateTime.UtcNow,
            ErrorMessage = "Server connection timed out",
            IsServerOffline = true,
            PendingCancellationAccountId = await dbContext
                .PlexAccounts.Select(x => x.Id)
                .SingleAsync(CancellationToken),
        };

        await dbContext.LibrarySyncJobQueues.AddAsync(failedItem, CancellationToken);
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        var command = new ResetFailedLibrarySyncJobsCommand(server.Id);

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var updatedItem = await dbContext.LibrarySyncJobQueues.AsNoTracking().FirstAsync(CancellationToken);

        updatedItem.Status.ShouldBe(LibrarySyncJobStatus.Queued);
        updatedItem.StartedAt.ShouldBeNull();
        updatedItem.CompletedAt.ShouldBeNull();
        updatedItem.ErrorMessage.ShouldBeNull();
        updatedItem.IsServerOffline.ShouldBeFalse();
        updatedItem.PendingCancellationAccountId.ShouldBeNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldNotResetFailedJob_WhenLibraryIsDisabledOrInaccessible(bool disabled)
    {
        // Arrange
        await SetupDatabase(4009, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var server = dbContext.PlexServers.Single();
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        if (disabled)
            await dbContext
                .PlexLibraries.Where(x => x.Id == libraries[1].Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        else
            await dbContext
                .PlexAccountLibraries.Where(x => x.PlexLibraryId == libraries[1].Id)
                .ExecuteDeleteAsync(CancellationToken);
        dbContext.LibrarySyncJobQueues.AddRange(
            new LibrarySyncJobQueue
            {
                PlexServerId = server.Id,
                PlexLibraryId = libraries[0].Id,
                Priority = 1,
                Status = LibrarySyncJobStatus.Failed,
                CreatedAt = DateTime.UtcNow,
                ErrorMessage = "enabled failure",
            },
            new LibrarySyncJobQueue
            {
                PlexServerId = server.Id,
                PlexLibraryId = libraries[1].Id,
                Priority = 2,
                Status = LibrarySyncJobStatus.Failed,
                CreatedAt = DateTime.UtcNow,
                ErrorMessage = "disabled failure",
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(new ResetFailedLibrarySyncJobsCommand(server.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.ErrorMessage,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe([
            new
            {
                PlexLibraryId = libraries[0].Id,
                Status = LibrarySyncJobStatus.Queued,
                ErrorMessage = (string?)null,
            },
            new
            {
                PlexLibraryId = libraries[1].Id,
                Status = LibrarySyncJobStatus.Failed,
                ErrorMessage = (string?)"disabled failure",
            },
        ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldNotWakeAnotherServer_WhenNoAccountHasBothGrantAndTokenOnReconnectedServer()
    {
        await SetupDatabase(4011, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 2;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var libraries = await db
            .PlexLibraries.OrderBy(x => x.PlexServerId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = libraries[0].PlexServerId;
        var account = await db.PlexAccounts.MinAsync(x => x.Id, CancellationToken);
        await db
            .PlexAccountLibraries.Where(x => x.PlexServerId == target && x.PlexAccountId != account)
            .ExecuteDeleteAsync(CancellationToken);
        await db
            .PlexAccountServers.Where(x => x.PlexServerId == target && x.PlexAccountId == account)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AuthToken, " "), CancellationToken);
        var admissions = libraries
            .Select(
                (library, i) =>
                    new LibrarySyncJobQueue
                    {
                        PlexServerId = library.PlexServerId,
                        PlexLibraryId = library.Id,
                        Priority = i + 1,
                        CreatedAt = DateTime.UnixEpoch.AddMinutes(i),
                        Status = i % 2 == 0 ? LibrarySyncJobStatus.Failed : LibrarySyncJobStatus.Queued,
                        ErrorMessage = i % 2 == 0 ? $"failure-{library.Id}" : null,
                        IsServerOffline = true,
                        ForceMediaRefresh = i % 2 == 0,
                    }
            )
            .ToList();
        db.LibrarySyncJobQueues.AddRange(admissions);
        await db.SaveChangesAsync(CancellationToken);
        (
            await db
                .LibrarySyncJobQueues.WhereCanSync(db)
                .OrderBy(x => x.PlexLibraryId)
                .Select(x => x.PlexLibraryId)
                .ToListAsync(CancellationToken)
        ).ShouldBe([libraries[2].Id, libraries[3].Id]);

        var result = await Sut.ExecuteAsync(new ResetFailedLibrarySyncJobsCommand(target), CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        using var after = IDbContext;
        var rows = await after
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .OrderBy(x => x.Priority)
            .ToListAsync(CancellationToken);
        rows.Select(x =>
                (
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.Priority,
                    x.CreatedAt,
                    x.Status,
                    x.ErrorMessage,
                    x.IsServerOffline,
                    x.ForceMediaRefresh
                )
            )
            .ShouldBe(
                admissions.Select(x =>
                    (
                        x.PlexServerId,
                        x.PlexLibraryId,
                        x.Priority,
                        x.CreatedAt,
                        x.Status,
                        x.ErrorMessage,
                        x.IsServerOffline,
                        x.ForceMediaRefresh
                    )
                )
            );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotResetFailedJobs_WhenParentServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(4010, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var dbContext = IDbContext;
        var server = dbContext.PlexServers.Single();
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        await dbContext
            .PlexServers.Where(x => x.Id == server.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        dbContext.LibrarySyncJobQueues.AddRange(
            libraries.Select(
                (library, index) =>
                    new LibrarySyncJobQueue
                    {
                        PlexServerId = server.Id,
                        PlexLibraryId = library.Id,
                        Priority = index + 1,
                        Status = index == 0 ? LibrarySyncJobStatus.Failed : LibrarySyncJobStatus.Queued,
                        CreatedAt = DateTime.UtcNow,
                        ErrorMessage = index == 0 ? "disabled failure" : null,
                    }
            )
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var result = await Sut.ExecuteAsync(new ResetFailedLibrarySyncJobsCommand(server.Id), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var after = await dbContext
            .LibrarySyncJobQueues.IgnoreQueryFilters()
            .OrderBy(x => x.PlexLibraryId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.Status,
                x.ErrorMessage,
            })
            .ToListAsync(CancellationToken);
        after.ShouldBe([
            new
            {
                PlexLibraryId = libraries[0].Id,
                Status = LibrarySyncJobStatus.Failed,
                ErrorMessage = (string?)"disabled failure",
            },
            new
            {
                PlexLibraryId = libraries[1].Id,
                Status = LibrarySyncJobStatus.Queued,
                ErrorMessage = (string?)null,
            },
        ]);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CheckQueuedPlexLibraryToSyncCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
    }
}
