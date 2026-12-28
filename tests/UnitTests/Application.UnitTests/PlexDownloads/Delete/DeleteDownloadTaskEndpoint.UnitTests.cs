using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class DeleteDownloadTaskEndpointUnitTests
    : BaseEndpointUnitTest<DeleteDownloadTaskEndpoint, DeleteDownloadTaskEndpointRequest, BaseResultDTO>
{
    private void AddFileServices(IServiceCollection services)
    {
        services.AddSingleton(Mock.Container.Resolve<IFile>());
        services.AddSingleton(Mock.Container.Resolve<DownloadOutputPaths>());
        services.AddSingleton(Mock.Mock<IDownloadTaskUpdateDispatcher>().Object);
    }

    [Test]
    public async Task ShouldDispatchDeleteCommand_WhenDownloadTaskIdIsGiven()
    {
        // Arrange
        await SetupDatabase(45210, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var episodeFile = (await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken)).ToKey();
        var episodeFileId = episodeFile.Id;

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.Count == 4),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(parents => parents.Count == 0),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new StopDownloadTaskCommand(episodeFile) { PartialsOnly = true }, CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (DeleteDownloadTasksByKeyCommand command, CancellationToken ct) =>
                    new DeleteDownloadTasksByKeyCommandHandler(
                        dbContext,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadDeletionProcessed(
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { episodeFileId })),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { episodeFile })),
                    It.Is<ResultBase>(r => r.IsSuccess)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [episodeFileId] },
            AddFileServices
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<DeleteDownloadTasksByKeyCommand>(cmd => cmd.Keys.SequenceEqual(new[] { episodeFile })),
                        CancellationToken
                    ),
                Times.Once
            );
        (
            await dbContext.DownloadTaskTvShowEpisodeFile.AnyAsync(x => x.Id == episodeFileId, CancellationToken)
        ).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShowEpisode.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldStopDownloadingAndDispatchDelete_WhenTaskIsActivelyDownloading()
    {
        // Arrange
        await SetupDatabase(45211, config =>
        {
            config.PlexServerCount = 1;
            config.MovieCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movie = (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var movieId = movie.Id;
        var file = (await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.Count == 2 && keys.Contains(movie) && keys.Contains(file)
                    ),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(parents => parents.Count == 0),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<StopDownloadTaskCommand>(c => c.ResolvedKey == movie), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (DeleteDownloadTasksByKeyCommand command, CancellationToken ct) =>
                    new DeleteDownloadTasksByKeyCommandHandler(
                        dbContext,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            );

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [movieId] },
            AddFileServices
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<DeleteDownloadTasksByKeyCommand>(cmd =>
                            cmd.Keys.SequenceEqual(new[] { movie, file })
                            && cmd.PruneOnlyParentIds!.SetEquals(new[] { movieId })
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
        (await dbContext.DownloadTaskMovie.AnyAsync(x => x.Id == movieId, CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldKeepBothTasks_WhenStoppingTheSecondResolvedKeyFails()
    {
        // Arrange
        await SetupDatabase(45213, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var movie = (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey();
        var show = (await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken)).ToKey();
        var failure = Result.Fail("Movie stop failed");
        var request = new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [movie.Id, show.Id, show.Id] };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<StopDownloadTaskCommand>(c => c.ResolvedKey == show), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<StopDownloadTaskCommand>(c => c.ResolvedKey == movie), CancellationToken))
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadDeletionProcessed(
                    request.DownloadTaskIds,
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { show, movie })),
                    failure
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request, AddFileServices);

        // Assert
        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeFalse();
        result.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        (await dbContext.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey().ShouldBe(movie);
        (await dbContext.DownloadTaskTvShow.SingleAsync(CancellationToken)).ToKey().ShouldBe(show);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLeaveNewPhotoQueued_WhenFolderChangesDuringDelete(bool initiallyEmpty)
    {
        await SetupDatabase(45220, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var folder = await db.DownloadTaskPhotoFolders.SingleAsync(CancellationToken);
        var files = await db
            .DownloadTaskPhotoImageFiles.AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        files.Count.ShouldBe(2);
        var original = files[0];
        var added = files[1];
        added.DownloadStatus = DownloadStatus.Queued;
        added.DataReceived = 37;
        await db
            .DownloadTaskPhotoImageFiles.Where(x => initiallyEmpty || x.Id == added.Id)
            .ExecuteDeleteAsync(CancellationToken);
        if (!initiallyEmpty)
            (await db.SetDownloadStatus(original.ToKey(), DownloadStatus.Completed)).ShouldBe(1);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(It.Is<PauseDownloadTaskCommand>(c => c.DownloadTaskGuid == folder.Id), CancellationToken)
            )
            .Returns(
                async (PauseDownloadTaskCommand command, CancellationToken ct) =>
                {
                    db.DownloadTaskPhotoImageFiles.Add(added);
                    await db.SaveChangesAsync(ct);
                    return await Mock.Create<PauseDownloadTaskCommandHandler>().ExecuteAsync(command, ct);
                }
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), CancellationToken))
            .Returns(
                (DeleteDownloadTasksByKeyCommand command, CancellationToken ct) =>
                    new DeleteDownloadTasksByKeyCommandHandler(
                        db,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { original.ToKey() })),
                    It.IsAny<IReadOnlyCollection<DownloadTaskKey>>(),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(initiallyEmpty ? Times.Never() : Times.Once());

        var response = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest
            {
                DownloadTaskIds = initiallyEmpty ? [folder.Id] : [original.Id, folder.Id, folder.Id],
            },
            AddFileServices
        );

        response.Response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        response.Response.Errors.ShouldBeEmpty();
        using var after = IDbContext;
        (await after.DownloadTaskPhotoFolders.SingleAsync(CancellationToken)).ToKey().ShouldBe(folder.ToKey());
        var survivor = await after.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        (survivor.ToKey(), survivor.ParentId, survivor.DownloadStatus, survivor.DataReceived).ShouldBe(
            (added.ToKey(), folder.Id, DownloadStatus.Queued, 37L)
        );
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
        Mock.Mock<IFile>().Verify(x => x.Delete(It.IsAny<string>()), Times.Never());
        executor.Verify();
        executor.VerifyNoOtherCalls();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldKeepPhotoAndRejectDelete_WhenPauseDidNotPersist()
    {
        await SetupDatabase(45215, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var photo = await db.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        await db.SetDownloadStatus(photo.ToKey(), DownloadStatus.Queued);
        var request = new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [photo.Id] };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new PauseDownloadTaskCommand(photo.Id), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadDeletionProcessed(
                    request.DownloadTaskIds,
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { photo.ToKey() })),
                    It.Is<ResultBase>(r => r.IsFailed)
                )
            )
            .Verifiable(Times.Once());

        var result = await TestEndpointHandleAsync(request, AddFileServices);

        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeFalse();
        result.Response.Errors.Single().Message.ShouldBe("Not all selected photos could be paused for deletion.");
        (await db.GetDownloadStatusAsync(photo.ToKey())).ShouldBe(DownloadStatus.Queued);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepCompletedFileAndDeleteRows_WhenPhotoCompletesDuringPause(bool afterPause)
    {
        // Arrange — a photo finishes moving while its pause is in flight; deletion must drop
        // the DB rows without touching the file now living at its destination.
        await SetupDatabase(45216, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var photo = await db.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        var photoId = photo.Id;
        var photoFolderId = photo.ParentId;
        var folder = await db.DownloadTaskPhotoFolders.SingleAsync(x => x.Id == photoFolderId, CancellationToken);
        (await db.SetDownloadStatus(photo.ToKey(), DownloadStatus.Moving)).ShouldBe(1);
        var request = new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [photoId] };
        byte[] content = [31, 41, 59, 26];
        var plain = photo.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs => fs.AddFile(photo.DownloadFilePath, new MockFileData(content)));
        var fs = Mock.Container.Resolve<IFileSystem>();
        async Task CompleteAsync()
        {
            fs.File.Move(photo.DownloadFilePath, plain);
            (await db.SetDownloadStatus(photo.ToKey(), DownloadStatus.Completed)).ShouldBe(1);
        }
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new PauseDownloadTaskCommand(photoId), CancellationToken))
            .Returns(async () =>
            {
                if (afterPause)
                    await db.SetDownloadStatus(photo.ToKey(), DownloadStatus.MovePaused);
                else
                    await CompleteAsync();
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c => c.Keys.SequenceEqual(new[] { photo.ToKey() })),
                    CancellationToken
                )
            )
            .Returns<DeleteDownloadTaskFilesCommand, CancellationToken>(
                async (command, ct) =>
                {
                    await CompleteAsync();
                    return await Mock.Create<DeleteDownloadTaskFilesCommandHandler>().ExecuteAsync(command, ct);
                }
            )
            .Verifiable(afterPause ? Times.Once() : Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (DeleteDownloadTasksByKeyCommand command, CancellationToken ct) =>
                    new DeleteDownloadTasksByKeyCommandHandler(
                        db,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.Count == 2 && keys.Contains(photo.ToKey()) && keys.Contains(folder.ToKey())
                    ),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(parents => parents.Count == 0),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadDeletionProcessed(
                    request.DownloadTaskIds,
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { photo.ToKey() })),
                    It.Is<ResultBase>(r => r.IsSuccess)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request, AddFileServices);

        // Assert
        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeTrue();
        result.Response.Errors.Count.ShouldBe(0);
        (await db.DownloadTaskPhotoImageFiles.AnyAsync(x => x.Id == photoId, CancellationToken)).ShouldBeFalse();
        (await db.DownloadTaskPhotoFolders.AnyAsync(x => x.Id == photoFolderId, CancellationToken)).ShouldBeFalse();
        fs.File.Exists(photo.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepCompletedBytesAndNewChildren_WhenSelectionChangesBeforeParentDeletion(
        bool initiallyEmpty
    )
    {
        // Arrange
        await SetupDatabase(45218, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var original = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        original.DownloadStatus = DownloadStatus.Paused;
        await db.SaveChangesAsync(CancellationToken);
        var added = await db.DownloadTaskTvShowEpisodeFile.AsNoTracking().SingleAsync(CancellationToken);
        if (initiallyEmpty)
            await db.DownloadTaskTvShowEpisodeFile.ExecuteDeleteAsync(CancellationToken);
        var addedId = Guid.NewGuid();
        db.Entry(added).Property(nameof(added.Id)).CurrentValue = addedId;
        added.FileName = "next.mkv";
        added.DownloadStatus = DownloadStatus.Queued;
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.Is<StopDownloadTaskCommand>(c => c.ResolvedKey == show.ToKey()), CancellationToken))
            .Returns(
                async (StopDownloadTaskCommand command, CancellationToken ct) =>
                {
                    if (!initiallyEmpty)
                        original.DownloadStatus = DownloadStatus.Completed;
                    db.DownloadTaskTvShowEpisodeFile.Add(added);
                    await db.SaveChangesAsync(ct);
                    var scheduler = Mock.Mock<IDownloadTaskScheduler>();
                    scheduler.Setup(x => x.IsDownloading(added.ToKey(), ct)).ReturnsAsync(true);
                    if (!initiallyEmpty)
                    {
                        scheduler
                            .Setup(x => x.IsDownloading(original.ToKey(), ct))
                            .ReturnsAsync(false)
                            .Verifiable(Times.Once());
                        Mock.Mock<IMoveDownloadFileScheduler>()
                            .Setup(x => x.IsDownloadFileMoving(original.ToKey(), ct))
                            .ReturnsAsync(false)
                            .Verifiable(Times.Once());
                    }
                    var stop = Mock.Create<StopDownloadTaskCommandHandler>();
                    return await stop.ExecuteAsync(command, ct);
                }
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), CancellationToken))
            .Returns(
                async (DeleteDownloadTasksByKeyCommand command, CancellationToken ct) =>
                {
                    return await new DeleteDownloadTasksByKeyCommandHandler(
                        db,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct);
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { original.ToKey() })),
                    It.IsAny<IReadOnlyCollection<DownloadTaskKey>>(),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(initiallyEmpty ? Times.Never() : Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [show.Id] },
            AddFileServices
        );

        // Assert
        response.Response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        var remaining = await db.DownloadTaskTvShow.AsNoTracking().IncludeAll().SingleAsync(CancellationToken);
        remaining.Id.ShouldBe(show.Id);
        var child = remaining.Children.Single().Children.Single().Children.Single();
        (child.Id, child.DownloadStatus).ShouldBe((addedId, DownloadStatus.Queued));
        Mock.Mock<IFile>().Verify(x => x.Delete(It.IsAny<string>()), Times.Never());
        Mock.Mock<IDownloadTaskScheduler>()
            .Verify(x => x.IsDownloading(added.ToKey(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IDownloadTaskScheduler>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        executor.Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldProtectSavedAndActivePathsWithoutBlockingOtherDeletes(bool shared, bool active)
    {
        // Arrange
        await SetupDatabase(45219, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var target = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        target.DownloadStatus = DownloadStatus.Paused;
        target.DataReceived = 3;
        target.DirectoryMeta.DownloadRootPath = Mock
            .Container.Resolve<IPathProvider>()
            .DefaultDownloadsDestinationFolder;
        target.DirectDownloadSnapshot = null;
        var partial = Path.GetFullPath(target.DownloadFilePath);
        var owner = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        owner.DirectoryMeta.DownloadRootPath = @"D:\" + new string('a', 247);
        owner.DirectoryMeta.DestinationRootPath = owner.DirectoryMeta.DownloadRootPath;
        owner.DirectDownloadSnapshot = new DirectDownloadSnapshot
        {
            FileName = shared
                ? Path.Combine(target.DownloadDirectory, ".", Path.GetFileName(partial.RemoveReapTempSuffix()))
                : partial + ".other",
            DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
            TotalFileSize = 10,
            SaveProgress = 30,
            Status = 1,
            Urls = [],
            IsSupportDownloadInRange = true,
            Chunks = [],
        };
        db.Entry(owner).State = EntityState.Modified;
        db.Entry(target).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        Should.Throw<PathTooLongException>(() => owner.GetDownloadFilePath());
        using var writer = active ? Mock.Container.Resolve<DownloadOutputPaths>().TryReservePartial(partial) : null;
        if (active)
            writer.ShouldNotBeNull();
        var protectedPath = shared || active;
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(partial)).Returns(true).Verifiable(protectedPath ? Times.Never() : Times.Once());
        file.Setup(x => x.Delete(partial)).Verifiable(protectedPath ? Times.Never() : Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.Is<StopDownloadTaskCommand>(c => c.ResolvedKey == show.ToKey()), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTasksByKeyCommand>(c =>
                        c.Keys.SequenceEqual(new[] { show.ToKey(), target.ToKey() })
                        && c.PruneOnlyParentIds != null
                        && c.PruneOnlyParentIds.SetEquals(new[] { show.Id })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.NotifyFileTransferProgress(target.ToKey()))
            .Verifiable(protectedPath ? Times.Never() : Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [show.Id] },
            AddFileServices
        );

        // Assert
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await db.GetDownloadStatusAsync(target.ToKey())).ShouldBe(
            protectedPath ? DownloadStatus.Paused : DownloadStatus.Stopped
        );
        file.Verify();
        file.VerifyNoOtherCalls();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldDeleteInterruptedMovePartial_WhenParentDeletedWhileEpisodeMoveIsPaused(bool autoMovePaused)
    {
        // Stop skips idle children of a parent. The endpoint must clean both sides of the move.
        await SetupDatabase(45221, config =>
        {
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var target = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        target.DownloadStatus = autoMovePaused ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused;
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = paths.DefaultTvShowsDestinationFolder;
        target.DataReceived = target.DataTotal = 4;
        target.FileDataTransferred = target.CurrentFileTransferBytesOffset = 2;
        target.DirectDownloadSnapshot = null;
        db.Entry(target).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var partial = Path.GetFullPath(target.DownloadFilePath);
        var stage = Path.GetFullPath(Path.Combine(target.DestinationDirectory, $".{target.Id:N}.reaptemp"));
        var firstCopy = Path.GetFullPath(Path.Combine(target.DestinationDirectory, $".{target.Id:N}.new.reaptemp"));
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(firstCopy)).Returns(false).Verifiable(Times.Once());
        file.Setup(x => x.Exists(partial)).Returns(true).Verifiable(Times.Once());
        file.Setup(x => x.Delete(partial)).Verifiable(Times.Once());
        file.Setup(x => x.Exists(stage)).Returns(true).Verifiable(Times.Once());
        file.Setup(x => x.Delete(stage)).Verifiable(Times.Once());
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.Is<StopDownloadTaskCommand>(c => c.ResolvedKey == show.ToKey()), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTasksByKeyCommand>(c =>
                        c.Keys.SequenceEqual(new[] { show.ToKey(), target.ToKey() })
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.NotifyFileTransferProgress(target.ToKey()))
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [show.Id] },
            AddFileServices
        );

        // Assert
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var saved = await db.DownloadTaskTvShowEpisodeFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((target.ToKey(), DownloadStatus.Stopped, 0L, 0L, 0L));
        file.Verify();
        file.VerifyNoOtherCalls();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
    }

    [Test]
    public async Task ShouldReturnSuccessWithoutDispatchingDelete_WhenResolvedKeysAreMissing()
    {
        // Arrange
        await SetupDatabase(45212);

        var dbContext = IDbContext;
        var movieCountBefore = await dbContext.DownloadTaskMovie.CountAsync(CancellationToken);
        var movieFileCountBefore = await dbContext.DownloadTaskMovieFile.CountAsync(CancellationToken);
        var tvShowCountBefore = await dbContext.DownloadTaskTvShow.CountAsync(CancellationToken);
        var tvShowEpisodeFileCountBefore = await dbContext.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken);

        var missingId = Guid.NewGuid();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadDeletionProcessed(
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { missingId })),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.Count == 0),
                    It.Is<ResultBase>(r => r.IsSuccess)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [missingId] },
            AddFileServices
        );
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<StopDownloadTaskCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(movieCountBefore);
        (await dbContext.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(movieFileCountBefore);
        (await dbContext.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(tvShowCountBefore);
        (await dbContext.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(
            tvShowEpisodeFileCountBefore
        );
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldKeepBothPhotosAndRows_WhenMultiSelectionCleanupFails()
    {
        // Arrange
        await SetupDatabase(45222, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var folder = await db.DownloadTaskPhotoFolders.SingleAsync(CancellationToken);
        var photos = await db
            .DownloadTaskPhotoImageFiles.AsTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        photos.Count.ShouldBe(2);
        foreach (var photo in photos)
        {
            photo.DownloadStatus = DownloadStatus.Paused;
            photo.DataReceived = 7;
        }
        await db.SaveChangesAsync(CancellationToken);
        var keys = photos.Select(x => x.ToKey()).ToList();
        var failure = Result.Fail("Photo partial cleanup failed");
        var executor = Mock.Mock<ICommandExecutor>();
        foreach (var key in keys)
        {
            executor
                .Setup(x => x.Send(new PauseDownloadTaskCommand(key.Id), CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        executor
            .Setup(x =>
                x.Send(
                    It.Is<DeleteDownloadTaskFilesCommand>(c => c.Keys.Count == 2 && c.Keys.ToHashSet().SetEquals(keys)),
                    CancellationToken
                )
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());
        var request = new DeleteDownloadTaskEndpointRequest { DownloadTaskIds = [photos[1].Id, photos[0].Id] };
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.DownloadDeletionProcessed(
                    request.DownloadTaskIds,
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(resolved =>
                        resolved.Count == 2 && resolved.ToHashSet().SetEquals(keys)
                    ),
                    failure
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request, AddFileServices);

        // Assert
        result.Response.ShouldNotBeNull();
        result.Response.IsSuccess.ShouldBeFalse();
        result.Response.Errors.Single().Message.ShouldBe(failure.Errors.Single().Message);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify();
        using var after = IDbContext;
        (await after.DownloadTaskPhotoFolders.SingleAsync(CancellationToken)).ToKey().ShouldBe(folder.ToKey());
        var retained = await after
            .DownloadTaskPhotoImageFiles.AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        retained.Count.ShouldBe(2);
        retained.Select(x => x.ToKey()).ShouldBe(keys);
        retained.ShouldAllBe(x =>
            x.ParentId == folder.Id && x.DownloadStatus == DownloadStatus.Paused && x.DataReceived == 7
        );
    }
}
