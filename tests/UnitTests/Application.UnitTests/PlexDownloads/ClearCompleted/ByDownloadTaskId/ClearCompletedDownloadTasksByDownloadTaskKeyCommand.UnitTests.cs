namespace Reaparr.Application.UnitTests;

public class ClearCompletedDownloadTasksByDownloadTaskKeyCommandUnitTests
    : BaseCommandUnitTest<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>
{
    private Mock<IDownloadTaskUpdateDispatcher> SetupDeletion(IReadOnlyCollection<DownloadTaskKey> expected)
    {
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(k => k.Id).SequenceEqual(expected.OrderBy(k => k.Id))
                    ),
                    It.IsAny<IReadOnlyCollection<DownloadTaskKey>>(),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        return dispatcher;
    }

    [Test]
    public async Task ShouldReturnSuccessWithZeroCount_WhenNoneOfTheKeysAreCompleted()
    {
        // Arrange
        await SetupDatabase(55001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 5;
        });
        using var db = IDbContext;
        var before = await db.DownloadTaskMovie.ProjectToKey().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        before.Count.ShouldBe(5);
        var missing = before[0] with { Id = Guid.Parse("43b137e9-323d-47a8-8bb1-0821be863655") };
        (await db.GetDownloadTaskKeyAsync(missing.Id, CancellationToken)).ShouldBeNull();

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([missing])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(0);
        (await db.DownloadTaskMovie.ProjectToKey().OrderBy(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(before);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRemoveCompletedMoviesAndNotifyExactKeys()
    {
        // Arrange
        await SetupDatabase(55002, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 5;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .ToListAsync(CancellationToken);

        downloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        var taskKeys = await dbContext.DownloadTaskMovie.ProjectToKey().ToListAsync(CancellationToken);
        taskKeys.Count.ShouldBe(5);
        var dispatcher = SetupDeletion(taskKeys.ToArray());

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(taskKeys)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(5);
        (await dbContext.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreserveActiveDownloadsWithoutNotifying_WhenTasksAreNotCompleted()
    {
        // Arrange
        await SetupDatabase(55003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 5;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .ToListAsync(CancellationToken);

        downloadTasks.SetDownloadStatus(DownloadStatus.Downloading);
        await dbContext.SaveChangesAsync(CancellationToken);

        var taskKeys = downloadTasks.Select(x => x.ToKey()).ToList();
        taskKeys.Count.ShouldBe(5);
        var files = downloadTasks.SelectMany(x => x.Children).OrderBy(x => x.Id).ToList();
        files.Count.ShouldBe(5);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(taskKeys)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(0);
        using var after = IDbContext;
        (await after.DownloadTaskMovie.OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.ToKey(), x.DownloadStatus))
            .ShouldBe(downloadTasks.OrderBy(x => x.Id).Select(x => (x.ToKey(), DownloadStatus.Downloading)));
        (await after.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus))
            .ShouldBe(files.Select(x => (x.ToKey(), x.ParentId, DownloadStatus.Downloading)));
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRemoveOnlySelectedMovies_WhenPartialKeyListIsGiven()
    {
        // Arrange — 10 tasks all Completed; only 3 keys passed to the command.
        await SetupDatabase(55004, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 10;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .ToListAsync(CancellationToken);

        downloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        var toDeleteKeys = downloadTasks.OrderBy(x => x.Id).Take(3).Select(x => x.ToKey()).ToList();
        var dispatcher = SetupDeletion(toDeleteKeys.ToArray());

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(toDeleteKeys)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(3);
        var retained = downloadTasks.Where(x => !toDeleteKeys.Contains(x.ToKey())).ToList();
        (await dbContext.DownloadTaskMovie.Select(x => x.Id).Order().ToListAsync(CancellationToken)).ShouldBe(
            retained.Select(x => x.Id).Order()
        );
        (await dbContext.DownloadTaskMovieFile.Select(x => x.Id).Order().ToListAsync(CancellationToken)).ShouldBe(
            retained.SelectMany(x => x.Children).Select(x => x.Id).Order()
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRemoveOnlyCompletedFile_WhenAncestorsAreStale()
    {
        // Arrange
        await SetupDatabase(55005, config =>
        {
            config.IncludeMultiPartEpisodes = true;
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var tvShowTasks = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .ToListAsync(CancellationToken);

        tvShowTasks.SetDownloadStatus(DownloadStatus.Completed);
        var show = tvShowTasks.Single();
        var episode = show.Children.Single().Children.Single();
        var completed = episode.Children.First();
        var pending = episode.Children.Last();
        pending.DownloadStatus = DownloadStatus.Queued;
        await dbContext.SaveChangesAsync(CancellationToken);
        var dispatcher = SetupDeletion([completed.ToKey()]);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([show.ToKey(), episode.ToKey(), completed.ToKey()])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(1);
        using var after = IDbContext;
        var survivor = await after.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        survivor.Id.ShouldBe(show.Id);
        survivor.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        survivor.Children.Single().DownloadStatus.ShouldBe(DownloadStatus.Queued);
        survivor.Children.Single().Children.Single().DownloadStatus.ShouldBe(DownloadStatus.Queued);
        var file = survivor.Children.Single().Children.Single().Children.Single();
        (file.Id, file.ParentId, file.DownloadStatus).ShouldBe((pending.Id, episode.Id, DownloadStatus.Queued));
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPruneCompletedPhotoBranchButKeepMovingSibling_WhenClearingStaleRoot(bool selectNested)
    {
        // Arrange
        await SetupDatabase(55009, config => config.PlexPhotoLibraryCount = 1);
        var db = IDbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var root = FakeData.GetDownloadTaskPhotoFolder(new Seed(55010)).Generate();
        var nested = FakeData.GetDownloadTaskPhotoFolder(new Seed(55011)).Generate();
        nested.ParentId = root.Id;
        nested.Parent = root;
        nested.Title = nested.RelativePath = "Trips";
        nested.FullTitle = $"{root.FullTitle}/Trips";
        root.Children.Add(nested);
        new List<DownloadTaskPhotoFolder> { root }.SetRelationshipIds(library.PlexServerId, library.Id);
        var moving = root.Files.Single();
        var completed = nested.Files.Single();
        completed.DirectoryMeta.PhotoFolder = nested.RelativePath;
        root.DownloadStatus = nested.DownloadStatus = completed.DownloadStatus = DownloadStatus.Completed;
        moving.DownloadStatus = DownloadStatus.Moving;
        moving.FileDataTransferred = moving.CurrentFileTransferBytesOffset = 64;
        db.DownloadTaskPhotoFolders.Add(root);
        await db.SaveChangesAsync(CancellationToken);
        db.ClearChangeTracker();
        var selection = new List<DownloadTaskKey> { root.ToKey() };
        if (selectNested)
            selection.Add(nested.ToKey());
        var dispatcher = SetupDeletion(selectNested ? [nested.ToKey()] : [nested.ToKey(), completed.ToKey()]);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(selection)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(selectNested ? 1 : 0);
        var folder = await db.DownloadTaskPhotoFolders.SingleAsync(CancellationToken);
        folder.ToKey().ShouldBe(root.ToKey());
        folder.ParentId.ShouldBeNull();
        folder.DownloadStatus.ShouldBe(DownloadStatus.Moving);
        var file = await db.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        (
            file.ToKey(),
            file.ParentId,
            file.DownloadStatus,
            file.FileDataTransferred,
            file.CurrentFileTransferBytesOffset
        ).ShouldBe((moving.ToKey(), root.Id, DownloadStatus.Moving, 64L, 64L));
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldKeepCompletedSiblingAndItsLog_WhenOnlyOneNestedFolderIsSelected()
    {
        await SetupDatabase(55012, config => config.PlexPhotoLibraryCount = 1);
        using var db = IDbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var root = FakeData.GetDownloadTaskPhotoFolder(new Seed(55013)).Generate();
        root.Files.Clear();
        root.DownloadStatus = DownloadStatus.Completed;
        var folders = FakeData.GetDownloadTaskPhotoFolder(new Seed(55014)).Generate(2);
        for (var index = 0; index < folders.Count; index++)
        {
            var folder = folders[index];
            folder.Parent = root;
            folder.ParentId = root.Id;
            folder.Title = folder.RelativePath = index == 0 ? "Trips" : "Family";
            folder.Files.Single().DirectoryMeta.PhotoFolder = folder.RelativePath;
            folder.DownloadStatus = folder.Files.Single().DownloadStatus = DownloadStatus.Completed;
            root.Children.Add(folder);
        }
        new[] { root }.SetRelationshipIds(library.PlexServerId, library.Id);
        db.DownloadTaskPhotoFolders.Add(root);
        await db.SaveChangesAsync(CancellationToken);
        foreach (var folder in folders)
            await db.CreateDownloadClientLog(
                folder.Files.Single().ToKey(),
                NotificationLevel.Information,
                DownloadStatus.Completed,
                folder.Title
            );
        var sibling = folders[1];
        var file = sibling.Files.Single();
        var log = await db.DownloadTaskPhotoImageFileLogs.SingleAsync(
            x => x.DownloadTaskFileId == file.Id,
            CancellationToken
        );
        var dispatcher = SetupDeletion([folders[0].ToKey()]);

        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([folders[0].ToKey()])
        );

        (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, 1));
        using var after = IDbContext;
        var retained = await after.DownloadTaskPhotoFolders.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        retained
            .Select(x => (x.ToKey(), x.ParentId, x.DownloadStatus))
            .ShouldBe(
                new[] { root, sibling }
                    .OrderBy(x => x.Id)
                    .Select(x => (x.ToKey(), x.ParentId, DownloadStatus.Completed))
            );
        var remainingFile = await after.DownloadTaskPhotoImageFiles.SingleAsync(CancellationToken);
        (remainingFile.ToKey(), remainingFile.ParentId, remainingFile.DownloadStatus).ShouldBe(
            (file.ToKey(), sibling.Id, DownloadStatus.Completed)
        );
        var remainingLog = await after.DownloadTaskPhotoImageFileLogs.SingleAsync(CancellationToken);
        (remainingLog.Id, remainingLog.DownloadTaskFileId, remainingLog.Message).ShouldBe(
            (log.Id, file.Id, sibling.Title)
        );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldClearCompletedKeysAcrossTaskTypesInOneBatch()
    {
        // Arrange
        await SetupDatabase(55008, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieTask = await dbContext.DownloadTaskMovie.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        var tvShowTask = await dbContext.DownloadTaskTvShow.AsTracking().IncludeAll().SingleAsync(CancellationToken);

        movieTask.SetDownloadStatus(DownloadStatus.Completed);
        tvShowTask.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        var taskKeys = new List<DownloadTaskKey>
        {
            await dbContext.DownloadTaskMovie.ProjectToKey().SingleAsync(CancellationToken),
            await dbContext.DownloadTaskTvShow.ProjectToKey().SingleAsync(CancellationToken),
        };
        var dispatcher = SetupDeletion(taskKeys.ToArray());

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(taskKeys)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(2);
        result.Errors.ShouldBeEmpty();
        (await dbContext.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShowEpisodeFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldOnlyCountAndDeleteFullyMatchedCompletedKeys_WhenSameIdIsProvidedWithWrongType()
    {
        // Arrange
        await SetupDatabase(55006, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieTask = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .SingleAsync(CancellationToken);
        movieTask.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        var actualKey = await dbContext.DownloadTaskMovie.ProjectToKey().SingleAsync(CancellationToken);
        var mismatchedKey = actualKey with { Type = DownloadTaskType.TvShow };
        var dispatcher = SetupDeletion([actualKey]);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([actualKey, mismatchedKey])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(1);
        (await dbContext.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldDeduplicateAndDeleteOnlyFullyMatchedCompletedKeys_WhenServerOrLibraryDoNotMatch()
    {
        // Arrange
        await SetupDatabase(55007, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var movieTask = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .SingleAsync(CancellationToken);
        movieTask.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);

        var actualKey = await dbContext.DownloadTaskMovie.ProjectToKey().SingleAsync(CancellationToken);
        var wrongServerKey = actualKey with { PlexServerId = actualKey.PlexServerId + 1 };
        var wrongLibraryKey = actualKey with { PlexLibraryId = actualKey.PlexLibraryId + 1 };
        var mismatch = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([wrongServerKey, wrongLibraryKey])
        );
        mismatch.IsSuccess.ShouldBeTrue();
        mismatch.Errors.ShouldBeEmpty();
        mismatch.Value.ShouldBe(0);
        (await dbContext.DownloadTaskMovie.ProjectToKey().SingleAsync(CancellationToken)).ShouldBe(actualKey);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        var dispatcher = SetupDeletion([actualKey]);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand([
                actualKey,
                wrongServerKey,
                wrongLibraryKey,
                actualKey,
            ])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(1);
        (await dbContext.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }
}
