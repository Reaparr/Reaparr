namespace Reaparr.Application.UnitTests;

public class RestartDownloadTaskCommandUnitTests : BaseCommandUnitTest<RestartDownloadTaskCommand>
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldRequeueDownloadTasks_WhenRestartingValidId(bool multipart, bool collision)
    {
        // Arrange
        var seed = await SetupDatabase(72153, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var source = await db.PlexMovies.AsTracking().Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        if (multipart)
        {
            var extra = FakeData.GetPlexMovieMediaData(seed).Generate();
            db.Entry(extra)
                .CurrentValues.SetValues(
                    new
                    {
                        PlexMovieId = source.Id,
                        source.PlexLibraryId,
                        source.PlexServerId,
                        source.PlexApiRatingKey,
                    }
                );
            db.PlexMovieData.Add(extra);
            var sibling = FakeData.GetDownloadTaskMovieFile(seed).Generate();
            db.Entry(sibling)
                .CurrentValues.SetValues(
                    new
                    {
                        ParentId = movie.Id,
                        movie.PlexServerId,
                        movie.PlexLibraryId,
                    }
                );
            db.DownloadTaskMovieFile.Add(sibling);
        }
        var parts = source.MediaDataList.ToArray();
        parts.Length.ShouldBe(multipart ? 2 : 1);
        movie.Children.Count.ShouldBe(parts.Length);
        movie.DownloadStatus = DownloadStatus.Stopped;
        var expected = new Dictionary<Guid, PlexMovieMediaData>();
        foreach (var file in movie.Children)
        {
            var i = expected.Count;
            var part = parts[i];
            db.Entry(part)
                .CurrentValues.SetValues(
                    new
                    {
                        PlexApiMediaId = 7001L,
                        PlexApiPartId = 8001L + i,
                        GeneratedFilename = collision ? "Movie.2024.mkv" : $"Movie.part{i + 1}.mkv",
                        Key = $"/library/parts/{8001 + i}/file.mkv",
                        Size = 8192L + i,
                    }
                );
            db.Entry(file)
                .CurrentValues.SetValues(
                    new
                    {
                        source.PlexApiRatingKey,
                        part.PlexApiMediaId,
                        part.PlexApiPartId,
                        Title = $"old-{i}.mkv",
                        FileName = $"old-{i}.mkv",
                        DownloadStatus = DownloadStatus.Stopped,
                        DataReceived = 512L,
                        DirectoryMeta = file.DirectoryMeta with
                        {
                            DownloadRootPath = "/downloads",
                            DestinationRootPath = "/movies",
                            DestinationSource = DownloadDestinationSource.Library,
                            RestartCleanupRequired = true,
                        },
                    }
                );
            expected.Add(file.Id, part);
        }
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBe(DownloadStatus.Stopped);
        var handlerDb = IDbContext;
        SetupDependencies(b =>
        {
            b.RegisterInstance(handlerDb).As<IReaparrDbContext>().ExternallyOwned();
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
        });
        SetupFileSystem(fs =>
        {
            foreach (var child in movie.Children)
                fs.AddFile(child.DownloadFilePath, new MockFileData("partial"));
        });
        var cleanup = Mock.Create<DeleteDownloadTaskFilesCommandHandler>();
        var attempts = collision ? 2 : 1;
        var stop = Mock.Create<StopDownloadTaskCommandHandler>();
        foreach (var file in movie.Children)
        {
            var key = file.ToKey();
            Mock.Mock<IDownloadTaskScheduler>()
                .Setup(x => x.IsDownloading(key, CancellationToken))
                .ReturnsAsync(false)
                .Verifiable(Times.Exactly(attempts));
            Mock.Mock<IMoveDownloadFileScheduler>()
                .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
                .ReturnsAsync(false)
                .Verifiable(Times.Exactly(attempts));
            Mock.Mock<ICommandExecutor>()
                .Setup(x => x.Send(new StopDownloadTaskCommand(key) { RequireCleanRestart = true }, CancellationToken))
                .Returns(
                    (StopDownloadTaskCommand command, CancellationToken token) => stop.ExecuteAsync(command, token)
                )
                .Verifiable(Times.Exactly(attempts));
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<DeleteDownloadTaskFilesCommand>(c =>
                            c.SkipCompletedFiles && !c.PartialsOnly && c.Keys.SequenceEqual(new[] { key })
                        ),
                        CancellationToken
                    )
                )
                .Returns(
                    (DeleteDownloadTaskFilesCommand command, CancellationToken token) =>
                        cleanup.ExecuteAsync(command, token)
                )
                .Verifiable(Times.Exactly(attempts));
        }
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { movie.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBe(DownloadStatus.Queued);
                foreach (var file in movie.Children)
                    (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBe(DownloadStatus.Queued);
            })
            .Verifiable(Times.Exactly(attempts));
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(movie.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var persisted = await db.DownloadTaskMovieFile.ToDictionaryAsync(x => x.Id, CancellationToken);
        persisted.Keys.Order().ShouldBe(expected.Keys.Order());
        persisted.Values.Select(x => x.DownloadFilePath).Distinct().Count().ShouldBe(parts.Length);
        persisted.Values.Select(x => x.DestinationFilePath).Distinct().Count().ShouldBe(parts.Length);
        var logs = await db
            .DownloadTaskMovieFileLogs.Where(x => x.Status == DownloadStatus.Queued)
            .ToListAsync(CancellationToken);
        logs.Where(x => x.LogLevel == NotificationLevel.Debug).ShouldBeEmpty();
        var infoLogs = logs.Where(x => x.LogLevel == NotificationLevel.Information).ToList();
        infoLogs.Select(x => x.DownloadTaskFileId).Distinct().Order().ShouldBe(expected.Keys.Order());
        foreach (var (id, part) in expected)
        {
            var saved = persisted[id];
            (saved.ParentId, saved.PlexApiMediaId, saved.PlexApiPartId).ShouldBe((movie.Id, 7001L, part.PlexApiPartId));
            saved.DirectoryMeta.DownloadRootPath.ShouldBe("/downloads");
            saved.DirectoryMeta.DestinationRootPath.ShouldBe("/movies");
            saved.DirectoryMeta.DestinationSource.ShouldBe(DownloadDestinationSource.Library);
            saved.DirectoryMeta.RestartCleanupRequired.ShouldBeFalse();
            Mock.Container.Resolve<IFile>()
                .Exists(movie.Children.Single(x => x.Id == id).DownloadFilePath)
                .ShouldBeFalse();
            var name = collision ? $"Movie.2024.part{part.PlexApiPartId}.mkv" : part.GetFileName;
            (saved.Title, saved.FileName, saved.FileLocationUrl).ShouldBe((name, name, part.Key));
            saved.FullTitle.ShouldBe($"{source.FullTitle}/{name}");
            (saved.DataReceived, saved.DataTotal, saved.DownloadStatus).ShouldBe(
                (0L, part.Size, DownloadStatus.Queued)
            );
            var fileLogs = infoLogs.Where(x => x.DownloadTaskFileId == id).ToList();
            fileLogs.Count.ShouldBe(2);
            fileLogs.All(x => x.DownloadTaskMovieId == movie.Id).ShouldBeTrue();
            fileLogs.ShouldContain(x =>
                x.Message.Contains(name) && x.Message.Contains("transitioned to status: Queued")
            );
            fileLogs.ShouldContain(x => x.Message.Contains(name) && x.Message.Contains("queued again."));
        }
        if (collision)
        {
            // Production dispatches each restart in a separate command scope.
            handlerDb.ClearChangeTracker();
            var repeated = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(movie.Id));
            repeated.IsSuccess.ShouldBeTrue();
            repeated.Errors.ShouldBeEmpty();
            var again = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
            again
                .Select(x => (x.Id, x.DownloadFilePath, x.DestinationFilePath, x.DownloadStatus))
                .ShouldBe(
                    persisted
                        .Values.OrderBy(x => x.Id)
                        .Select(x => (x.Id, x.DownloadFilePath, x.DestinationFilePath, DownloadStatus.Queued))
                );
        }
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false, false, false, false)]
    [Arguments(true, false, false, false)]
    [Arguments(false, true, false, false)]
    [Arguments(false, false, true, false)]
    [Arguments(false, true, true, false)]
    [Arguments(false, false, true, true)]
    [Arguments(false, true, true, true)]
    public async Task ShouldKeepOriginalSourceAndBlockQueue_WhenRestartCleanupIsIncomplete(
        bool deletionFailed,
        bool newerStop,
        bool removePartial,
        bool dispatchFailed
    )
    {
        // Arrange
        await SetupDatabase(72171, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var before = file.DirectoryMeta with { DestinationSource = DownloadDestinationSource.Library };
        db.Entry(file).CurrentValues.SetValues(new { DirectoryMeta = before });
        file.DownloadStatus = DownloadStatus.Paused;
        file.DataReceived = deletionFailed ? 4 : 0;
        await db.SaveChangesAsync(CancellationToken);
        var path = deletionFailed ? file.DownloadFilePath : file.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs =>
        {
            fs.AddFile(path, new MockFileData("keep"));
            if (removePartial)
                fs.AddFile(file.DownloadFilePath, new MockFileData("partial"));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var stop = Mock.Create<StopDownloadTaskCommandHandler>();
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var failedDispatcher = new Mock<IDownloadTaskUpdateDispatcher>(MockBehavior.Strict);
        failedDispatcher
            .Setup(x => x.TryChangeStatusAsync(key, DownloadStatus.Stopped, CancellationToken.None))
            .ReturnsAsync((false, Result.Fail("Failed before advancing the stop revision")))
            .Verifiable(dispatchFailed ? Times.Once() : Times.Never());
        var cleanup = Mock.Create<DeleteDownloadTaskFilesCommandHandler>(
            new NamedParameter("dispatcher", dispatchFailed ? failedDispatcher.Object : dispatcher)
        );
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(key, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new StopDownloadTaskCommand(key) { RequireCleanRestart = true }, CancellationToken))
            .Returns((StopDownloadTaskCommand command, CancellationToken token) => stop.ExecuteAsync(command, token))
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c =>
                        c.Keys.SequenceEqual(new[] { key })
                        && !c.PartialsOnly
                        && c.SkipCompletedFiles
                        && c.PreservePlainFile == !deletionFailed
                    ),
                    CancellationToken
                )
            )
            .Returns(
                async (DeleteDownloadTaskFilesCommand command, CancellationToken token) =>
                {
                    if (deletionFailed)
                        return Result.Fail(new ExceptionalError(new UnauthorizedAccessException(path)));
                    var deleted = await cleanup.ExecuteAsync(command, token);
                    if (newerStop)
                        await Mock
                            .Container.Resolve<IDownloadTaskUpdateDispatcher>()
                            .OnStatusChangedAsync(key, DownloadStatus.Stopped, token);
                    return deleted;
                }
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(key.Id));

        // Assert
        (result.IsFailed, result.IsCancelled, result.Errors.Count).ShouldBe((true, false, 1));
        result.HasException<UnauthorizedAccessException>().ShouldBe(deletionFailed);
        var after = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (after.ToKey(), after.DownloadStatus, after.DirectoryMeta, after.FileName, after.DataReceived).ShouldBe(
            (
                key,
                newerStop ? DownloadStatus.Stopped : DownloadStatus.StorageError,
                before with
                {
                    RestartCleanupRequired = !newerStop,
                },
                file.FileName,
                file.DataReceived
            )
        );
        var candidates = await IDbContext.GetDownloadQueueCandidatesAsync(
            key.PlexServerId,
            [DownloadStatus.StorageError],
            CancellationToken
        );
        var selection = Mock.Create<DownloadQueue>().GetNextDownloadTask(candidates, out var retryAt);
        selection.IsSuccess.ShouldBeTrue();
        selection.Errors.ShouldBeEmpty();
        selection.Value.ShouldBeNull();
        retryAt.ShouldBeNull();
        var files = Mock.Container.Resolve<IFile>();
        (await files.ReadAllTextAsync(path, CancellationToken)).ShouldBe("keep");
        if (removePartial)
            files.Exists(file.DownloadFilePath).ShouldBeFalse();
        failedDispatcher.Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, DownloadStatus.Completed)]
    [Arguments(true, DownloadStatus.Paused)]
    [Arguments(false, DownloadStatus.Paused)]
    public async Task ShouldRestartWithoutWedging_WhenRetainedOrSameRootDownloadHasPlainFile(
        bool keepInDownloads,
        DownloadStatus initialStatus
    )
    {
        // Arrange
        await SetupDatabase(72172, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var movie = await db
            .PlexMovies.Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var source = movie.MediaDataList.First();
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var before = file.DirectoryMeta with
        {
            DownloadRootPath = "/downloads",
            DestinationRootPath = keepInDownloads ? "/movies" : "/downloads",
            DestinationSource = DownloadDestinationSource.Library,
            KeepCompletedInDownloadFolder = keepInDownloads,
        };
        db.Entry(file)
            .CurrentValues.SetValues(
                new
                {
                    DirectoryMeta = before,
                    movie.PlexServerId,
                    movie.PlexLibraryId,
                    movie.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                }
            );
        file.FileName = source.GetFileName;
        file.Title = source.GetFileName;
        file.DownloadStatus = initialStatus;
        file.DataReceived = 0;
        await db.SaveChangesAsync(CancellationToken);
        var key = file.ToKey();
        var plainPath = file.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs => fs.AddFile(plainPath, new MockFileData("existing")));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var stop = Mock.Create<StopDownloadTaskCommandHandler>();
        var cleanup = Mock.Create<DeleteDownloadTaskFilesCommandHandler>();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.IsDownloading(key, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new StopDownloadTaskCommand(key) { RequireCleanRestart = true }, CancellationToken))
            .Returns((StopDownloadTaskCommand command, CancellationToken token) => stop.ExecuteAsync(command, token))
            .Verifiable(Times.Once());
        if (initialStatus != DownloadStatus.Completed)
            executor
                .Setup(x =>
                    x.Send(
                        It.Is<DeleteDownloadTaskFilesCommand>(c =>
                            c.Keys.SequenceEqual(new[] { key })
                            && !c.PartialsOnly
                            && c.SkipCompletedFiles
                            && c.PreservePlainFile
                        ),
                        CancellationToken
                    )
                )
                .Returns(
                    (DeleteDownloadTaskFilesCommand command, CancellationToken token) =>
                        cleanup.ExecuteAsync(command, token)
                )
                .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(key.Id));

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        var after = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (after.ToKey(), after.DownloadStatus, after.DirectoryMeta.RestartCleanupRequired).ShouldBe(
            (key, DownloadStatus.Queued, false)
        );
        (await Mock.Container.Resolve<IFile>().ReadAllTextAsync(plainPath, CancellationToken)).ShouldBe("existing");
        executor.Verify();
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSetSourceUnavailable_WhenSourceCannotBeResolvedOnRestart()
    {
        // Arrange
        await SetupDatabase(72154, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var movieTask = await db.DownloadTaskMovie.Include(x => x.Children).SingleAsync(CancellationToken);
        var child = movieTask.Children.Single();
        var key = child.ToKey();
        (await db.SetDownloadStatus(key, DownloadStatus.Stopped)).ShouldBe(1);
        await db.PlexMovieData.ExecuteDeleteAsync(CancellationToken);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(key), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackDownloadFailedAsync(key.Id, key.Type, DownloadStatus.SourceUnavailable))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e =>
                        e.PlexServerIds.SequenceEqual(new[] { movieTask.PlexServerId })
                    ),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(movieTask.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var saved = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (saved.ToKey(), saved.ParentId, saved.DownloadStatus, saved.FileLocationUrl).ShouldBe(
            (key, movieTask.Id, DownloadStatus.SourceUnavailable, child.FileLocationUrl)
        );
        (await db.GetDownloadStatusAsync(movieTask.ToKey())).ShouldBe(DownloadStatus.SourceUnavailable);
        Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>().GetLifecycleRevision(key.Id).ShouldBe(2L);
        var statuses = await db
            .DownloadTaskMovieFileLogs.Where(x => x.DownloadTaskFileId == key.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.Status)
            .ToListAsync(CancellationToken);
        statuses.Last().ShouldBe(DownloadStatus.SourceUnavailable);
        statuses.ShouldNotContain(DownloadStatus.Queued);
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRejectRestartWithoutQueuing_WhenLibraryIsDisabled(bool parent)
    {
        await SetupDatabase(72159, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.Completed;
        task.DataReceived = task.DataTotal = 4;
        await db.SaveChangesAsync(CancellationToken);
        var selection = parent ? task.ToParentKey() : task.ToKey();
        (
            await db
                .PlexLibraries.Where(x => x.Id == task.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        (await db.GetDownloadTaskKeyAsync(selection.Id, CancellationToken)).ShouldBe(selection);
        (await db.GetDownloadTaskAsync(selection, CancellationToken)).ShouldBeNull();
        var path = task.DownloadFilePath.RemoveReapTempSuffix();
        byte[] bytes = [2, 4, 6, 8];
        SetupFileSystem(fs => fs.AddFile(path, new MockFileData(bytes)));

        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(selection.Id));

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.FindStatusCode().ShouldBe(404);
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(selection.Id.ToString());
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.ToKey(), saved.DownloadStatus, saved.DataReceived).ShouldBe(
            (task.ToKey(), DownloadStatus.Completed, 4L)
        );
        (await Mock.Container.Resolve<IFile>().ReadAllBytesAsync(path, CancellationToken)).ShouldBe(bytes);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNotFoundWithoutQueueCheck_WhenServerClearRemovesSelectedFilesDuringRestart()
    {
        // Arrange
        await SetupDatabase(72165, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var file = movie.Children.Single();
        movie.DownloadStatus = file.DownloadStatus = DownloadStatus.Completed;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(movie.ToKey(), DownloadStatus.Restarting, CancellationToken))
            .Returns(async () =>
            {
                var clear = await Mock.Create<ClearCompletedDownloadTasksByServerIdCommandHandler>()
                    .ExecuteAsync(
                        new ClearCompletedDownloadTasksByServerIdCommand(movie.PlexServerId),
                        CancellationToken
                    );
                clear.IsSuccess.ShouldBeTrue();
                clear.Errors.ShouldBeEmpty();
                clear.Value.ShouldBe(1);
            })
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(movie.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.FindStatusCode().ShouldBe(404);
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(movie.Id.ToString());
        (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBeNull();
        (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBeNull();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenDownloadTaskDoesNotExist()
    {
        // Arrange
        await SetupDatabase(72155, config => config.MovieDownloadTasksCount = 1);

        var missingId = Guid.NewGuid();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnStatusChangedAsync(
                    It.IsAny<DownloadTaskKey>(),
                    It.IsAny<DownloadStatus>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<CheckDownloadQueueEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(missingId));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.FindStatusCode().ShouldBe(404);
        result.Errors.Single().Message.ShouldContain(missingId.ToString());
        result.Errors.Single().Message.ShouldContain(nameof(DownloadTaskGeneric));

        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<StopDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnStopFailure_AndNotPublishQueueEvent_WhenStoppingChildTaskFails(bool selectFile)
    {
        // Arrange
        await SetupDatabase(72156, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var child = movie.Children.Single();
        movie.DownloadStatus = child.DownloadStatus = DownloadStatus.Completed;
        child.DataReceived = child.DataTotal;
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        var failedChild = child.ToKey();
        (await db.GetDownloadStatusAsync(failedChild)).ShouldBe(DownloadStatus.Completed);
        var stopFailure = Result.Fail("Stop failed for test");
        SetupDependencies(b => b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(failedChild), CancellationToken))
            .ReturnsAsync(stopFailure)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(selectFile ? child.Id : movie.Id));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ShouldBeSameAs(stopFailure);
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().Message.ShouldBe("Stop failed for test");

        var after = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (after.ToKey(), after.DownloadStatus, after.DataReceived, after.FileName).ShouldBe(
            (failedChild, DownloadStatus.Completed, child.DataTotal, child.FileName)
        );
        (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBe(DownloadStatus.Completed);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldMapMovieFieldsStrictly_WhenRestartRefreshesMovieDownloadTask()
    {
        // Arrange
        await SetupDatabase(72160, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var parent = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken)).Single();
        var childKey = (await IDbContext.GetDownloadableChildTaskKeys(parent.ToKey(), CancellationToken)).Single();

        var sourceMedia = await IDbContext
            .PlexMovieData.Select(x => new
            {
                x.PlexApiMediaId,
                x.PlexApiPartId,
                x.PlexMovie!.PlexApiRatingKey,
                x.Size,
                x.Key,
                x.GetFileName,
            })
            .SingleAsync(CancellationToken);

        var snapshot = InterruptedDownload();
        await IDbContext
            .DownloadTaskMovieFile.Where(x => x.Id == childKey.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped)
                        .SetProperty(x => x.PlexApiMediaId, sourceMedia.PlexApiMediaId)
                        .SetProperty(x => x.PlexApiPartId, sourceMedia.PlexApiPartId)
                        .SetProperty(x => x.PlexApiRatingKey, sourceMedia.PlexApiRatingKey)
                        .SetProperty(x => x.FileLocationUrl, "/old/part")
                        .SetProperty(x => x.DataTotal, snapshot.TotalFileSize)
                        .SetProperty(x => x.DataReceived, 16L)
                        .SetProperty(x => x.Title, "old.mkv")
                        .SetProperty(x => x.FileName, "old.mkv")
                        .SetProperty(x => x.FileDataTransferred, 12L)
                        .SetProperty(x => x.CurrentFileTransferBytesOffset, 12L)
                        .SetProperty(x => x.Percentage, 50m)
                        .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                CancellationToken
            );

        var before = await IDbContext.DownloadTaskMovieFile.SingleAsync(x => x.Id == childKey.Id, CancellationToken);
        before.DataTotal.ShouldNotBe(sourceMedia.Size);
        before.DirectDownloadSnapshot.ShouldNotBeNull().Chunks.Single().Position.ShouldBe(16L);
        (before.FileDataTransferred, before.CurrentFileTransferBytesOffset, before.Percentage).ShouldBe(
            (12L, 12L, 50m)
        );
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(childKey), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { parent.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(parent.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var after = await IDbContext.DownloadTaskMovieFile.FirstAsync(x => x.Id == childKey.Id, CancellationToken);
        after.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        after.Id.ShouldBe(before.Id);
        after.ParentId.ShouldBe(before.ParentId);
        after.PlexApiMediaId.ShouldBe(before.PlexApiMediaId);
        after.PlexApiPartId.ShouldBe(before.PlexApiPartId);
        after.HashId.ShouldBe(before.HashId);
        after.DestinationFolderPathId.ShouldBe(before.DestinationFolderPathId);
        after.DataReceived.ShouldBe(0);
        after.DataTotal.ShouldBe(sourceMedia.Size);
        after.FileLocationUrl.ShouldBe(sourceMedia.Key);
        after.DirectDownloadSnapshot.ShouldBeNull();
        after.DownloadSpeed.ShouldBe(0);
        after.FileTransferSpeed.ShouldBe(0);
        after.FileDataTransferred.ShouldBe(0);
        after.TimeRemaining.ShouldBe(0);
        after.DownloadClientType.ShouldBe(before.DownloadClientType);
        after.DirectoryMeta.ShouldNotBeNull();
        after.DirectoryMeta.DownloadRootPath.ShouldBe(before.DirectoryMeta.DownloadRootPath);
        after.DirectoryMeta.DestinationRootPath.ShouldBe(before.DirectoryMeta.DestinationRootPath);
        after.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBe(before.DirectoryMeta.KeepCompletedInDownloadFolder);
        after.DirectoryMeta.MovieFolder.ShouldNotBeNullOrWhiteSpace();
        (after.CurrentFileTransferBytesOffset, after.Percentage).ShouldBe((0L, 0m));
        (after.FileName, after.Title).ShouldBe((sourceMedia.GetFileName, sourceMedia.GetFileName));
        after.FullTitle.ShouldEndWith($"/{sourceMedia.GetFileName}");
        (await IDbContext.GetDownloadStatusAsync(parent.ToKey())).ShouldBe(DownloadStatus.Queued);
        Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>().GetLifecycleRevision(childKey.Id).ShouldBe(2L);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldMapEpisodeFieldsStrictly_WhenRestartRefreshesEpisodeDownloadTask()
    {
        // Arrange
        await SetupDatabase(72161, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var parent = (await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken)).Single();
        var childKey = (await IDbContext.GetDownloadableChildTaskKeys(parent.ToKey(), CancellationToken)).Single();

        var sourceMedia = await IDbContext
            .PlexTvShowEpisodeData.Select(x => new
            {
                x.PlexApiMediaId,
                x.PlexApiPartId,
                x.PlexTvShowEpisode!.PlexApiRatingKey,
                x.Size,
                x.Key,
                x.GetFileName,
            })
            .SingleAsync(CancellationToken);
        var snapshot = InterruptedDownload();
        var episode = await IDbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        var directory = episode.DirectoryMeta with { DestinationSource = DownloadDestinationSource.SavedFolder };

        await IDbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == childKey.Id)
            .ExecuteUpdateAsync(
                p =>
                    p.SetProperty(x => x.DirectoryMeta, directory)
                        .SetProperty(x => x.DownloadStatus, DownloadStatus.Stopped)
                        .SetProperty(x => x.PlexApiMediaId, sourceMedia.PlexApiMediaId)
                        .SetProperty(x => x.PlexApiPartId, sourceMedia.PlexApiPartId)
                        .SetProperty(x => x.PlexApiRatingKey, sourceMedia.PlexApiRatingKey)
                        .SetProperty(x => x.FileLocationUrl, "/old/part")
                        .SetProperty(x => x.DataTotal, snapshot.TotalFileSize)
                        .SetProperty(x => x.DataReceived, 16L)
                        .SetProperty(x => x.Title, "old.mkv")
                        .SetProperty(x => x.FileName, "old.mkv")
                        .SetProperty(x => x.FileDataTransferred, 12L)
                        .SetProperty(x => x.CurrentFileTransferBytesOffset, 12L)
                        .SetProperty(x => x.Percentage, 50m)
                        .SetProperty(x => x.DirectDownloadSnapshot, snapshot),
                CancellationToken
            );

        var before = await IDbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(
            x => x.Id == childKey.Id,
            CancellationToken
        );
        before.DataTotal.ShouldNotBe(sourceMedia.Size);
        before.DirectDownloadSnapshot.ShouldNotBeNull().Chunks.Single().Position.ShouldBe(16L);
        (before.FileDataTransferred, before.CurrentFileTransferBytesOffset, before.Percentage).ShouldBe(
            (12L, 12L, 50m)
        );
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(RefreshDataType.DownloadTasks))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(childKey) { RequireCleanRestart = true }, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { parent.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(parent.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        var after = await IDbContext.DownloadTaskTvShowEpisodeFile.FirstAsync(
            x => x.Id == childKey.Id,
            CancellationToken
        );
        after.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        after.Id.ShouldBe(before.Id);
        after.ParentId.ShouldBe(before.ParentId);
        after.PlexApiMediaId.ShouldBe(before.PlexApiMediaId);
        after.PlexApiPartId.ShouldBe(before.PlexApiPartId);
        after.HashId.ShouldBe(before.HashId);
        after.DestinationFolderPathId.ShouldBe(before.DestinationFolderPathId);
        after.DataReceived.ShouldBe(0);
        after.DataTotal.ShouldBe(sourceMedia.Size);
        after.FileLocationUrl.ShouldBe(sourceMedia.Key);
        after.DirectDownloadSnapshot.ShouldBeNull();
        after.DownloadSpeed.ShouldBe(0);
        after.FileTransferSpeed.ShouldBe(0);
        after.FileDataTransferred.ShouldBe(0);
        after.TimeRemaining.ShouldBe(0);
        after.DownloadClientType.ShouldBe(before.DownloadClientType);
        after.DirectoryMeta.ShouldNotBeNull();
        after.DirectoryMeta.DownloadRootPath.ShouldBe(before.DirectoryMeta.DownloadRootPath);
        after.DirectoryMeta.DestinationRootPath.ShouldBe(before.DirectoryMeta.DestinationRootPath);
        after.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBe(before.DirectoryMeta.KeepCompletedInDownloadFolder);
        after.DirectoryMeta.DestinationSource.ShouldBe(DownloadDestinationSource.SavedFolder);
        after.DirectoryMeta.TvShowFolder.ShouldNotBeNullOrWhiteSpace();
        after.DirectoryMeta.SeasonFolder.ShouldNotBeNullOrWhiteSpace();
        (after.CurrentFileTransferBytesOffset, after.Percentage).ShouldBe((0L, 0m));
        (after.FileName, after.Title).ShouldBe((sourceMedia.GetFileName, sourceMedia.GetFileName));
        after.FullTitle.ShouldEndWith($"/{sourceMedia.GetFileName}");
        (await IDbContext.GetDownloadStatusAsync(parent.ToKey())).ShouldBe(DownloadStatus.Queued);
        Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>().GetLifecycleRevision(childKey.Id).ShouldBe(2L);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldLeaveBothPartsPaused_WhenFirstRestartCannotDeletePartialFile()
    {
        await SetupDatabase(72163, config =>
        {
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        using var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        movie.DownloadStatus = DownloadStatus.Paused;
        var parts = movie.Children.OrderBy(x => x.Id).ToArray();
        parts.Length.ShouldBe(2);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            part.DownloadStatus = DownloadStatus.Paused;
            part.FileName = $"old-{i}.mkv";
            db.Entry(part).CurrentValues.SetValues(new { FileLocationUrl = $"/library/parts/{i + 1}/old.mkv" });
            part.DataReceived = 16 + i;
            part.DataTotal = 32;
            var snapshot = InterruptedDownload();
            part.DirectDownloadSnapshot = snapshot with
            {
                FileName = part.DownloadFilePath.RemoveReapTempSuffix(),
                Urls = ["http://plex" + part.FileLocationUrl],
                Chunks = [snapshot.Chunks.Single() with { Position = part.DataReceived }],
            };
        }
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        var keys = await db.GetDownloadableChildTaskKeys(movie.ToKey(), CancellationToken);
        keys.Select(x => x.Id).Order().ShouldBe(parts.Select(x => x.Id));
        var first = keys[0];
        var failure = Result.Fail("Partial file is locked");
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.OnStatusChangedAsync(movie.ToKey(), DownloadStatus.Restarting, CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskScheduler>().Setup(x => x.IsDownloading(first, CancellationToken)).ReturnsAsync(false);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(first, CancellationToken))
            .ReturnsAsync(false);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new StopDownloadTaskCommand(first), CancellationToken))
            .Returns(
                (StopDownloadTaskCommand cmd, CancellationToken ct) =>
                    Mock.Create<StopDownloadTaskCommandHandler>().ExecuteAsync(cmd, ct)
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c =>
                        c.SkipCompletedFiles
                        && !c.PartialsOnly
                        && !c.PreservePlainFile
                        && c.Keys.SequenceEqual(new[] { first })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(movie.Id));

        result.ShouldBeSameAs(failure);
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("Partial file is locked");
        var saved = await db.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        saved
            .Select(x =>
                (x.ToKey(), x.ParentId, x.DownloadStatus, x.FileName, x.FileLocationUrl, x.DataReceived, x.DataTotal)
            )
            .ShouldBe(
                parts.Select(x =>
                    (
                        x.ToKey(),
                        x.ParentId,
                        x.DownloadStatus,
                        x.FileName,
                        x.FileLocationUrl,
                        x.DataReceived,
                        x.DataTotal
                    )
                )
            );
        foreach (var part in saved)
        {
            var snapshot = part.DirectDownloadSnapshot.ShouldNotBeNull();
            snapshot.FileName.ShouldBe(part.DownloadFilePath.RemoveReapTempSuffix());
            snapshot.Urls.ShouldBe(["http://plex" + part.FileLocationUrl]);
            snapshot.Chunks.ShouldHaveSingleItem().Position.ShouldBe(part.DataReceived);
        }
        executor.Verify();
        executor.VerifyNoOtherCalls();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldEmitImmediateQueuedPatchAndAdvanceRevision_WhenRestartingSinglePartWithPausedSibling()
    {
        // Arrange
        await SetupDatabase(72162, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        var db = IDbContext;
        var movie = await db.DownloadTaskMovie.AsTracking().Include(x => x.Children).SingleAsync(CancellationToken);
        var source = await db.PlexMovies.AsTracking().Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var parts = source.MediaDataList.OrderBy(x => x.Id).ToArray();
        var children = movie.Children.OrderBy(x => x.Id).ToArray();
        parts.Length.ShouldBe(2);
        children.Length.ShouldBe(2);
        var target = children[0];
        var sibling = children[1];
        movie.DownloadStatus = DownloadStatus.Paused;
        db.Entry(parts[0])
            .CurrentValues.SetValues(
                new
                {
                    PlexApiMediaId = 9001L,
                    PlexApiPartId = 9101L,
                    GeneratedFilename = "Movie.part1.mkv",
                    Key = "/library/parts/9101/file.mkv",
                    Size = 4096L,
                }
            );
        db.Entry(target)
            .CurrentValues.SetValues(
                new
                {
                    source.PlexApiRatingKey,
                    PlexApiMediaId = 9001L,
                    PlexApiPartId = 9101L,
                    Title = "Movie.part1.mkv",
                    FileName = "Movie.part1.mkv",
                    DownloadStatus = DownloadStatus.Stopped,
                }
            );
        db.Entry(sibling).CurrentValues.SetValues(new { DownloadStatus = DownloadStatus.Paused, DataReceived = 256L });
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();

        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().AsSelf().SingleInstance()
        );
        var queuedPatchObserved = new TaskCompletionSource<List<DownloadPatchDTO>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        Mock.Mock<IDownloadHubService>()
            .Setup(x =>
                x.SendDownloadPatchAsync(
                    movie.PlexServerId,
                    It.IsAny<long>(),
                    It.IsAny<IReadOnlyCollection<DownloadPatchDTO>>(),
                    null,
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<int, long, IReadOnlyCollection<DownloadPatchDTO>, IReadOnlyCollection<Guid>?, CancellationToken>(
                (_, _, upserts, _, _) =>
                {
                    if (upserts.Any(u => u.Id == target.Id && u.Status == DownloadStatus.Queued))
                        queuedPatchObserved.TrySetResult(upserts.ToList());
                }
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.AtLeastOnce());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(target.ToKey()), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { movie.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var dispatcher = Mock.Container.Resolve<DownloadTaskUpdateDispatcher>();
        await dispatcher.StartAsync(CancellationToken);
        try
        {
            // Act
            var result = await TestHandlerExecuteAsync(new RestartDownloadTaskCommand(target.Id));
            var patchUpserts = await queuedPatchObserved.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

            // Assert
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            dispatcher.GetLifecycleRevision(target.Id).ShouldBe(2);
            (await db.GetDownloadStatusAsync(target.ToKey())).ShouldBe(DownloadStatus.Queued);
            (await db.GetDownloadStatusAsync(sibling.ToKey())).ShouldBe(DownloadStatus.Paused);
            (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBe(DownloadStatus.Paused);
            patchUpserts.Single(x => x.Id == target.Id).Status.ShouldBe(DownloadStatus.Queued);
            patchUpserts.Single(x => x.Id == movie.Id).Status.ShouldBe(DownloadStatus.Paused);
            var debugLogs = await db
                .DownloadTaskMovieFileLogs.Where(x =>
                    x.DownloadTaskFileId == target.Id && x.LogLevel == NotificationLevel.Debug
                )
                .ToListAsync(CancellationToken);
            debugLogs.ShouldBeEmpty();
            Mock.Mock<ICommandExecutor>().Verify();
            Mock.Mock<IEventPublisher>().Verify();
            Mock.Mock<IDownloadHubService>().Verify();
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    private static DirectDownloadSnapshot InterruptedDownload() =>
        new Downloader.DownloadPackage
        {
            FileName = "old.mkv",
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            Urls = ["http://plex/old/part"],
            Status = Downloader.DownloadStatus.Stopped,
            TotalFileSize = 32,
            SaveProgress = 50,
            Chunks = [new Downloader.Chunk(0, 31) { Position = 16 }],
        }.ToSnapshot();
}
