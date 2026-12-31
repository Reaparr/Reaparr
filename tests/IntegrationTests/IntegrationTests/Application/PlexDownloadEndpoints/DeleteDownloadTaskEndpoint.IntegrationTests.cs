namespace Reaparr.IntegrationTests;

public class DeleteDownloadTaskEndpointIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldKeepOriginalMovie_WhenRemovingRepeatAfterClearingHistory(bool started, bool stopFirst)
    {
        using var container = await CreateContainer(231162, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexAccountCount = 1;
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieCount = 1;
                options.DownloadFileSizeInMb = 1;
            };
            config.HttpClientOptions = (handler, _) => handler.SetupIdentityRequest(new Seed(231162));
        });
        using var db = container.DbContext;
        var movie = await db.PlexMovies.SingleAsync(CancellationToken);
        await db.PlexServers.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        using var client = container.GetApiClient();
        await client.SignIn();
        var selection = new DownloadMediaDTO
        {
            MediaIds = [movie.Id],
            Qualities = [],
            PlexServerId = movie.PlexServerId,
            PlexLibraryId = movie.PlexLibraryId,
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            KeepCompletedInDownloadFolder = true,
        };
        static async Task<DownloadTaskMovieFile> QueueAsync(
            IReaparrDbContext db,
            HttpClient client,
            DownloadMediaDTO selection
        )
        {
            var created = await client.POSTAsync<
                CreateDownloadTasksEndpoint,
                CreateDownloadTasksEndpointRequest,
                ResultDTO<DownloadTaskCreationReportDTO>
            >(new CreateDownloadTasksEndpointRequest { Request = new CreateDownloadTasksRequest([selection]) });
            created.Response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (created.Result.IsSuccess, created.Result.Errors.Count).ShouldBe((true, 0));
            created.Result.Value.ShouldNotBeNull().Movies.ShouldBe(1);
            var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
            (file.DownloadStatus, file.DataReceived, file.DirectoryMeta.KeepCompletedInDownloadFolder).ShouldBe(
                (DownloadStatus.Queued, 0L, true)
            );
            return file;
        }

        var original = await QueueAsync(db, client, selection);
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(original.DownloadDirectory);
        var plain = original.DownloadFilePath.RemoveReapTempSuffix();
        var unrelated = Path.Combine(original.DownloadDirectory, "another.mkv");
        var content = new byte[original.DataTotal];
        content[0] = 37;
        content[^1] = 71;
        await fs.File.WriteAllBytesAsync(plain, content, CancellationToken);
        await fs.File.WriteAllBytesAsync(unrelated, [13], CancellationToken);
        await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
            p =>
                p.SetProperty(x => x.DownloadStatus, DownloadStatus.Completed)
                    .SetProperty(x => x.DataReceived, x => x.DataTotal),
            CancellationToken
        );
        await db.DownloadTaskMovie.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Completed),
            CancellationToken
        );
        using var cleared = await client.DeleteAsync(
            $"{ApiRoutes.DownloadController}/clear/{movie.PlexServerId}",
            CancellationToken
        );
        cleared.StatusCode.ShouldBe(HttpStatusCode.OK);
        var report = await cleared.Deserialize<CountResponseDTO>();
        (report.IsSuccess, report.Errors.Count, report.Value?.Count).ShouldBe((true, 0, (int?)1));
        (await db.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
        var repeat = await QueueAsync(db, client, selection);
        repeat.Id.ShouldNotBe(original.Id);
        repeat.ParentId.ShouldNotBe(original.ParentId);
        repeat.DownloadFilePath.ShouldBe(original.DownloadFilePath);
        if (started)
        {
            await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
                p => p.SetProperty(x => x.DownloadStatus, DownloadStatus.Paused).SetProperty(x => x.DataReceived, 2L),
                CancellationToken
            );
            await fs.File.WriteAllBytesAsync(repeat.DownloadFilePath, [1, 2], CancellationToken);
        }
        if (stopFirst)
        {
            using var stopped = await client.PutAsync(
                $"{ApiRoutes.DownloadController}/stop/{repeat.Id}",
                null,
                CancellationToken
            );
            stopped.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await db.GetDownloadStatusAsync(repeat.ToKey())).ShouldBe(DownloadStatus.Stopped);
            fs.File.Exists(repeat.DownloadFilePath).ShouldBeFalse();
            (await fs.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
        }

        var removed = await DeleteAsync(client, [repeat.ParentId]);

        (removed.IsSuccess, removed.Errors.Count).ShouldBe((true, 0));
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (await after.DownloadTaskMovieFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        fs.File.Exists(repeat.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(unrelated, CancellationToken)).ShouldBe(new byte[] { 13 });
    }

    [Test]
    [Arguments(DownloadTaskType.TvShow, DownloadStatus.Paused)]
    [Arguments(DownloadTaskType.Season, DownloadStatus.AutoPaused)]
    [Arguments(DownloadTaskType.MusicArtist, DownloadStatus.AutoPaused)]
    [Arguments(DownloadTaskType.MusicAlbum, DownloadStatus.Paused)]
    [Arguments(DownloadTaskType.TvShow, DownloadStatus.MovePaused)]
    [Arguments(DownloadTaskType.MusicAlbum, DownloadStatus.AutoMovePaused)]
    [Arguments(DownloadTaskType.TvShow, DownloadStatus.Paused, true)]
    [Arguments(DownloadTaskType.TvShow, DownloadStatus.MovePaused, false, true)]
    [Arguments(DownloadTaskType.MusicAlbum, DownloadStatus.AutoMovePaused, false, true)]
    [Arguments(DownloadTaskType.Season, DownloadStatus.MoveError, false, true)]
    [Arguments(DownloadTaskType.TvShow, DownloadStatus.StorageError)]
    [Arguments(DownloadTaskType.Season, DownloadStatus.Queued)]
    [Arguments(DownloadTaskType.MusicArtist, DownloadStatus.ServerUnreachable)]
    [Arguments(DownloadTaskType.MusicAlbum, DownloadStatus.DownloadFinished)]
    public async Task ShouldRemoveOnlyOwnedPartial_WhenDeletingParentWithIdleChildren(
        DownloadTaskType type,
        DownloadStatus status,
        bool legacy = false,
        bool firstCopy = false
    )
    {
        // Arrange
        var legacyFile = new Mock<IFile>();
        using var container = await CreateContainer(45215, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexTvShowLibraryCount = 1;
                options.PlexMusicLibraryCount = 1;
                options.TvShowDownloadTasksCount = 2;
                options.TvShowSeasonDownloadTasksCount = 1;
                options.TvShowEpisodeDownloadTasksCount = 3;
                options.MusicArtistDownloadTasksCount = 2;
                options.MusicAlbumDownloadTasksCount = 1;
                options.MusicTrackDownloadTasksCount = 3;
                options.MusicTrackFileDownloadTasksCount = 1;
            };
            if (legacy)
                config.OverrideServices = builder => builder.RegisterInstance(legacyFile.Object).As<IFile>();
        });
        using var db = container.DbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        var music = type is DownloadTaskType.MusicArtist or DownloadTaskType.MusicAlbum;
        var roots = music
            ? await db.DownloadTaskMusicArtists.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)
            : await db.DownloadTaskTvShow.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var rootType = music ? DownloadTaskType.MusicArtist : DownloadTaskType.TvShow;
        var target = (await db.GetDownloadTaskAsync(roots[0], rootType, true, CancellationToken)).ShouldNotBeNull();
        var sibling = (await db.GetDownloadTaskAsync(roots[1], rootType, true, CancellationToken)).ShouldNotBeNull();
        var files = await db.GetDownloadTaskFilesAsync(target.GetDownloadableChildTaskKeys(), CancellationToken);
        var outside = (await db.GetDownloadTaskFilesAsync(sibling.GetDownloadableChildTaskKeys(), CancellationToken))[
            0
        ];
        var partial = files[0];
        var completed = files[1];
        var shared = files[2];
        var fs = container.Resolve<IFileSystem>();
        var index = 0;
        foreach (var item in files.Append(outside))
        {
            item.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
            item.DirectoryMeta.DestinationRootPath = Path.Combine(item.DirectoryMeta.DownloadRootPath, "final");
            item.DirectoryMeta.TvShowFolder = item.DirectoryMeta.MusicArtistFolder = "parent";
            item.DirectoryMeta.SeasonFolder = item.DirectoryMeta.MusicAlbumFolder = "child";
            item.FileName =
                item == outside ? shared.FileName : $"{(legacy ? new string('あ', 90) : "part")}-{++index}.bin";
            item.DownloadStatus = item == completed ? DownloadStatus.Completed : status;
            item.DataReceived = 3;
            if (item.DownloadStatus is DownloadStatus.DownloadFinished or DownloadStatus.Completed)
                item.DataTotal = item.DataReceived;
            item.DirectDownloadSnapshot = null;
            db.Entry(item).State = EntityState.Modified;
            fs.Directory.CreateDirectory(item.DownloadDirectory);
            fs.Directory.CreateDirectory(item.DestinationDirectory);
        }
        await db.SaveChangesAsync(CancellationToken);
        outside.DownloadFilePath.ShouldBe(shared.DownloadFilePath);
        var plain = partial.DownloadFilePath.RemoveReapTempSuffix();
        var partialPath = Path.Combine(partial.DownloadDirectory, partial.FileName + ".reaptemp");
        var sharedPath = Path.Combine(shared.DownloadDirectory, shared.FileName + ".reaptemp");
        (partialPath != partial.DownloadFilePath).ShouldBe(legacy);
        (sharedPath != shared.DownloadFilePath).ShouldBe(legacy);
        byte[] bytes = [1, 4, 7];
        var virtualFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (legacy)
        {
            virtualFiles[partialPath] = bytes;
            virtualFiles[sharedPath] = bytes;
            legacyFile
                .Setup(x => x.Exists(It.IsAny<string>()))
                .Returns((string path) => virtualFiles.ContainsKey(path) || fs.File.Exists(path));
            legacyFile
                .Setup(x => x.Delete(It.IsAny<string>()))
                .Callback(
                    (string path) =>
                    {
                        if (!virtualFiles.Remove(path))
                            fs.File.Delete(path);
                    }
                );
        }
        var pathsToWrite = new List<string>
        {
            plain,
            completed.DestinationFilePath,
            completed.DownloadFilePath,
            shared.DownloadFilePath,
        };
        if (!legacy)
            pathsToWrite.Add(partialPath);
        var moving = status is DownloadStatus.MovePaused or DownloadStatus.AutoMovePaused or DownloadStatus.MoveError;
        var suffix = firstCopy ? ".new.reaptemp" : ".reaptemp";
        var stage = Path.Combine(partial.DestinationDirectory, $".{partial.Id:N}{suffix}");
        var sharedStage = Path.Combine(shared.DestinationDirectory, $".{shared.Id:N}{suffix}");
        var outsideStage = Path.Combine(outside.DestinationDirectory, $".{outside.Id:N}{suffix}");
        if (moving)
            pathsToWrite.AddRange([stage, sharedStage, outsideStage, partial.DestinationFilePath]);
        foreach (var path in pathsToWrite)
            await fs.File.WriteAllBytesAsync(path, bytes, CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        var parent = type == rootType ? target : target.Children.Single();

        // Act
        var result = await DeleteAsync(
            client,
            [parent.Id, partial.ToParentKey()!.Id, partial.Id, shared.Id, parent.Id]
        );

        // Assert
        result.StatusCode.ShouldBe(200);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        if (legacy)
        {
            virtualFiles.Keys.ShouldBe([sharedPath]);
            virtualFiles[sharedPath].ShouldBe(bytes);
            legacyFile.Verify(x => x.Delete(partialPath), Times.Once());
            legacyFile.Verify(x => x.Delete(sharedPath), Times.Never());
        }
        else
            fs.File.Exists(partialPath).ShouldBeFalse();
        if (moving)
        {
            fs.File.Exists(stage).ShouldBeFalse();
            fs.File.Exists(sharedStage).ShouldBeFalse();
            (await fs.File.ReadAllBytesAsync(outsideStage, CancellationToken)).ShouldBe(bytes);
            (await fs.File.ReadAllBytesAsync(partial.DestinationFilePath, CancellationToken)).ShouldBe(bytes);
        }
        foreach (
            var path in new[]
            {
                plain,
                completed.DestinationFilePath,
                completed.DownloadFilePath,
                shared.DownloadFilePath,
            }
        )
            (await fs.File.ReadAllBytesAsync(path, CancellationToken)).ShouldBe(bytes);
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (
            await after.GetDownloadTaskKeysAsync(files.Select(x => x.Id).Append(parent.Id).ToList(), CancellationToken)
        ).ShouldBeEmpty();
        var retained = (await after.GetDownloadTaskFileAsync(outside.ToKey(), CancellationToken)).ShouldNotBeNull();
        (retained.ToKey(), retained.DownloadStatus, retained.DataReceived).ShouldBe((outside.ToKey(), status, 3L));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Arguments(false, DownloadStatus.StorageError)]
    [Arguments(true, DownloadStatus.Queued)]
    public async Task ShouldKeepRowsAndOnlyResetRemovedBytes_WhenParentDeleteFailsThenRetries(
        bool databaseFailure,
        DownloadStatus status = DownloadStatus.Paused
    )
    {
        // Arrange
        var file = new Mock<IFile>();
        using var container = await CreateContainer(45216, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexTvShowLibraryCount = 1;
                options.TvShowDownloadTasksCount = 1;
                options.TvShowSeasonDownloadTasksCount = 1;
                options.TvShowEpisodeDownloadTasksCount = 4;
            };
            config.OverrideServices = builder => builder.RegisterInstance(file.Object).As<IFile>();
        });
        using var db = container.DbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var files = await db.DownloadTaskTvShowEpisodeFile.AsTracking().ToListAsync(CancellationToken);
        var fs = container.Resolve<IFileSystem>();
        var attempted = new List<string>();
        byte[] bytes = [2, 5, 9];
        var shared = files.Take(2).ToList();
        foreach (var item in files)
        {
            item.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
            item.DownloadStatus = status;
            item.DataReceived = bytes.Length;
            item.Percentage = 30;
            item.FileName = shared.Contains(item) ? "shared.bin" : $"{item.Id}.bin";
            item.DirectDownloadSnapshot = new DirectDownloadSnapshot
            {
                FileName = item.DownloadFilePath.RemoveReapTempSuffix(),
                DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
                TotalFileSize = 10,
                SaveProgress = 30,
                Status = 1,
                Urls = [],
                IsSupportDownloadInRange = true,
                Chunks = [],
            };
            db.Entry(item).State = EntityState.Modified;
            fs.Directory.CreateDirectory(item.DownloadDirectory);
            var path = item.DownloadFilePath;
            await fs.File.WriteAllBytesAsync(path, bytes, CancellationToken);
            file.Setup(x => x.Exists(path)).Returns(() => fs.File.Exists(path));
            file.Setup(x => x.Delete(path))
                .Callback(() =>
                {
                    attempted.Add(path);
                    if (!databaseFailure && attempted.Count == 2)
                        throw new IOException("Partial is locked");
                    fs.File.Delete(path);
                });
        }
        await db.SaveChangesAsync(CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        if (databaseFailure)
            await ((DbContext)db).Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER FailSecondReset BEFORE UPDATE OF DataReceived ON DownloadTaskTvShowEpisodeFile "
                    + "WHEN NEW.DataReceived = 0 AND EXISTS (SELECT 1 FROM DownloadTaskTvShowEpisodeFile WHERE DataReceived = 0) "
                    + "BEGIN SELECT RAISE(ABORT, 'Reset rejected'); END;",
                CancellationToken
            );
        var failure = await DeleteAsync(client, [show.Id]);

        // Assert
        failure.StatusCode.ShouldBe(500);
        failure.IsSuccess.ShouldBeFalse();
        failure.Errors.Count.ShouldBe(1);
        attempted.Count.ShouldBe(databaseFailure ? 1 : 2);
        using var afterFailure = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (await afterFailure.DownloadTaskTvShow.SingleAsync(CancellationToken)).Id.ShouldBe(show.Id);
        var retained = await afterFailure.DownloadTaskTvShowEpisodeFile.AsNoTracking().ToListAsync(CancellationToken);
        var sharedPath = shared.Select(x => x.DownloadFilePath).Distinct().Single();
        attempted.ShouldNotContain(sharedPath);
        var sharedOwners = retained.Where(x => x.DownloadFilePath == sharedPath).ToList();
        sharedOwners.Count.ShouldBe(2);
        sharedOwners.ShouldAllBe(x => x.DownloadStatus == status && x.DataReceived == 3);
        (await fs.File.ReadAllBytesAsync(sharedPath, CancellationToken)).ShouldBe(bytes);
        var lost = retained.Single(x => x.DownloadFilePath == attempted[0]);
        var untouched = retained.Single(x => x.Id != lost.Id && x.DownloadFilePath != sharedPath);
        fs.File.Exists(attempted[0]).ShouldBeFalse();
        (lost.DownloadStatus, lost.DataReceived, lost.Percentage).ShouldBe((DownloadStatus.Stopped, 0L, 0m));
        lost.DirectDownloadSnapshot.ShouldBeNull();
        (untouched.DownloadStatus, untouched.DataReceived, untouched.Percentage).ShouldBe((status, 3L, 30m));
        untouched.DirectDownloadSnapshot.ShouldNotBeNull().SaveProgress.ShouldBe(30);
        (await fs.File.ReadAllBytesAsync(untouched.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        if (databaseFailure)
            await ((DbContext)db).Database.ExecuteSqlRawAsync("DROP TRIGGER FailSecondReset", CancellationToken);
        var retry = await DeleteAsync(client, [show.Id]);
        retry.StatusCode.ShouldBe(200);
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.ShouldBeEmpty();
        attempted.Count.ShouldBe(databaseFailure ? 2 : 3);
        attempted[^1].ShouldBe(untouched.DownloadFilePath);
        fs.File.Exists(untouched.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(sharedPath, CancellationToken)).ShouldBe(bytes);
        using var afterRetry = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (await afterRetry.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await afterRetry.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldRetryOnlyStaging_WhenParentDeleteLostSourceBeforeStageFailed()
    {
        var file = new Mock<IFile>();
        using var container = await CreateContainer(45222, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexTvShowLibraryCount = 1;
                options.TvShowDownloadTasksCount = 1;
                options.TvShowSeasonDownloadTasksCount = 1;
                options.TvShowEpisodeDownloadTasksCount = 1;
            };
            config.OverrideServices = builder => builder.RegisterInstance(file.Object).As<IFile>();
        });
        using var db = container.DbContext;
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var task = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        task.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DestinationRootPath = container.PathProvider.DefaultTvShowsDestinationFolder;
        task.DataReceived = task.DataTotal = 4;
        task.FileDataTransferred = task.CurrentFileTransferBytesOffset = 2;
        task.DownloadStatus = DownloadStatus.MovePaused;
        task.DirectDownloadSnapshot = null;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var fs = container.Resolve<IFileSystem>();
        var source = task.DownloadFilePath;
        var stage = Path.Combine(task.DestinationDirectory, $".{task.Id:N}.reaptemp");
        fs.Directory.CreateDirectory(task.DownloadDirectory);
        fs.Directory.CreateDirectory(task.DestinationDirectory);
        await fs.File.WriteAllBytesAsync(source, [1, 2, 3, 4], CancellationToken);
        await fs.File.WriteAllBytesAsync(stage, [1, 2], CancellationToken);
        await fs.File.WriteAllBytesAsync(task.DestinationFilePath, [9], CancellationToken);
        file.Setup(x => x.Exists(It.IsAny<string>())).Returns((string path) => fs.File.Exists(path));
        file.Setup(x => x.Delete(source)).Callback(() => fs.File.Delete(source));
        file.Setup(x => x.Delete(stage)).Throws(new IOException("Stage locked"));
        using var client = container.GetApiClient();
        await client.SignIn();

        var failed = await DeleteAsync(client, [show.Id]);

        failed.IsSuccess.ShouldBeFalse();
        failed.Errors.Count.ShouldBe(1);
        fs.File.Exists(source).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(new byte[] { 1, 2 });
        var retained = await db.DownloadTaskTvShowEpisodeFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            retained.ToKey(),
            retained.DownloadStatus,
            retained.DataReceived,
            retained.FileDataTransferred,
            retained.CurrentFileTransferBytesOffset
        ).ShouldBe((task.ToKey(), DownloadStatus.Stopped, 0L, 0L, 0L));
        file.Setup(x => x.Delete(stage)).Callback(() => fs.File.Delete(stage));
        await fs.File.WriteAllBytesAsync(source, [8], CancellationToken);
        var retry = await DeleteAsync(client, [show.Id]);
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.ShouldBeEmpty();
        fs.File.Exists(stage).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(new byte[] { 8 });
        (await fs.File.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(new byte[] { 9 });
        file.Verify(x => x.Delete(source), Times.Once());
        file.Verify(x => x.Delete(stage), Times.Exactly(2));
        (await db.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await db.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRetryRemovingLockedMoveSource_WhenParentDeletionAlreadyRemovedItsStage(
        bool cancelBeforeWrite
    )
    {
        // Arrange
        using var container = await CreateContainer(45217, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexTvShowLibraryCount = 1;
                options.TvShowDownloadTasksCount = 1;
                options.TvShowSeasonDownloadTasksCount = 1;
                options.TvShowEpisodeDownloadTasksCount = 1;
            };
            config.OverrideServices = RegisterMoveFile;
        });
        var file = Mock.Get(container.Resolve<FileWrapper>());
        using var db = container.DbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        var show = await db.DownloadTaskTvShow.SingleAsync(CancellationToken);
        var episode = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        episode.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
        episode.DirectoryMeta.DestinationRootPath = Path.Combine(episode.DirectoryMeta.DownloadRootPath, "final");
        episode.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        episode.DownloadStatus = cancelBeforeWrite ? DownloadStatus.DownloadFinished : DownloadStatus.MovePaused;
        episode.DataReceived = episode.DataTotal = 4;
        episode.FileDataTransferred = cancelBeforeWrite ? 0 : 2;
        episode.DirectDownloadSnapshot = null;
        db.Entry(episode).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var stage = Path.Combine(episode.DestinationDirectory, $".{episode.Id:N}.new.reaptemp");
        var source = episode.DownloadFilePath;
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(episode.DownloadDirectory);
        fs.Directory.CreateDirectory(episode.DestinationDirectory);
        byte[] bytes = [1, 2, 3, 4];
        await fs.File.WriteAllBytesAsync(source, bytes, CancellationToken);
        if (cancelBeforeWrite)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            Action cancel = cancellation.Cancel;
            file.Setup(x => x.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                .Returns(() =>
                {
                    var stream = fs.File.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                    cancel();
                    return stream;
                });
            var paused = await container
                .Resolve<ICommandExecutor>()
                .Send(new MoveDownloadFileFromFileTaskCommand(episode.ToKey()), cancellation.Token);
            (paused.IsCancelled, paused.Errors.Count).ShouldBe((true, 1));
            (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBeEmpty();
        }
        else
            await fs.File.WriteAllBytesAsync(stage, bytes[..2], CancellationToken);
        file.Setup(x => x.Delete(source)).Throws(new IOException("Source is locked"));
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var failure = await DeleteAsync(client, [show.Id]);

        // Assert
        (failure.StatusCode, failure.IsSuccess, failure.Errors.Count).ShouldBe((500, false, 1));
        fs.File.Exists(stage).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(bytes);
        var saved = await db.DownloadTaskTvShowEpisodeFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.Id, saved.DownloadStatus, saved.DataReceived).ShouldBe((episode.Id, DownloadStatus.MovePaused, 4L));
        if (cancelBeforeWrite)
        {
            saved.DirectoryMeta.MoveDestinationWasAbsent.ShouldBeTrue();
            saved.FileDataTransferred.ShouldBe(0);
            byte[] competing = [4, 3, 2, 1];
            var destination = episode.DestinationFilePath;
            await fs.File.WriteAllBytesAsync(destination, competing, CancellationToken);
            var resume = await container
                .Resolve<ICommandExecutor>()
                .Send(new MoveDownloadFileFromFileTaskCommand(episode.ToKey()), CancellationToken);
            (resume.IsFailed, resume.IsCancelled, resume.Errors.Count).ShouldBe((true, false, 1));
            (await db.GetDownloadStatusAsync(episode.ToKey())).ShouldBe(DownloadStatus.MoveError);
            (await fs.File.ReadAllBytesAsync(destination, CancellationToken)).ShouldBe(competing);
            (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(bytes);
            file.Verify(x => x.Open(destination, FileMode.Open, FileAccess.Read, FileShare.Read), Times.Once());
            file.Verify(x => x.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }
        file.Setup(x => x.Delete(source)).CallBase();
        var retry = await DeleteAsync(client, [show.Id]);
        (retry.StatusCode, retry.IsSuccess, retry.Errors.Count).ShouldBe((200, true, 0));
        fs.File.Exists(source).ShouldBeFalse();
        (await db.DownloadTaskTvShowEpisodeFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        file.Verify(x => x.Delete(stage), Times.Once());
        file.Verify(x => x.Delete(source), Times.Exactly(2));
    }

    [Test]
    public async Task ShouldRestartReplacement_WhenStageIsLostAfterFailedSourceRemoval()
    {
        // Arrange
        using var container = await CreateContainer(45218, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieDownloadTasksCount = 1;
            };
            config.OverrideServices = RegisterMoveFile;
        });
        var file = Mock.Get(container.Resolve<FileWrapper>());
        using var db = container.DbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        var movie = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        movie.DirectoryMeta.DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder;
        movie.DirectoryMeta.DestinationRootPath = Path.Combine(movie.DirectoryMeta.DownloadRootPath, "final");
        movie.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        movie.DownloadStatus = DownloadStatus.MovePaused;
        movie.DataReceived = movie.DataTotal = 4;
        movie.FileDataTransferred = 2;
        movie.CurrentFileTransferBytesOffset = 0;
        movie.DirectDownloadSnapshot = null;
        db.Entry(movie).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var source = movie.DownloadFilePath;
        var destination = movie.DestinationFilePath;
        var stage = Path.Combine(movie.DestinationDirectory, $".{movie.Id:N}.reaptemp");
        byte[] content = [1, 2, 3, 4];
        byte[] original = [4, 3, 2, 1];
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(movie.DownloadDirectory);
        fs.Directory.CreateDirectory(movie.DestinationDirectory);
        await fs.File.WriteAllBytesAsync(source, content, CancellationToken);
        await fs.File.WriteAllBytesAsync(destination, original, CancellationToken);
        await fs.File.WriteAllBytesAsync(stage, content[..2], CancellationToken);
        file.Setup(x => x.Delete(source)).Throws(new IOException("Source is locked"));
        using var client = container.GetApiClient();
        await client.SignIn();

        // Act
        var failure = await DeleteAsync(client, [movie.Id]);

        // Assert
        (failure.StatusCode, failure.IsSuccess, failure.Errors.Count).ShouldBe((500, false, 2));
        (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(content[..2]);
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(destination, CancellationToken)).ShouldBe(original);
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (saved.Id, saved.DownloadStatus, saved.FileDataTransferred).ShouldBe((movie.Id, DownloadStatus.MovePaused, 2L));
        // A lost replacement prefix must not turn the original destination into a completed move.
        fs.File.Delete(stage);
        file.Setup(x => x.Delete(source)).CallBase();
        var resume = await container
            .Resolve<ICommandExecutor>()
            .Send(new MoveDownloadFileFromFileTaskCommand(movie.ToKey()), CancellationToken);
        (resume.IsSuccess, resume.Errors.Count).ShouldBe((true, 0));
        resume.Value.ShouldBe(new MovedDownloadFile(destination, content.Length));
        (await db.GetDownloadStatusAsync(movie.ToKey())).ShouldBe(DownloadStatus.MoveFinished);
        (await fs.File.ReadAllBytesAsync(destination, CancellationToken)).ShouldBe(content);
        fs.File.Exists(stage).ShouldBeFalse();
        fs.File.Exists(source).ShouldBeFalse();
        file.Verify(x => x.Delete(stage), Times.Never());
        file.Verify(x => x.Delete(source), Times.Exactly(2));
        file.Verify(x => x.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read), Times.Once());
        file.Verify(x => x.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.Read), Times.Once());
        file.Verify(x => x.Move(stage, destination, true), Times.Once());
    }

    private static void RegisterMoveFile(ContainerBuilder builder) =>
        builder
            .Register(ctx => new Mock<FileWrapper>(ctx.Resolve<IFileSystem>()) { CallBase = true }.Object)
            .AsSelf()
            .As<IFile>()
            .SingleInstance();

    private async Task<BaseResultDTO> DeleteAsync(HttpClient client, Guid[] ids)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(ids),
        };
        using var response = await client.SendAsync(request, CancellationToken);
        return (await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken)).ShouldNotBeNull();
    }

    [Test]
    public async Task ShouldReturnZeroWithoutAnotherPatch_WhenReplayingCompletedSelection()
    {
        using var container = await CreateContainer(45216, config =>
        {
            config.DatabaseOptions = options => options.MovieDownloadTasksCount = 2;
        });
        using var db = container.DbContext;
        var movies = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        movies.SetDownloadStatus(DownloadStatus.Completed);
        await db.SaveChangesAsync(CancellationToken);
        var target = movies[0].Children.Single();
        var control = movies[1].Children.Single();
        foreach (var file in new[] { target, control })
            await db.CreateDownloadClientLog(
                file.ToKey(),
                NotificationLevel.Information,
                DownloadStatus.Completed,
                file.FileName
            );
        var log = await db.DownloadTaskMovieFileLogs.SingleAsync(
            x => x.DownloadTaskFileId == control.Id,
            CancellationToken
        );
        var fs = container.Resolve<IFileSystem>();
        fs.Directory.CreateDirectory(target.DestinationDirectory);
        byte[] content = [17, 29, 43];
        await fs.File.WriteAllBytesAsync(target.DestinationFilePath, content, CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        var dispatcher = container.Resolve<IDownloadTaskUpdateDispatcher>();
        var before = await dispatcher.GetSnapshotAsync(CancellationToken);
        var sequence = before.PatchSequenceByServer.GetValueOrDefault(target.PlexServerId);
        var ids = new[] { target.Id, Guid.Parse("223ac83e-2b72-4953-9e44-941fd79f4378"), target.Id };

        foreach (var expected in new[] { 1, 0 })
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/clear/tasks")
            {
                Content = JsonContent.Create(ids),
            };
            using var response = await client.SendAsync(request, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var result = await response.Deserialize<CountResponseDTO>();
            (result.IsSuccess, result.Errors.Count, result.Value.ShouldNotBeNull().Count).ShouldBe((true, 0, expected));
            var snapshot = await dispatcher.GetSnapshotAsync(CancellationToken);
            snapshot.PatchSequenceByServer[target.PlexServerId].ShouldBe(sequence + 1);
            snapshot.Downloads.Single().Downloads.Single().Id.ShouldBe(movies[1].Id);
        }

        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var retained = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (retained.ToKey(), retained.ParentId, retained.DownloadStatus).ShouldBe(
            (control.ToKey(), movies[1].Id, DownloadStatus.Completed)
        );
        var survivor = await after.DownloadTaskMovieFileLogs.SingleAsync(CancellationToken);
        (survivor.Id, survivor.DownloadTaskFileId, survivor.Message).ShouldBe((log.Id, control.Id, control.FileName));
        (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    [Arguments(DownloadStatus.Completed)]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.SourceUnavailable)]
    public async Task ShouldDeleteOnlySelectedDownloadAndKeepCompletedFile_WhenLibraryIsDisabled(DownloadStatus status)
    {
        // Arrange
        using var container = await CreateContainer(45214, config =>
        {
            config.DatabaseOptions = options =>
            {
                options.PlexServerCount = 1;
                options.PlexMovieLibraryCount = 1;
                options.MovieDownloadTasksCount = 2;
            };
        });
        var factory = container.Resolve<IReaparrDbContextFactory>();
        using var dbContext = await factory.CreateAsync();
        var movies = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        movies.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);
        var target = movies[0].Children.Single();
        var control = movies[1].Children.Single();
        target.ParentId.ShouldBe(movies[0].Id);
        control.PlexLibraryId.ShouldBe(target.PlexLibraryId);
        (
            await dbContext.HasUnfinishedDownloadsAsync(target.PlexServerId, target.PlexLibraryId, CancellationToken)
        ).ShouldBeFalse();
        if (status != DownloadStatus.Completed)
            await dbContext.ResetDownloadTaskProgress(target.ToKey(), status, CancellationToken);
        (await dbContext.GetDownloadStatusAsync(target.ToKey())).ShouldBe(status);
        var disabled = await dbContext
            .PlexLibraries.Where(x => x.Id == target.PlexLibraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        disabled.ShouldBe(1);
        (await dbContext.GetDownloadTaskKeyAsync(target.Id, CancellationToken)).ShouldBe(target.ToKey());
        var fileSystem = container.Resolve<IFileSystem>();
        fileSystem.Directory.CreateDirectory(target.DestinationDirectory);
        byte[] content = [1, 2, 3];
        await fileSystem.File.WriteAllBytesAsync(target.DestinationFilePath, content, CancellationToken);
        fileSystem.Directory.CreateDirectory(target.DownloadDirectory);
        var plain = target.DownloadFilePath.RemoveReapTempSuffix();
        plain.ShouldNotBe(target.DestinationFilePath);
        byte[] retainedBytes = [7, 11, 13];
        await fileSystem.File.WriteAllBytesAsync(plain, retainedBytes, CancellationToken);
        if (status != DownloadStatus.Completed)
            await fileSystem.File.WriteAllBytesAsync(target.DownloadFilePath, [5], CancellationToken);
        using var client = container.GetApiClient();
        await client.SignIn();
        using var request = new HttpRequestMessage(HttpMethod.Delete, ApiRoutes.DownloadController + "/delete")
        {
            Content = JsonContent.Create(new[] { target.Id }),
        };

        // Act
        using var response = await client.SendAsync(request, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = await response.Content.ReadFromJsonAsync<BaseResultDTO>(CancellationToken);
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        using var after = await factory.CreateAsync();
        (await after.DownloadTaskMovie.SingleAsync(CancellationToken)).ToKey().ShouldBe(movies[1].ToKey());
        var retained = await after.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (retained.ToKey(), retained.ParentId, retained.DownloadStatus).ShouldBe(
            (control.ToKey(), movies[1].Id, DownloadStatus.Completed)
        );
        (await fileSystem.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(content);
        (await fileSystem.File.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(retainedBytes);
        if (status == DownloadStatus.Completed)
            fileSystem.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        else
            (await fileSystem.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(
                new byte[] { 5 }
            );
    }
}
