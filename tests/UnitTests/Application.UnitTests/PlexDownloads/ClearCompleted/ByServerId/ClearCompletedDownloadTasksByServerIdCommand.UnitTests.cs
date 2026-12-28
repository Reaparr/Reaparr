namespace Reaparr.Application.UnitTests;

public class ClearCompletedDownloadTasksByServerIdCommandUnitTests
    : BaseCommandUnitTest<ClearCompletedDownloadTasksByServerIdCommand>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveQueuedFilesAndLogs_WhenCompletedAncestorsAreStale(bool sameEpisode)
    {
        await SetupDatabase(88119, config =>
        {
            config.PlexServerCount = 2;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 3;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = sameEpisode ? 1 : 2;
            config.IncludeMultiPartEpisodes = sameEpisode;
        });
        using var db = IDbContext;
        var roots = await db
            .DownloadTaskTvShow.AsTracking()
            .IncludeAll()
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var mixed = roots[0];
        var finished = roots[1];
        var foreign = roots[2];
        var libraries = await db
            .PlexLibraries.Where(x => x.Type == PlexMediaType.TvShow)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        new[] { mixed, finished }.SetRelationshipIds(libraries[0].PlexServerId, libraries[0].Id);
        new[] { foreign }.SetRelationshipIds(libraries[1].PlexServerId, libraries[1].Id);
        roots.SetDownloadStatus(DownloadStatus.Completed);
        var season = mixed.Children.Single();
        var files = season.Children.SelectMany(x => x.Children).ToArray();
        files.Length.ShouldBe(2);
        var pending = files[1];
        pending.DownloadStatus = DownloadStatus.Queued;
        await db.SaveChangesAsync(CancellationToken);
        await db.CreateDownloadClientLog(
            pending.ToKey(),
            NotificationLevel.Information,
            DownloadStatus.Queued,
            "Still queued"
        );
        var command = new ClearCompletedDownloadTasksByServerIdCommand(mixed.PlexServerId);

        var result = await TestHandlerExecuteAsync<int>(command);
        var repeat = await TestHandlerExecuteAsync<int>(command);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(2);
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Value.ShouldBe(0);
        using var after = IDbContext;
        (await after.DownloadTaskTvShow.Select(x => x.Id).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(new[] { mixed.Id, foreign.Id }.Order());
        var retained = await after.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken);
        retained
            .Where(x => x.PlexServerId == foreign.PlexServerId)
            .Select(x => x.Id)
            .Order()
            .ShouldBe(foreign.Children.Single().Children.SelectMany(x => x.Children).Select(x => x.Id).Order());
        var queued = retained.Single(x => x.PlexServerId == mixed.PlexServerId);
        (queued.Id, queued.ParentId, queued.DownloadStatus).ShouldBe(
            (pending.Id, pending.ParentId, DownloadStatus.Queued)
        );
        var log = await after.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(
            x => x.Message == "Still queued",
            CancellationToken
        );
        (
            log.DownloadTaskFileId,
            log.DownloadTaskTvShowEpisodeId,
            log.DownloadTaskTvShowSeasonId,
            log.DownloadTaskTvShowId
        ).ShouldBe((pending.Id, pending.ParentId, season.Id, mixed.Id));
        var snapshot = (await after.GetDownloadSnapshotByServerAsync(mixed.PlexServerId, CancellationToken)).Single();
        snapshot.DownloadableTasksCount.ShouldBe(1);
        var root = snapshot.Downloads.Single();
        (root.Id, root.Status).ShouldBe((mixed.Id, DownloadStatus.Queued));
        root.Children.Single().Children.Single().Children.Single().Id.ShouldBe(pending.Id);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldProtectHistoryOnPendingServer_WhenClearingByServerOrResolvedKeys(bool byServer)
    {
        await SetupDatabase(88125, c =>
        {
            c.PlexServerCount = 2;
            c.PlexMovieLibraryCount = c.PlexPhotoLibraryCount = 1;
        });
        using var db = IDbContext;
        var servers = await db.PlexServers.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraries = await db.PlexLibraries.ToListAsync(CancellationToken);
        var movies = FakeData.GetMovieDownloadTask(new Seed(88126)).Generate(2);
        var photos = FakeData.GetDownloadTaskPhotoFolder(new Seed(88127)).Generate(2);
        for (var i = 0; i < servers.Count; i++)
        {
            var serverId = servers[i].Id;
            var local = libraries.Where(x => x.PlexServerId == serverId).ToList();
            var movieLibrary = local.Single(x => x.Type == PlexMediaType.Movie);
            new[] { movies[i] }.SetRelationshipIds(serverId, movieLibrary.Id);
            new[] { photos[i] }.SetRelationshipIds(serverId, local.Single(x => x.Id != movieLibrary.Id).Id);
            photos[i].DownloadStatus = photos[i].Files.Single().DownloadStatus = DownloadStatus.Completed;
        }
        movies.SetDownloadStatus(DownloadStatus.Completed);
        db.DownloadTaskMovie.AddRange(movies);
        db.DownloadTaskPhotoFolders.AddRange(photos);
        await db.SaveChangesAsync(CancellationToken);
        foreach (
            var file in movies
                .Select(x => x.Children.Single().ToKey())
                .Concat(photos.Select(x => x.Files.Single().ToKey()))
        )
            await db.CreateDownloadClientLog(
                file,
                NotificationLevel.Information,
                DownloadStatus.Completed,
                file.Id.ToString()
            );
        var movieLogs = await db.DownloadTaskMovieFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var photoLogs = await db.DownloadTaskPhotoImageFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        movieLogs.Count.ShouldBe(2);
        photoLogs.Count.ShouldBe(2);
        var target = servers[0];
        var keys = new List<DownloadTaskKey> { movies[0].ToKey(), photos[0].ToKey() };
        target.DeletionState = PlexServerDeletionState.Pending;
        await db.SaveChangesAsync(CancellationToken);
        (await db.GetDownloadSnapshotByServerAsync(target.Id, CancellationToken)).ShouldBeEmpty();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();

        var result = byServer
            ? await TestHandlerExecuteAsync<int>(new ClearCompletedDownloadTasksByServerIdCommand(target.Id))
            : await new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(db, dispatcher.Object).ExecuteAsync(
                new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(keys),
                CancellationToken
            );

        (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, 0));
        dispatcher.VerifyNoOtherCalls();
        using var after = IDbContext;
        var retainedMovies = await after
            .DownloadTaskMovie.Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        retainedMovies
            .Select(x => (x.ToKey(), x.DownloadStatus, x.Children.Single().ToKey(), x.Children.Single().ParentId))
            .ShouldBe(
                movies
                    .OrderBy(x => x.Id)
                    .Select(x => (x.ToKey(), DownloadStatus.Completed, x.Children.Single().ToKey(), x.Id))
            );
        var retainedPhotos = await after
            .DownloadTaskPhotoFolders.Include(x => x.Files)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        retainedPhotos
            .Select(x => (x.ToKey(), x.DownloadStatus, x.Files.Single().ToKey(), x.Files.Single().ParentId))
            .ShouldBe(
                photos
                    .OrderBy(x => x.Id)
                    .Select(x => (x.ToKey(), DownloadStatus.Completed, x.Files.Single().ToKey(), x.Id))
            );
        (await after.DownloadTaskMovieFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.Id, x.DownloadTaskFileId, x.Message))
            .ShouldBe(movieLogs.Select(x => (x.Id, x.DownloadTaskFileId, x.Message)));
        (await after.DownloadTaskPhotoImageFileLogs.OrderBy(x => x.Id).ToListAsync(CancellationToken))
            .Select(x => (x.Id, x.DownloadTaskFileId, x.Message))
            .ShouldBe(photoLogs.Select(x => (x.Id, x.DownloadTaskFileId, x.Message)));
    }

    [Test]
    public async Task ShouldClearVisibleCompletedPhotos_WhenActiveServerIsDisabled()
    {
        await SetupDatabase(88128, c =>
        {
            c.PlexPhotoLibraryCount = c.PhotoFolderDownloadTasksCount = c.PhotoImageDownloadTasksCount = 1;
        });
        using var db = IDbContext;
        var server = await db.PlexServers.AsTracking().SingleAsync(CancellationToken);
        var folder = await db
            .DownloadTaskPhotoFolders.AsTracking()
            .Include(x => x.Files)
            .SingleAsync(CancellationToken);
        server.IsEnabled = false;
        folder.DownloadStatus = folder.Files.Single().DownloadStatus = DownloadStatus.Completed;
        await db.SaveChangesAsync(CancellationToken);
        (await db.GetDownloadSnapshotByServerAsync(server.Id, CancellationToken))
            .Single()
            .Downloads.Single()
            .Id.ShouldBe(folder.Id);

        var result = await TestHandlerExecuteAsync<int>(new ClearCompletedDownloadTasksByServerIdCommand(server.Id));

        (result.IsSuccess, result.Errors.Count, result.Value).ShouldBe((true, 0, 1));
        using var after = IDbContext;
        (await after.DownloadTaskPhotoFolders.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskPhotoImageFiles.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldPreserveQueuedNestedPhotoAndLog_WhenClearingStaleCompletedRoot()
    {
        // Arrange
        await SetupDatabase(88120, c =>
        {
            c.PlexServerCount = 2;
            c.PlexPhotoLibraryCount = 1;
        });
        using var db = IDbContext;
        var libraries = await db.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        var target = libraries[0];
        var other = libraries[1];
        target.PlexServerId.ShouldNotBe(other.PlexServerId);
        var root = FakeData.GetDownloadTaskPhotoFolder(new Seed(88121)).Generate();
        var nested = FakeData.GetDownloadTaskPhotoFolder(new Seed(88122)).Generate();
        var foreign = FakeData.GetDownloadTaskPhotoFolder(new Seed(88123)).Generate();
        nested.ParentId = root.Id;
        nested.Parent = root;
        nested.Title = "Trips";
        nested.RelativePath = "Trips";
        nested.FullTitle = $"{root.FullTitle}/Trips";
        root.Children.Add(nested);
        new[] { root }.SetRelationshipIds(target.PlexServerId, target.Id);
        new[] { foreign }.SetRelationshipIds(other.PlexServerId, other.Id);
        var completed = root.Files.Single();
        var queued = nested.Files.Single();
        var untouched = foreign.Files.Single();
        queued.DirectoryMeta.PhotoFolder = "Trips";
        root.DownloadStatus = completed.DownloadStatus = DownloadStatus.Completed;
        nested.DownloadStatus = queued.DownloadStatus = DownloadStatus.Queued;
        foreign.DownloadStatus = untouched.DownloadStatus = DownloadStatus.Completed;
        db.DownloadTaskPhotoFolders.AddRange(root, foreign);
        await db.SaveChangesAsync(CancellationToken);
        await db.CreateDownloadClientLog(
            queued.ToKey(),
            NotificationLevel.Information,
            DownloadStatus.Queued,
            "Still queued"
        );
        var folders = await db
            .DownloadTaskPhotoFolders.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.PlexServerId,
                x.DownloadStatus,
            })
            .ToListAsync(CancellationToken);
        folders.Count.ShouldBe(3);
        folders.Single(x => x.Id == root.Id).DownloadStatus.ShouldBe(DownloadStatus.Completed);
        folders.Single(x => x.Id == nested.Id).ParentId.ShouldBe(root.Id);
        var files = await db
            .DownloadTaskPhotoImageFiles.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.PlexServerId,
                x.DownloadStatus,
            })
            .ToListAsync(CancellationToken);
        files.Select(x => x.Id).ShouldBe(new[] { completed.Id, queued.Id, untouched.Id }.Order());
        files.Single(x => x.Id == queued.Id).ParentId.ShouldBe(nested.Id);
        var log = await db.DownloadTaskPhotoImageFileLogs.SingleAsync(CancellationToken);
        log.DownloadTaskFileId.ShouldBe(queued.Id);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByServerIdCommand(target.PlexServerId)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(1);
        using var after = IDbContext;
        (
            await after
                .DownloadTaskPhotoFolders.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.ParentId,
                    x.PlexServerId,
                    x.DownloadStatus,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(folders);
        (
            await after
                .DownloadTaskPhotoImageFiles.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.ParentId,
                    x.PlexServerId,
                    x.DownloadStatus,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(files.Where(x => x.Id != completed.Id));
        var retained = await after.DownloadTaskPhotoImageFileLogs.SingleAsync(CancellationToken);
        (retained.Id, retained.DownloadTaskFileId, retained.Message).ShouldBe((log.Id, queued.Id, "Still queued"));
        var snapshot = (await after.GetDownloadSnapshotByServerAsync(target.PlexServerId, CancellationToken)).Single();
        snapshot.DownloadableTasksCount.ShouldBe(1);
        var album = snapshot.Downloads.Single();
        (album.Id, album.Status).ShouldBe((root.Id, DownloadStatus.Queued));
        var trips = album.Children.Single();
        (trips.Id, trips.Status).ShouldBe((nested.Id, DownloadStatus.Queued));
        trips.Children.Single().Id.ShouldBe(queued.Id);
    }

    [Test]
    public async Task ShouldClearOnlyCompletedPhotosOnRequestedServer_WhenClearingServer()
    {
        // Arrange
        await SetupDatabase(88100, c =>
        {
            c.PlexServerCount = 2;
            c.PlexPhotoLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        var albums = FakeData
            .GetDownloadTaskPhotoFolder(new Seed(88100))
            .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(88101)).Generate(1))
            .Generate(3);
        for (var i = 0; i < albums.Count; i++)
        {
            var album = albums[i];
            var library = libraries[i == 2 ? 1 : 0];
            album.DestinationRootPath = $"/Photos/context-{i}";
            foreach (var file in album.Files)
                file.DirectoryMeta.DestinationRootPath = album.DestinationRootPath;
            foreach (var node in new DownloadTaskBase[] { album }.Concat(album.Files))
            {
                node.PlexServerId = library.PlexServerId;
                node.PlexLibraryId = library.Id;
                node.DownloadStatus = i == 1 ? DownloadStatus.Queued : DownloadStatus.Completed;
            }
        }
        dbContext.DownloadTaskPhotoFolders.AddRange(albums);
        await dbContext.SaveChangesAsync(CancellationToken);
        (await dbContext.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(3);

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByServerIdCommand(libraries[0].PlexServerId)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(1);
        (await dbContext.DownloadTaskPhotoFolders.Select(x => x.Id).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(albums.Skip(1).Select(x => x.Id).Order());
        (await dbContext.DownloadTaskPhotoImageFiles.Select(x => x.Id).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(albums.Skip(1).SelectMany(x => x.Files).Select(x => x.Id).Order());
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(false, false)]
    public async Task ShouldClearOnlyCompletedMediaOnSelectedServerAndCountOrphans_WhenClearing(
        bool isMusic,
        bool completeRoot
    )
    {
        // Arrange
        await SetupDatabase(88260, c =>
        {
            c.PlexMusicLibraryCount = 1;
            c.MusicArtistDownloadTasksCount = 3;
            c.MusicAlbumDownloadTasksCount = 1;
            c.MusicTrackDownloadTasksCount = 1;
            c.MusicTrackFileDownloadTasksCount = 1;
            c.PlexOtherVideoLibraryCount = 1;
            c.OtherVideoDownloadTasksCount = 3;
            c.OtherVideoFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var musicFiles = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
                .ThenInclude(x => x!.Parent!)
                    .ThenInclude(x => x.Parent!)
            .OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        var otherVideoFiles = await dbContext
            .DownloadTaskOtherVideoFiles.Include(x => x.Parent)
            .OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        DownloadTaskFileBase target = isMusic ? musicFiles[0] : otherVideoFiles[0];
        DownloadTaskFileBase idle = isMusic ? musicFiles[1] : otherVideoFiles[1];
        DownloadTaskFileBase otherServer = isMusic ? musicFiles[2] : otherVideoFiles[2];
        var retainedServer = FakeData.GetPlexServer(new Seed(88261)).Generate();
        retainedServer.MachineIdentifier = "clear-completed-retained-server";
        dbContext.PlexServers.Add(retainedServer);
        await dbContext.SaveChangesAsync(CancellationToken);
        var retainedLibrary = FakeData
            .GetPlexLibrary(new Seed(88262), isMusic ? PlexMediaType.MusicArtist : PlexMediaType.OtherVideos)
            .RuleFor(x => x.PlexServerId, _ => retainedServer.Id)
            .Generate();
        dbContext.PlexLibraries.Add(retainedLibrary);
        await dbContext.SaveChangesAsync(CancellationToken);
        DownloadTaskBase[] targetParents = isMusic
            ?
            [
                ((DownloadTaskMusicTrackFile)target).Parent!,
                ((DownloadTaskMusicTrackFile)target).Parent!.Parent!,
                ((DownloadTaskMusicTrackFile)target).Parent!.Parent!.Parent!,
            ]
            : [((DownloadTaskOtherVideoFile)target).Parent!];
        DownloadTaskBase[] retainedParents = isMusic
            ?
            [
                ((DownloadTaskMusicTrackFile)otherServer).Parent!,
                ((DownloadTaskMusicTrackFile)otherServer).Parent!.Parent!,
                ((DownloadTaskMusicTrackFile)otherServer).Parent!.Parent!.Parent!,
            ]
            : [((DownloadTaskOtherVideoFile)otherServer).Parent!];
        target.DownloadStatus = DownloadStatus.Completed;
        dbContext.Entry(target).State = EntityState.Modified;
        foreach (var parent in targetParents)
        {
            parent.DownloadStatus = completeRoot ? DownloadStatus.Completed : DownloadStatus.Queued;
            dbContext.Entry(parent).State = EntityState.Modified;
        }
        foreach (var node in retainedParents.Append(otherServer))
        {
            node.PlexServerId = retainedServer.Id;
            node.PlexLibraryId = retainedLibrary.Id;
            node.DownloadStatus = DownloadStatus.Completed;
            dbContext.Entry(node).State = EntityState.Modified;
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        var beforeIds = (
            isMusic
                ? await dbContext.DownloadTaskMusicTrackFiles.Select(x => x.Id).ToListAsync(CancellationToken)
                : await dbContext.DownloadTaskOtherVideoFiles.Select(x => x.Id).ToListAsync(CancellationToken)
        );
        beforeIds.Order().ShouldBe(new[] { target.Id, idle.Id, otherServer.Id }.Order());

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByServerIdCommand(target.PlexServerId)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(
            completeRoot ? 1
            : isMusic ? 4
            : 2
        );
        var expectedFiles = new[] { idle.Id, otherServer.Id }.Order();
        if (isMusic)
        {
            (await dbContext.DownloadTaskMusicTrackFiles.Select(x => x.Id).ToListAsync(CancellationToken))
                .Order()
                .ShouldBe(expectedFiles);
            (await dbContext.DownloadTaskMusicTracks.Select(x => x.Id).ToListAsync(CancellationToken))
                .Order()
                .ShouldBe(
                    new[]
                    {
                        ((DownloadTaskMusicTrackFile)idle).ParentId,
                        ((DownloadTaskMusicTrackFile)otherServer).ParentId,
                    }.Order()
                );
            (await dbContext.DownloadTaskMusicAlbums.Select(x => x.Id).ToListAsync(CancellationToken))
                .Order()
                .ShouldBe(
                    new[]
                    {
                        ((DownloadTaskMusicTrackFile)idle).Parent!.ParentId,
                        ((DownloadTaskMusicTrackFile)otherServer).Parent!.ParentId,
                    }.Order()
                );
            (await dbContext.DownloadTaskMusicArtists.Select(x => x.Id).ToListAsync(CancellationToken))
                .Order()
                .ShouldBe(
                    new[]
                    {
                        ((DownloadTaskMusicTrackFile)idle).Parent!.Parent!.ParentId,
                        ((DownloadTaskMusicTrackFile)otherServer).Parent!.Parent!.ParentId,
                    }.Order()
                );
        }
        else
        {
            (await dbContext.DownloadTaskOtherVideoFiles.Select(x => x.Id).ToListAsync(CancellationToken))
                .Order()
                .ShouldBe(expectedFiles);
            (await dbContext.DownloadTaskOtherVideos.Select(x => x.Id).ToListAsync(CancellationToken))
                .Order()
                .ShouldBe(
                    new[]
                    {
                        ((DownloadTaskOtherVideoFile)idle).ParentId,
                        ((DownloadTaskOtherVideoFile)otherServer).ParentId,
                    }.Order()
                );
        }
        (await dbContext.GetDownloadTaskFileAsync(idle.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Queued
        );
        (await dbContext.GetDownloadTaskFileAsync(otherServer.ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
    }

    [Test]
    public async Task ShouldClearCompletedStandalonePhotoRootWithoutTouchingActiveOrOtherServer()
    {
        await SetupDatabase(88116, c =>
        {
            c.PlexServerCount = 2;
            c.PlexPhotoLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        var roots = FakeData.GetDownloadTaskPhotoFolder(new Seed(88116)).Generate(3);
        for (var i = 0; i < roots.Count; i++)
        {
            var library = libraries[i == 2 ? 1 : 0];
            roots[i].DestinationRootPath = $"/Photos/context-{i}";
            foreach (var file in roots[i].Files)
                file.DirectoryMeta.DestinationRootPath = roots[i].DestinationRootPath;
            foreach (var node in new DownloadTaskBase[] { roots[i] }.Concat(roots[i].Files))
            {
                node.PlexServerId = library.PlexServerId;
                node.PlexLibraryId = library.Id;
                node.DownloadStatus = i == 1 ? DownloadStatus.Queued : DownloadStatus.Completed;
            }
        }
        dbContext.DownloadTaskPhotoFolders.AddRange(roots);
        await dbContext.SaveChangesAsync(CancellationToken);

        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByServerIdCommand(libraries[0].PlexServerId)
        );

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(1);
        (await dbContext.DownloadTaskPhotoFolders.Select(x => x.Id).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(new[] { roots[1].Id, roots[2].Id }.Order());
        (await dbContext.DownloadTaskPhotoImageFiles.Select(x => x.Id).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(new[] { roots[1].Files.Single().Id, roots[2].Files.Single().Id }.Order());
        (
            await dbContext.GetAllDownloadTasksByServerAsync(
                libraries[0].PlexServerId,
                cancellationToken: CancellationToken
            )
        )
            .Select(x => x.Id)
            .ShouldBe([roots[1].Id]);
    }
}
