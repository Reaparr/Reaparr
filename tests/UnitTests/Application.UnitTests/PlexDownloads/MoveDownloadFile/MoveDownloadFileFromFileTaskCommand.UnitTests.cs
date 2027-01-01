using System.Diagnostics;
using System.Reactive.Subjects;
using Microsoft.Extensions.Hosting;

namespace Reaparr.Application.UnitTests;

public class MoveDownloadFileFromFileTaskCommandUnitTests : BaseCommandUnitTest<MoveDownloadFileFromFileTaskCommand>
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRejectInvalidKeyBeforeExecutingHandler_WhenKeyIsNullOrEmpty(bool nullKey)
    {
        // Arrange
        var command = new MoveDownloadFileFromFileTaskCommand(
            nullKey
                ? null!
                : new DownloadTaskKey
                {
                    Id = Guid.Empty,
                    Type = DownloadTaskType.MovieData,
                    PlexServerId = 1,
                    PlexLibraryId = 1,
                }
        );

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(PlexMediaType.Movie, "normal")]
    [Arguments(PlexMediaType.Episode, "normal")]
    [Arguments(PlexMediaType.MusicTrack, "normal")]
    [Arguments(PlexMediaType.PhotoImage, "normal")]
    [Arguments(PlexMediaType.OtherVideos, "normal")]
    [Arguments(PlexMediaType.Movie, "overwrite")]
    [Arguments(PlexMediaType.Episode, "overwrite")]
    [Arguments(PlexMediaType.MusicTrack, "overwrite")]
    [Arguments(PlexMediaType.PhotoImage, "overwrite")]
    [Arguments(PlexMediaType.OtherVideos, "overwrite")]
    [Arguments(PlexMediaType.Movie, "existing-offset")]
    [Arguments(PlexMediaType.Episode, "existing-offset")]
    [Arguments(PlexMediaType.MusicTrack, "existing-offset")]
    [Arguments(PlexMediaType.PhotoImage, "existing-offset")]
    [Arguments(PlexMediaType.OtherVideos, "existing-offset")]
    [Arguments(PlexMediaType.Movie, "resume-ahead")]
    [Arguments(PlexMediaType.Episode, "resume-ahead")]
    [Arguments(PlexMediaType.MusicTrack, "resume-ahead")]
    [Arguments(PlexMediaType.PhotoImage, "resume-ahead")]
    [Arguments(PlexMediaType.OtherVideos, "resume-ahead")]
    [Arguments(PlexMediaType.Movie, "keep-task")]
    [Arguments(PlexMediaType.Episode, "keep-task")]
    [Arguments(PlexMediaType.MusicTrack, "keep-task")]
    [Arguments(PlexMediaType.PhotoImage, "keep-task")]
    [Arguments(PlexMediaType.OtherVideos, "keep-task")]
    [Arguments(PlexMediaType.Movie, "keep-global")]
    [Arguments(PlexMediaType.Episode, "keep-global")]
    [Arguments(PlexMediaType.MusicTrack, "keep-global")]
    [Arguments(PlexMediaType.PhotoImage, "keep-global")]
    [Arguments(PlexMediaType.OtherVideos, "keep-global")]
    [Arguments(PlexMediaType.Movie, "in-place")]
    [Arguments(PlexMediaType.Episode, "in-place")]
    [Arguments(PlexMediaType.MusicTrack, "in-place")]
    [Arguments(PlexMediaType.PhotoImage, "in-place")]
    [Arguments(PlexMediaType.OtherVideos, "in-place")]
    [Arguments(PlexMediaType.Movie, "renamed")]
    [Arguments(PlexMediaType.Episode, "renamed")]
    [Arguments(PlexMediaType.MusicTrack, "renamed")]
    [Arguments(PlexMediaType.PhotoImage, "renamed")]
    [Arguments(PlexMediaType.OtherVideos, "renamed")]
    [Arguments(PlexMediaType.Movie, "renamed-kept")]
    [Arguments(PlexMediaType.Episode, "renamed-kept")]
    [Arguments(PlexMediaType.MusicTrack, "renamed-kept")]
    [Arguments(PlexMediaType.PhotoImage, "renamed-kept")]
    [Arguments(PlexMediaType.OtherVideos, "renamed-kept")]
    [Arguments(PlexMediaType.Movie, "legacy-resume")]
    [Arguments(PlexMediaType.Movie, "retry-overwrite")]
    [Arguments(PlexMediaType.Movie, "paused-overwrite")]
    [Arguments(PlexMediaType.Movie, "auto-paused-overwrite")]
    [Arguments(PlexMediaType.Movie, "existing-destination")]
    [Arguments(PlexMediaType.Episode, "existing-destination")]
    [Arguments(PlexMediaType.MusicTrack, "existing-destination")]
    [Arguments(PlexMediaType.PhotoImage, "existing-destination")]
    [Arguments(PlexMediaType.OtherVideos, "existing-destination")]
    public async Task ShouldMoveExactBytesAndPersistOnlyTargetCompletion_WhenSupportedStrategyRuns(
        PlexMediaType family,
        string strategy
    )
    {
        // Arrange
        await SetupDatabase(52223, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 2 : 0;
            c.TvShowDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowSeasonDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowEpisodeDownloadTasksCount = family == PlexMediaType.Episode ? 2 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 2 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexPhotoLibraryCount = family == PlexMediaType.PhotoImage ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 2 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target;
        DownloadTaskFileBase control;
        switch (family)
        {
            case PlexMediaType.MusicTrack:
                var musicFiles = await dbContext
                    .DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken);
                target = musicFiles[0];
                control = musicFiles[1];
                break;
            case PlexMediaType.OtherVideos:
                var otherVideoFiles = await dbContext
                    .DownloadTaskOtherVideoFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken);
                target = otherVideoFiles[0];
                control = otherVideoFiles[1];
                break;
            case PlexMediaType.PhotoImage:
                var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
                var album = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(52223))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(52224)).Generate(2))
                    .Generate();
                foreach (var node in new DownloadTaskBase[] { album }.Concat(album.Files))
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(album);
                await dbContext.SaveChangesAsync(CancellationToken);
                var photos = album.Files.ToArray();
                target = photos[0];
                control = photos[1];
                break;
            default:
                var files =
                    family == PlexMediaType.Movie
                        ? (await dbContext.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken))
                            .Cast<DownloadTaskFileBase>()
                            .ToArray()
                        : (
                            await dbContext
                                .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
                                .ToListAsync(CancellationToken)
                        )
                            .Cast<DownloadTaskFileBase>()
                            .ToArray();
                target = files[0];
                control = files[1];
                break;
        }
        var paths = Mock.Container.Resolve<IPathProvider>();
        var category = family switch
        {
            PlexMediaType.Movie => "Movies",
            PlexMediaType.Episode => "TvShows",
            PlexMediaType.MusicTrack => "Music",
            PlexMediaType.PhotoImage => "Photos",
            _ => "OtherVideos",
        };
        var relative = family switch
        {
            PlexMediaType.Episode => Path.Combine(target.DirectoryMeta.TvShowFolder, target.DirectoryMeta.SeasonFolder),
            PlexMediaType.MusicTrack => Path.Combine(
                target.DirectoryMeta.MusicArtistFolder,
                target.DirectoryMeta.MusicAlbumFolder
            ),
            PlexMediaType.PhotoImage => target.DirectoryMeta.PhotoFolder,
            PlexMediaType.OtherVideos => target.DirectoryMeta.OtherVideoFolder,
            _ => target.DirectoryMeta.MovieFolder,
        };
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath =
            strategy == "in-place"
                ? Path.Combine(paths.DefaultDownloadsDestinationFolder, category)
                : Path.Combine(paths.DefaultDownloadsDestinationFolder, "move-destination");
        target.DirectoryMeta.KeepCompletedInDownloadFolder = strategy == "keep-task";
        target.DataTotal = 8;
        target.DataReceived = 0;
        target.DownloadStatus = strategy switch
        {
            "retry-overwrite" => DownloadStatus.MoveError,
            "paused-overwrite" or "legacy-resume" or "resume-ahead" => DownloadStatus.MovePaused,
            "auto-paused-overwrite" => DownloadStatus.AutoMovePaused,
            _ => DownloadStatus.DownloadFinished,
        };
        var retry = strategy is "retry-overwrite" or "paused-overwrite" or "auto-paused-overwrite";
        var checkpoint = strategy switch
        {
            "legacy-resume" => 4,
            "resume-ahead" => 2,
            _ => 0,
        };
        target.Percentage = 75;
        target.FileTransferSpeed = 4096;
        target.TimeRemaining = 17;
        target.CurrentFileTransferBytesOffset = target.FileDataTransferred =
            strategy == "existing-offset" ? 4 : checkpoint;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        var sourcePath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            category,
            relative,
            target.FileName.AddReaparrTempSuffixToFileName()
        );
        var destinationPath = Path.Combine(target.DirectoryMeta.DestinationRootPath, relative, target.FileName);
        target.DownloadFilePath.ShouldBe(sourcePath);
        target.DestinationFilePath.ShouldBe(destinationPath);
        var sourceIsRenamed = strategy is "renamed" or "renamed-kept";
        var keep = strategy is "keep-task" or "keep-global" or "renamed-kept";
        var finalPath = keep ? sourcePath.RemoveReapTempSuffix() : destinationPath;
        var sourceToMove = sourceIsRenamed ? sourcePath.RemoveReapTempSuffix() : sourcePath;
        byte[] content = [10, 20, 30, 40, 50, 60, 70, 80];
        byte[] controlBytes = [99, 100];
        var controlBefore = (
            control.DownloadStatus,
            control.CurrentFileTransferBytesOffset,
            control.FileDataTransferred,
            control.Percentage,
            control.DirectoryMeta
        );
        SetupFileSystem(fs =>
        {
            fs.AddFile(strategy == "existing-destination" ? destinationPath : sourceToMove, new MockFileData(content));
            fs.AddFile(control.DownloadFilePath, new MockFileData(controlBytes));
            if (retry || strategy is "overwrite" or "in-place" or "keep-task")
                fs.AddFile(finalPath, new MockFileData(new byte[] { 1, 2, 3 }));
            if (strategy == "existing-offset" || checkpoint > 0)
                fs.AddFile(destinationPath, new MockFileData(content[..4]));
        });
        var fs = Mock.Container.Resolve<IFileSystem>();
        (
            await fs.File.ReadAllBytesAsync(
                strategy == "existing-destination" ? destinationPath : sourceToMove,
                CancellationToken
            )
        ).ShouldBe(content);
        (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!.DownloadStatus.ShouldBe(
            target.DownloadStatus
        );
        if (family == PlexMediaType.Movie && strategy is "normal" or "renamed")
        {
            // The writer has been disposed. A new writer must not create a competing partial before move.
            var contender = await dbContext
                .DownloadTaskMovieFile.AsNoTracking()
                .SingleAsync(x => x.Id == control.Id, CancellationToken);
            contender.DirectoryMeta.DownloadRootPath = target.DirectoryMeta.DownloadRootPath;
            contender.DirectoryMeta.MovieFolder = target.DirectoryMeta.MovieFolder;
            contender.FileName = target.FileName;
            contender.DownloadFilePath.ShouldBe(sourcePath);
            using var admission = await Mock
                .Container.Resolve<DownloadOutputPaths>()
                .TryReserveAsync(dbContext, contender, CancellationToken);
            admission.ShouldBeNull();
        }
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var subjectCompleted = false;
        using var subscription = progress.Subscribe(updates.Add, _ => { }, () => subjectCompleted = true);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var needsCopy = !keep && strategy is not ("in-place" or "existing-destination");
        Mock.Mock<IDownloadManagerSettings>()
            .SetupGet(x => x.KeepCompletedInDownloadFolder)
            .Returns(strategy is "keep-global" or "renamed-kept");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == sourceToMove
                        && c.TargetPath == destinationPath
                        && (c.StagingPath == null) == (checkpoint > 0)
                        && c.CurrentOffset == checkpoint
                        && c.DataTotal == content.Length
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) =>
                {
                    var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
                    outputs.TryReservePartial(sourcePath).ShouldBeNull();
                    outputs.TryReservePartial(sourcePath.RemoveReapTempSuffix()).ShouldBeNull();
                    outputs.TryReservePartial(destinationPath).ShouldBeNull();
                    if (c.StagingPath is not null)
                        outputs.TryReservePartial(c.StagingPath).ShouldBeNull();
                    return Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct);
                }
            )
            .Verifiable(needsCopy ? Times.Once() : Times.Never());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        DownloadTaskFileBase? moveDownloadTask = null;
        var moveKeepInDownloads = false;
        TelemetryRetentionReason? moveRetentionReason = null;
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.StartMoveDownloadFile(
                    It.IsAny<DownloadTaskFileBase>(),
                    It.IsAny<bool>(),
                    It.IsAny<TelemetryRetentionReason>()
                )
            )
            .Callback<DownloadTaskFileBase, bool, TelemetryRetentionReason>(
                (task, keepInDownloads, reason) =>
                {
                    moveDownloadTask = task;
                    moveKeepInDownloads = keepInDownloads;
                    moveRetentionReason = reason;
                }
            )
            .Returns((Activity?)null)
            .Verifiable(Times.Once());

        // Act: the move queue can pick up a renamed file before the downloader is disposed.
        Task<Result<MovedDownloadFile>> move;
        using (
            var writer = sourceIsRenamed
                ? await Mock
                    .Container.Resolve<DownloadOutputPaths>()
                    .TryReserveAsync(dbContext, target, CancellationToken)
                : null
        )
        {
            move = TestHandlerExecuteAsync<MovedDownloadFile>(
                new MoveDownloadFileFromFileTaskCommand(key, progress) { ExpectedStatus = target.DownloadStatus }
            );
            if (sourceIsRenamed)
            {
                writer.ShouldNotBeNull();
                move.IsCompleted.ShouldBeFalse();
                fs.File.Exists(sourceToMove).ShouldBeTrue();
                fs.File.Exists(destinationPath).ShouldBeFalse();
                updates.ShouldBeEmpty();
            }
        }
        var result = await move.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(new MovedDownloadFile(finalPath, content.Length));
        using var released = Mock.Container.Resolve<DownloadOutputPaths>().TryReservePartial(finalPath);
        released.ShouldNotBeNull();
        moveDownloadTask.ShouldNotBeNull();
        moveDownloadTask!.ToKey().ShouldBe(key);
        moveDownloadTask.DataTotal.ShouldBe(content.Length);
        moveKeepInDownloads.ShouldBe(keep || strategy == "in-place");
        moveRetentionReason.ShouldBe(
            strategy switch
            {
                "keep-task" => TelemetryRetentionReason.TaskSetting,
                "keep-global" or "renamed-kept" => TelemetryRetentionReason.GlobalSetting,
                "in-place" => TelemetryRetentionReason.SamePath,
                _ => TelemetryRetentionReason.Destination,
            }
        );
        (await fs.File.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(content);
        fs.Path.GetFileName(finalPath).ShouldBe(target.FileName);
        fs.File.Exists(sourcePath).ShouldBeFalse();
        if (sourceToMove != finalPath)
            fs.File.Exists(sourceToMove).ShouldBeFalse();
        if (keep)
            fs.File.Exists(destinationPath).ShouldBeFalse();
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.Id.ShouldBe(target.Id);
        persisted.ToParentKey().ShouldBe(target.ToParentKey());
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveFinished);
        persisted.DataReceived.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(content.Length);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
        persisted.Percentage.ShouldBe(100);
        persisted.TimeRemaining.ShouldBe(0);
        persisted.FileTransferSpeed.ShouldBe(0);
        var update = updates.ShouldHaveSingleItem();
        update.FileDataTransferred.ShouldBe(content.Length);
        update.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
        update.FileTransferSpeed.ShouldBe(0);
        update.TimeRemaining.ShouldBe(0);
        subjectCompleted.ShouldBeTrue();
        persisted.DirectoryMeta.ShouldBe(
            target.DirectoryMeta with
            {
                MoveDestinationWasAbsent = strategy is "normal" or "renamed",
            }
        );
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        (
            retained.DownloadStatus,
            retained.CurrentFileTransferBytesOffset,
            retained.FileDataTransferred,
            retained.Percentage,
            retained.DirectoryMeta
        ).ShouldBe(controlBefore);
        (await fs.File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)).ShouldBe(controlBytes);
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.Count.ShouldBe(0);
        logs.Value.Select(x => x.Status)
            .ShouldBe(
                needsCopy ? new[] { DownloadStatus.Moving, DownloadStatus.Moving, DownloadStatus.MoveFinished }
                : keep && !sourceIsRenamed || strategy == "in-place"
                    ? [DownloadStatus.Moving, DownloadStatus.MoveFinished]
                : [DownloadStatus.MoveFinished]
            );
        logs.Value.Last()
            .Message.ShouldBe($"Download {target.FileName} transitioned to status: {DownloadStatus.MoveFinished}");
        var controlLogs = await dbContext.GetDownloadTaskLogsAsync(control.ToKey(), null, null, CancellationToken);
        controlLogs.IsSuccess.ShouldBeTrue();
        controlLogs.Errors.Count.ShouldBe(0);
        controlLogs.Value.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, false, false)]
    [Arguments(PlexMediaType.Movie, true, false)]
    [Arguments(PlexMediaType.Movie, false, true)]
    [Arguments(PlexMediaType.OtherVideos, false, false)]
    [Arguments(PlexMediaType.OtherVideos, true, false)]
    [Arguments(PlexMediaType.OtherVideos, false, true)]
    public async Task ShouldPlaceOnlySelectedVideosInDownloads_WhenRetentionDiffersWithinLibrary(
        PlexMediaType type,
        bool reverse,
        bool globalKeep
    )
    {
        // Arrange
        var movie = type == PlexMediaType.Movie;
        var seed = await SetupDatabase(52233, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        var db = IDbContext;
        var paths = Mock.Container.Resolve<IPathProvider>();
        var destination = movie ? paths.DefaultMovieDestinationFolder : paths.DefaultOtherDestinationFolder;
        var media = movie
            ? await db
                .PlexMovies.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexApiRatingKey,
                })
                .ToListAsync(CancellationToken)
            : await db
                .PlexOtherVideos.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexApiRatingKey,
                })
                .ToListAsync(CancellationToken);
        var kept = media[0];
        var moved = media[1];
        var original = movie
            ? await db
                .PlexMovies.Where(x => x.Id == kept.Id)
                .SelectMany(x => x.MediaDataList)
                .Select(x => new
                {
                    x.Id,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.VideoQuality,
                })
                .SingleAsync(CancellationToken)
            : await db
                .PlexOtherVideos.Where(x => x.Id == kept.Id)
                .SelectMany(x => x.MediaDataList)
                .Select(x => new
                {
                    x.Id,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.VideoQuality,
                })
                .SingleAsync(CancellationToken);
        const long secondPartId = 817223L;
        if (movie)
        {
            var extra = FakeData.GetPlexMovieMediaData(seed).Generate();
            db.Entry(extra)
                .CurrentValues.SetValues(
                    new
                    {
                        PlexMovieId = kept.Id,
                        kept.PlexServerId,
                        kept.PlexLibraryId,
                        kept.PlexApiRatingKey,
                        original.PlexApiMediaId,
                        PlexApiPartId = secondPartId,
                        OriginalFilename = "second-part.mkv",
                    }
                );
            db.PlexMovieData.Add(extra);
        }
        else
        {
            var extra = FakeData.GetPlexOtherVideoMediaData(seed).Generate();
            db.Entry(extra)
                .CurrentValues.SetValues(
                    new
                    {
                        PlexOtherVideoId = kept.Id,
                        kept.PlexServerId,
                        kept.PlexLibraryId,
                        kept.PlexApiRatingKey,
                        original.PlexApiMediaId,
                        PlexApiPartId = secondPartId,
                        PartIndex = 1,
                        OriginalFilename = "second-part.mp4",
                    }
                );
            db.PlexOtherVideoData.Add(extra);
        }
        await db.SaveChangesAsync(CancellationToken);
        var both = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = kept.PlexServerId,
            PlexLibraryId = kept.PlexLibraryId,
            MediaIds = [moved.Id, kept.Id],
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaId = kept.Id,
                    DataId = original.Id,
                    VideoQuality = original.VideoQuality,
                    MediaDataType = type,
                },
            ],
        };
        var keepOne = both with { MediaIds = [kept.Id], KeepCompletedInDownloadFolder = true, Qualities = [] };
        var request = new CreateDownloadTasksRequest(
            reverse ? [keepOne, both] : [both, keepOne],
            customDestinationFolderPath: destination
        );
        Task<Result<DownloadTaskCreationReport>> Generate() =>
            movie
                ? new GenerateDownloadTaskMoviesCommandHandler(Serilog.Log.Logger, db).ExecuteAsync(
                    new GenerateDownloadTaskMoviesCommand(request),
                    CancellationToken
                )
                : new GenerateDownloadTaskOtherVideosCommandHandler(Serilog.Log.Logger, db).ExecuteAsync(
                    new GenerateDownloadTaskOtherVideosCommand(request),
                    CancellationToken
                );
        var created = await Generate();
        created.IsSuccess.ShouldBeTrue();
        created.Value.Total.ShouldBe(2);
        var repeat = await Generate();
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Value.Total.ShouldBe(0);
        db.ClearChangeTracker();
        List<DownloadTaskFileBase> files = movie
            ? [.. await db.DownloadTaskMovieFile.AsTracking().ToListAsync(CancellationToken)]
            : [.. await db.DownloadTaskOtherVideoFiles.AsTracking().ToListAsync(CancellationToken)];
        files.Count.ShouldBe(3);
        files
            .Where(x => x.PlexApiRatingKey == kept.PlexApiRatingKey)
            .Select(x => x.PlexApiPartId)
            .Order()
            .ShouldBe(new[] { original.PlexApiPartId, secondPartId }.Order());
        var unkept = files.Single(x => x.PlexApiRatingKey == moved.PlexApiRatingKey);
        foreach (var file in files)
        {
            file.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBe(file != unkept);
            file.DirectoryMeta.DestinationRootPath.ShouldBe(destination);
            file.DataTotal = sizeof(long);
            file.DownloadStatus = DownloadStatus.DownloadFinished;
        }
        await db.SaveChangesAsync(CancellationToken);
        var payloads = files.ToDictionary(x => x.Id, x => BitConverter.GetBytes(x.PlexApiPartId));
        SetupFileSystem(fs =>
        {
            foreach (var file in files)
                fs.AddFile(file.DownloadFilePath, new MockFileData(payloads[file.Id]));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(globalKeep);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == unkept.DownloadFilePath && c.TargetPath == unkept.DestinationFilePath
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(globalKeep ? Times.Never() : Times.Once());

        // Act
        var fs = Mock.Container.Resolve<IFileSystem>();
        foreach (var file in files)
        {
            var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
                new MoveDownloadFileFromFileTaskCommand(file.ToKey())
            );

            // Assert
            var retain = globalKeep || file != unkept;
            var plain = file.DownloadFilePath.RemoveReapTempSuffix();
            var expected = retain ? plain : file.DestinationFilePath;
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            result.Value.ShouldBe(new MovedDownloadFile(expected, sizeof(long)));
            (await fs.File.ReadAllBytesAsync(expected, CancellationToken)).ShouldBe(payloads[file.Id]);
            fs.File.Exists(file.DownloadFilePath).ShouldBeFalse();
            fs.File.Exists(retain ? file.DestinationFilePath : plain).ShouldBeFalse();
            (await db.GetDownloadStatusAsync(file.ToKey())).ShouldBe(DownloadStatus.MoveFinished);
        }
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldMoveOnlyDirectlyUnkeptTrackToDestination_WhenAlbumGenerationPreservesPerTrackKeepFlags()
    {
        // Arrange
        await SetupDatabase(52232, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var album = await dbContext
            .PlexMusicAlbums.Include(x => x.PlexArtist)
            .Include(x => x.Tracks)
            .SingleAsync(CancellationToken);
        var tracks = album.Tracks.OrderBy(x => x.Id).ToArray();
        var paths = Mock.Container.Resolve<IPathProvider>();
        var destinationRoot = paths.DefaultMusicDestinationFolder;
        destinationRoot.ShouldNotBe(paths.DefaultDownloadsDestinationFolder);

        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicAlbum,
                    SelectionKind = null,
                    PlexServerId = album.PlexServerId,
                    PlexLibraryId = album.PlexLibraryId,
                    MediaIds = [album.Id],
                    Qualities = [],
                    KeepCompletedInDownloadFolder = true,
                },
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicTrack,
                    SelectionKind = null,
                    PlexServerId = tracks[0].PlexServerId,
                    PlexLibraryId = tracks[0].PlexLibraryId,
                    MediaIds = [tracks[0].Id],
                    Qualities = [],
                    KeepCompletedInDownloadFolder = false,
                },
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicTrack,
                    SelectionKind = null,
                    PlexServerId = tracks[1].PlexServerId,
                    PlexLibraryId = tracks[1].PlexLibraryId,
                    MediaIds = [tracks[1].Id],
                    Qualities = [],
                    KeepCompletedInDownloadFolder = true,
                },
            ],
            customDestinationFolderPath: destinationRoot
        );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GenerateDownloadTaskMusicTracksCommand>(c => c.Request.DownloadMedias.Count > 0),
                    CancellationToken
                )
            )
            .Returns(
                async (ICommand<Result<DownloadTaskCreationReport>> command, CancellationToken ct) =>
                {
                    using var handlerContext = IDbContext;
                    return await new GenerateDownloadTaskMusicTracksCommandHandler(
                        Serilog.Log.Logger,
                        handlerContext
                    ).ExecuteAsync((GenerateDownloadTaskMusicTracksCommand)command, ct);
                }
            )
            .Verifiable(Times.Once());

        var generation = await new GenerateDownloadTaskMusicAlbumsCommandHandler(
            Serilog.Log.Logger,
            dbContext,
            executor.Object
        ).ExecuteAsync(new GenerateDownloadTaskMusicAlbumsCommand(request), CancellationToken);
        generation.IsSuccess.ShouldBeTrue();
        generation.Errors.Count.ShouldBe(0);
        generation.Value.ShouldBe(
            new DownloadTaskCreationReport
            {
                MusicAlbums = 1,
                MusicTracks = 2,
                RootTaskIds = generation.Value.RootTaskIds,
            }
        );
        generation.Value.RootTaskIds.ShouldBe([
            await dbContext.DownloadTaskMusicArtists.Select(x => x.Id).SingleAsync(CancellationToken),
        ]);
        executor.Verify();

        var generatedFiles = await dbContext
            .DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        generatedFiles.Length.ShouldBe(2);
        var aFile = generatedFiles.Single(x => x.PlexApiRatingKey == tracks[0].PlexApiRatingKey);
        var bFile = generatedFiles.Single(x => x.PlexApiRatingKey == tracks[1].PlexApiRatingKey);
        aFile.DirectoryMeta.DownloadRootPath.ShouldBe(paths.DefaultDownloadsDestinationFolder);
        aFile.DirectoryMeta.DestinationRootPath.ShouldBe(destinationRoot);
        aFile.DirectoryMeta.DownloadRootPath.ShouldNotBe(aFile.DirectoryMeta.DestinationRootPath);

        byte[] aBytes = [11, 12, 13, 14];
        byte[] bBytes = [21, 22, 23, 24];
        aFile.DataTotal = aBytes.Length;
        aFile.DownloadStatus = DownloadStatus.DownloadFinished;
        bFile.DataTotal = bBytes.Length;
        bFile.DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(aFile).State = EntityState.Modified;
        dbContext.Entry(bFile).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);

        SetupFileSystem(fs =>
        {
            fs.AddFile(aFile.DownloadFilePath, new MockFileData(aBytes));
            fs.AddFile(bFile.DownloadFilePath, new MockFileData(bBytes));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        executor = Mock.Mock<ICommandExecutor>();
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        executor
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == aFile.DownloadFilePath
                        && c.TargetPath == aFile.DestinationFilePath
                        && c.CurrentOffset == 0
                        && c.DataTotal == aBytes.Length
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var moveA = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(aFile.ToKey())
        );
        var moveB = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(bFile.ToKey())
        );

        // Assert
        moveA.IsSuccess.ShouldBeTrue();
        moveA.Errors.Count.ShouldBe(0);
        moveB.IsSuccess.ShouldBeTrue();
        moveB.Errors.Count.ShouldBe(0);
        moveA.Value.ShouldBe(new MovedDownloadFile(aFile.DestinationFilePath, aBytes.Length));
        moveB.Value.ShouldBe(new MovedDownloadFile(bFile.DownloadFilePath.RemoveReapTempSuffix(), bBytes.Length));
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(aFile.DestinationFilePath, CancellationToken)).ShouldBe(aBytes);
        fs.File.Exists(aFile.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(bFile.DownloadFilePath.RemoveReapTempSuffix(), CancellationToken)).ShouldBe(
            bBytes
        );
        fs.File.Exists(bFile.DownloadFilePath).ShouldBeFalse();
        fs.File.Exists(bFile.DestinationFilePath).ShouldBeFalse();

        var persisted = await dbContext
            .DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey)
            .ToArrayAsync(CancellationToken);
        persisted
            .Select(x =>
                (
                    x.Id,
                    x.ParentId,
                    x.PlexServerId,
                    x.PlexLibraryId,
                    x.PlexApiRatingKey,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.FileName
                )
            )
            .ShouldBe(
                generatedFiles
                    .OrderBy(x => x.PlexApiRatingKey)
                    .Select(x =>
                        (
                            x.Id,
                            x.ParentId,
                            x.PlexServerId,
                            x.PlexLibraryId,
                            x.PlexApiRatingKey,
                            x.PlexApiMediaId,
                            x.PlexApiPartId,
                            x.FileName
                        )
                    )
            );
        persisted
            .Select(x =>
                (
                    x.PlexApiRatingKey,
                    x.DownloadStatus,
                    x.DataTotal,
                    x.FileDataTransferred,
                    x.CurrentFileTransferBytesOffset,
                    x.Percentage,
                    x.TimeRemaining
                )
            )
            .ShouldBe(
                new (int, DownloadStatus, long, long, long, decimal, int)[]
                {
                    (
                        aFile.PlexApiRatingKey,
                        DownloadStatus.MoveFinished,
                        aBytes.Length,
                        aBytes.Length,
                        aBytes.Length,
                        100m,
                        0
                    ),
                    (
                        bFile.PlexApiRatingKey,
                        DownloadStatus.MoveFinished,
                        bBytes.Length,
                        bBytes.Length,
                        bBytes.Length,
                        100m,
                        0
                    ),
                }.OrderBy(x => x.Item1)
            );
        persisted.Single(x => x.Id == aFile.Id).DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBeFalse();
        persisted.Single(x => x.Id == bFile.Id).DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.Episode)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.PhotoImage)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldPersistExactPartialOffsetAndKeepSource_WhenRealCopyIsCancelled(PlexMediaType family)
    {
        // Arrange
        await SetupDatabase(52224, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 2 : 0;
            c.TvShowDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowSeasonDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowEpisodeDownloadTasksCount = family == PlexMediaType.Episode ? 2 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 2 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexPhotoLibraryCount = family == PlexMediaType.PhotoImage ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 2 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target;
        DownloadTaskFileBase control;
        switch (family)
        {
            case PlexMediaType.MusicTrack:
                var musicFiles = await dbContext
                    .DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken);
                target = musicFiles[0];
                control = musicFiles[1];
                break;
            case PlexMediaType.OtherVideos:
                var otherVideoFiles = await dbContext
                    .DownloadTaskOtherVideoFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken);
                target = otherVideoFiles[0];
                control = otherVideoFiles[1];
                break;
            case PlexMediaType.PhotoImage:
                var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
                var album = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(52224))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(52225)).Generate(2))
                    .Generate();
                foreach (var node in new DownloadTaskBase[] { album }.Concat(album.Files))
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(album);
                await dbContext.SaveChangesAsync(CancellationToken);
                var photos = album.Files.ToArray();
                target = photos[0];
                control = photos[1];
                break;
            default:
                var files =
                    family == PlexMediaType.Movie
                        ? (await dbContext.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken))
                            .Cast<DownloadTaskFileBase>()
                            .ToArray()
                        : (
                            await dbContext
                                .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
                                .ToListAsync(CancellationToken)
                        )
                            .Cast<DownloadTaskFileBase>()
                            .ToArray();
                target = files[0];
                control = files[1];
                break;
        }
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        target.DataTotal = 3 * 1024 * 1024;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        var content = new byte[target.DataTotal];
        new Random(13).NextBytes(content);
        byte[] controlBytes = [99, 100];
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(content));
            fs.AddFile(control.DownloadFilePath, new MockFileData(controlBytes));
        });
        var fs = Mock.Container.Resolve<IFileSystem>();
        using var cancellation = new CancellationTokenSource();
        Action cancel = cancellation.Cancel;
        var cancellationToken = cancellation.Token;
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var subjectCompleted = false;
        using var subscription = progress.Subscribe(updates.Add, _ => { }, () => subjectCompleted = true);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == target.DownloadFilePath
                        && c.TargetPath == target.DestinationFilePath
                        && c.CurrentOffset == 0
                        && c.DataTotal == content.Length
                    ),
                    cancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) =>
                    Mock.Create<MoveFileWithResumeCommandHandler>()
                        .ExecuteAsync(
                            c with
                            {
                                Progress = dto =>
                                {
                                    c.Progress(dto);
                                    cancel();
                                },
                            },
                            ct
                        )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var result = await Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>()
            .ExecuteAsync(new MoveDownloadFileFromFileTaskCommand(key, progress), cancellation.Token);

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        cancellation.IsCancellationRequested.ShouldBeTrue();
        (await fs.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(content);
        fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        var stage = Path.Combine(target.DestinationDirectory, $".{key.Id:N}.new.reaptemp");
        (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(content[..(1024 * 1024)]);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.Id.ShouldBe(target.Id);
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MovePaused);
        persisted.DirectoryMeta.MoveDestinationWasAbsent.ShouldBeTrue();
        persisted.FileDataTransferred.ShouldBe(1024 * 1024);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(0);
        persisted.Percentage.ShouldBe(100m / 3);
        var update = updates.ShouldHaveSingleItem();
        update.FileDataTransferred.ShouldBe(1024 * 1024);
        update.CurrentFileTransferBytesOffset.ShouldBe(0);
        update.TimeRemaining.ShouldBe(persisted.TimeRemaining);
        subjectCompleted.ShouldBeTrue();
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        retained.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        retained.FileDataTransferred.ShouldBe(0);
        retained.CurrentFileTransferBytesOffset.ShouldBe(0);
        (await fs.File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)).ShouldBe(controlBytes);
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.Count.ShouldBe(0);
        logs.Value.Select(x => x.Status)
            .ShouldBe([DownloadStatus.Moving, DownloadStatus.Moving, DownloadStatus.MovePaused]);
        var controlLogs = await dbContext.GetDownloadTaskLogsAsync(control.ToKey(), null, null, CancellationToken);
        controlLogs.IsSuccess.ShouldBeTrue();
        controlLogs.Errors.Count.ShouldBe(0);
        controlLogs.Value.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, false)]
    [Arguments(PlexMediaType.Episode, false)]
    [Arguments(PlexMediaType.MusicTrack, false)]
    [Arguments(PlexMediaType.PhotoImage, false)]
    [Arguments(PlexMediaType.OtherVideos, false)]
    [Arguments(PlexMediaType.Movie, true)]
    [Arguments(PlexMediaType.Episode, true)]
    [Arguments(PlexMediaType.MusicTrack, true)]
    [Arguments(PlexMediaType.PhotoImage, true)]
    [Arguments(PlexMediaType.OtherVideos, true)]
    [Arguments(PlexMediaType.Movie, true, true)]
    public async Task ShouldPersistMoveErrorAndPublishExactFailure_WhenSourceIsMissingOrIncomplete(
        PlexMediaType family,
        bool missing,
        bool retainInDownloads = false
    )
    {
        // Arrange
        await SetupDatabase(52225, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 2 : 0;
            c.TvShowDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowSeasonDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowEpisodeDownloadTasksCount = family == PlexMediaType.Episode ? 2 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 2 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexPhotoLibraryCount = family == PlexMediaType.PhotoImage ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 2 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target;
        DownloadTaskFileBase control;
        switch (family)
        {
            case PlexMediaType.MusicTrack:
                var musicFiles = await dbContext
                    .DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken);
                target = musicFiles[0];
                control = musicFiles[1];
                break;
            case PlexMediaType.OtherVideos:
                var otherVideoFiles = await dbContext
                    .DownloadTaskOtherVideoFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken);
                target = otherVideoFiles[0];
                control = otherVideoFiles[1];
                break;
            case PlexMediaType.PhotoImage:
                var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
                var album = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(52225))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(52226)).Generate(2))
                    .Generate();
                foreach (var node in new DownloadTaskBase[] { album }.Concat(album.Files))
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(album);
                await dbContext.SaveChangesAsync(CancellationToken);
                var photos = album.Files.ToArray();
                target = photos[0];
                control = photos[1];
                break;
            default:
                var files =
                    family == PlexMediaType.Movie
                        ? (await dbContext.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken))
                            .Cast<DownloadTaskFileBase>()
                            .ToArray()
                        : (
                            await dbContext
                                .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
                                .ToListAsync(CancellationToken)
                        )
                            .Cast<DownloadTaskFileBase>()
                            .ToArray();
                target = files[0];
                control = files[1];
                break;
        }
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        target.DataTotal = 8;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        target.DirectoryMeta.KeepCompletedInDownloadFolder = retainInDownloads;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        byte[] sourceBytes = [1, 2, 3, 4];
        byte[] previousDestination = [11, 12, 13, 14, 15, 16, 17, 18];
        byte[] controlBytes = [99, 100];
        SetupFileSystem(fs =>
        {
            if (!missing)
                fs.AddFile(target.DownloadFilePath, new MockFileData(sourceBytes));
            if (!missing || retainInDownloads)
                fs.AddFile(target.DestinationFilePath, new MockFileData(previousDestination));
            fs.AddFile(control.DownloadFilePath, new MockFileData(controlBytes));
        });
        var fs = Mock.Container.Resolve<IFileSystem>();
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == target.DownloadFilePath
                        && c.TargetPath == target.DestinationFilePath
                        && c.CurrentOffset == 0
                        && c.DataTotal == 8
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(missing ? Times.Never() : Times.Once());
        Result? notifiedResult = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.IsFailed && n.Result.Errors.Count == 1),
                    CancellationToken.None
                )
            )
            .Callback<IEvent, CancellationToken>((n, _) => notifiedResult = ((SendNotificationResult)n).Result)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        // Assert
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        notifiedResult.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveError);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(0);
        if (missing)
        {
            result.Errors.Single().Message.ShouldContain("Source file does not exist");
            fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
            fs.File.Exists(target.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeFalse();
            Mock.Mock<ICommandExecutor>()
                .Verify(
                    x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()),
                    Times.Never()
                );
        }
        else
            (await fs.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(sourceBytes);
        if (!missing || retainInDownloads)
            (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(
                previousDestination
            );
        else
            fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        retained.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        retained.CurrentFileTransferBytesOffset.ShouldBe(0);
        retained.FileDataTransferred.ShouldBe(0);
        (await fs.File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)).ShouldBe(controlBytes);
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.Count.ShouldBe(0);
        logs.Value.Select(x => x.Status)
            .ShouldBe(
                missing
                    ? new[] { DownloadStatus.MoveError, DownloadStatus.MoveError }
                    : [DownloadStatus.Moving, DownloadStatus.Moving, DownloadStatus.MoveError, DownloadStatus.MoveError]
            );
        logs.Value.Last().Message.ShouldBe(notifiedResult.ToString());
        var controlLogs = await dbContext.GetDownloadTaskLogsAsync(control.ToKey(), null, null, CancellationToken);
        controlLogs.IsSuccess.ShouldBeTrue();
        controlLogs.Errors.Count.ShouldBe(0);
        controlLogs.Value.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(DownloadTaskType.MovieData)]
    [Arguments(DownloadTaskType.EpisodeData)]
    [Arguments(DownloadTaskType.MusicTrackData)]
    [Arguments(DownloadTaskType.PhotoAsset)]
    [Arguments(DownloadTaskType.OtherVideoData)]
    public async Task ShouldReturnNotFoundWithoutSideEffects_WhenFileKeyDoesNotExist(DownloadTaskType type)
    {
        // Arrange
        await SetupDatabase(52226, c => c.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var control = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = new DownloadTaskKey
        {
            Id = Guid.Parse("8419b7bd-25a4-4b2a-9571-54e9d6042793"),
            Type = type,
            PlexServerId = control.PlexServerId,
            PlexLibraryId = control.PlexLibraryId,
        };
        (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldBeNull();
        SetupFileSystem(fs => fs.AddFile(control.DownloadFilePath, new MockFileData(new byte[] { 99, 100 })));
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        // Assert
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        retained.DownloadStatus.ShouldBe(control.DownloadStatus);
        retained.FileDataTransferred.ShouldBe(control.FileDataTransferred);
        (
            await Mock
                .Container.Resolve<IFileSystem>()
                .File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)
        ).ShouldBe(new byte[] { 99, 100 });
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldUseFreshProgressResourcesAndMoveBothFiles_WhenSameHandlerExecutesTwice(PlexMediaType family)
    {
        // Arrange
        await SetupDatabase(52227, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 2 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 2 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 2 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        var tasks = family switch
        {
            PlexMediaType.MusicTrack => (
                await dbContext
                    .DownloadTaskMusicTrackFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken)
            )
                .Cast<DownloadTaskFileBase>()
                .ToArray(),
            PlexMediaType.OtherVideos => (
                await dbContext
                    .DownloadTaskOtherVideoFiles.OrderBy(x => x.PlexApiRatingKey)
                    .ToArrayAsync(CancellationToken)
            )
                .Cast<DownloadTaskFileBase>()
                .ToArray(),
            _ => (await dbContext.DownloadTaskMovieFile.OrderBy(x => x.Id).ToListAsync(CancellationToken))
                .Cast<DownloadTaskFileBase>()
                .ToArray(),
        };
        var paths = Mock.Container.Resolve<IPathProvider>();
        foreach (var task in tasks)
        {
            task.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
            task.DirectoryMeta.DestinationRootPath = Path.Combine(
                paths.DefaultDownloadsDestinationFolder,
                "move-destination"
            );
            task.DataTotal = 4;
            task.DownloadStatus = DownloadStatus.DownloadFinished;
            dbContext.Entry(task).State = EntityState.Modified;
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        byte[][] contents =
        [
            [1, 2, 3, 4],
            [5, 6, 7, 8],
        ];
        SetupFileSystem(fs =>
        {
            for (var i = 0; i < tasks.Length; i++)
                fs.AddFile(tasks[i].DownloadFilePath, new MockFileData(contents[i]));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        tasks.Any(t => t.DownloadFilePath == c.SourcePath && t.DestinationFilePath == c.TargetPath)
                        && c.CurrentOffset == 0
                        && c.DataTotal == 4
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Exactly(2));
        var handler = Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>();
        var fs = Mock.Container.Resolve<IFileSystem>();

        // Act
        for (var i = 0; i < tasks.Length; i++)
        {
            using var progress = new Subject<IDownloadFileTransferProgress>();
            var updates = new List<IDownloadFileTransferProgress>();
            var subjectCompleted = false;
            using var subscription = progress.Subscribe(updates.Add, _ => { }, () => subjectCompleted = true);
            var result = await handler.ExecuteAsync(
                new MoveDownloadFileFromFileTaskCommand(tasks[i].ToKey(), progress),
                CancellationToken
            );
            // Assert
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            (await fs.File.ReadAllBytesAsync(tasks[i].DestinationFilePath, CancellationToken)).ShouldBe(contents[i]);
            fs.File.Exists(tasks[i].DownloadFilePath).ShouldBeFalse();
            var persisted = (await dbContext.GetDownloadTaskFileAsync(tasks[i].ToKey(), CancellationToken))!;
            persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveFinished);
            persisted.FileDataTransferred.ShouldBe(4);
            persisted.CurrentFileTransferBytesOffset.ShouldBe(4);
            persisted.Percentage.ShouldBe(100);
            updates.ShouldHaveSingleItem().FileDataTransferred.ShouldBe(4);
            subjectCompleted.ShouldBeTrue();
            if (i == 0)
            {
                var next = (await dbContext.GetDownloadTaskFileAsync(tasks[1].ToKey(), CancellationToken))!;
                next.DownloadStatus.ShouldBe(DownloadStatus.DownloadFinished);
                next.FileDataTransferred.ShouldBe(0);
                (await fs.File.ReadAllBytesAsync(tasks[1].DownloadFilePath, CancellationToken)).ShouldBe(contents[1]);
                fs.File.Exists(tasks[1].DestinationFilePath).ShouldBeFalse();
                var logs = await dbContext.GetDownloadTaskLogsAsync(tasks[1].ToKey(), null, null, CancellationToken);
                logs.IsSuccess.ShouldBeTrue();
                logs.Value.ShouldBeEmpty();
            }
        }
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(DownloadStatus.Moving)]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.Restarting)]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.Deleted)]
    [Arguments(DownloadStatus.MovePaused)]
    public async Task ShouldPreservePublishedBytesWithoutReportingSuccess_WhenMoveFinishedIsNotSaved(
        DownloadStatus status
    )
    {
        await SetupDatabase(52229, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var target = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        target.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        byte[] bytes = [10, 20, 30, 40];
        target.DataTotal = target.DataReceived = bytes.Length;
        target.FileDataTransferred = target.CurrentFileTransferBytesOffset = 0;
        db.Entry(target).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        SetupFileSystem(fs => fs.AddFile(target.DownloadFilePath, new MockFileData(bytes)));
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), CancellationToken))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (command, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        using var realDispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        Func<
            DownloadTaskKey,
            DownloadStatus,
            long,
            DownloadStatus,
            CancellationToken,
            Result?,
            Task<(bool Committed, Result Outcome)>
        > changeStatus = realDispatcher.TryChangeStatusAsync;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        var interrupted = status != DownloadStatus.Moving;
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns<Guid>(realDispatcher.GetLifecycleRevision)
            .Verifiable(Times.Exactly(interrupted ? 2 : 3));
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.DownloadFinished,
                    0L,
                    DownloadStatus.Moving,
                    CancellationToken
                )
            )
            .Returns(changeStatus)
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Moving,
                    1L,
                    DownloadStatus.MoveFinished,
                    CancellationToken.None
                )
            )
            .Returns(async () =>
            {
                (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Moving);
                if (!interrupted)
                    return (false, Result.Ok());
                if (status == DownloadStatus.Deleted)
                    (
                        await db.DownloadTaskMovieFile.Where(x => x.Id == key.Id).ExecuteDeleteAsync(CancellationToken)
                    ).ShouldBe(1);
                else
                    (await db.SetDownloadStatus(key, status)).ShouldBe(1);
                return await changeStatus(
                    key,
                    DownloadStatus.Moving,
                    1L,
                    DownloadStatus.MoveFinished,
                    CancellationToken.None,
                    null
                );
            })
            .Verifiable(Times.Once());
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    DownloadStatus.Moving,
                    1L,
                    DownloadStatus.MoveError,
                    CancellationToken.None,
                    It.IsNotNull<Result>()
                )
            )
            .Returns<DownloadTaskKey, DownloadStatus, long, DownloadStatus, CancellationToken, Result?>(
                realDispatcher.TryChangeStatusAsync
            )
            .Verifiable(interrupted ? Times.Never() : Times.Once());
        Result? notification = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Callback<IEvent, CancellationToken>(
                (message, _) => notification = ((SendNotificationResult)message).Result
            )
            .Returns(Task.CompletedTask)
            .Verifiable(interrupted ? Times.Never() : Times.Once());
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(interrupted);
        result.Errors.Count.ShouldBe(1);
        if (interrupted)
            notification.ShouldBeNull();
        else
        {
            result.Errors.Single().Message.ShouldBe($"Could not persist MoveFinished for download task {key.Id}");
            notification.ShouldNotBeNull().Errors.Single().ShouldBeSameAs(result.Errors.Single());
        }
        var fs = Mock.Container.Resolve<IFileSystem>();
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(bytes);
        var saved = await db.GetDownloadTaskFileAsync(key, CancellationToken);
        if (status == DownloadStatus.Deleted)
            saved.ShouldBeNull();
        else
        {
            saved.ShouldNotBeNull().DownloadStatus.ShouldBe(interrupted ? status : DownloadStatus.MoveError);
            (saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe((4L, 4L));
            (saved.FileTransferSpeed, saved.TimeRemaining).ShouldBe((0L, 0));
        }
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        dispatcher.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, false)]
    [Arguments(PlexMediaType.MusicTrack, false)]
    [Arguments(PlexMediaType.OtherVideos, false)]
    [Arguments(PlexMediaType.Movie, true)]
    [Arguments(PlexMediaType.MusicTrack, true)]
    [Arguments(PlexMediaType.OtherVideos, true)]
    [Arguments(PlexMediaType.Movie, true, true)]
    [Arguments(PlexMediaType.Movie, false, false, true)]
    [Arguments(PlexMediaType.Movie, true, false, true)]
    [Arguments(PlexMediaType.Movie, false, false, true, true)]
    [Arguments(PlexMediaType.Movie, true, true, true, true)]
    public async Task ShouldCompleteSubjectPersistTerminalStateAndPreserveBytes_WhenMovingStatusDispatchFails(
        PlexMediaType family,
        bool cancelled,
        bool staged = false,
        bool returnsFailure = false,
        bool committed = false
    )
    {
        // Arrange
        await SetupDatabase(52228, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target = family switch
        {
            PlexMediaType.MusicTrack => await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken),
            PlexMediaType.OtherVideos => await dbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken),
            _ => await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken),
        };
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        target.DataTotal = target.DataReceived = staged ? 8 : 4;
        target.DownloadStatus = staged ? DownloadStatus.AutoMovePaused : DownloadStatus.DownloadFinished;
        target.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        var checkpoint = staged ? 3L : 0L;
        target.FileDataTransferred = checkpoint;
        target.TimeRemaining = 123;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        byte[] bytes = staged ? [1, 2, 3, 4, 5, 6, 7, 8] : [1, 2, 3, 4];
        byte[] previous = [8, 7, 6, 5, 4, 3, 2, 1];
        byte[] unverified = [1, 2, 3, 4, 5, 6, 7, 99];
        var stage = Path.Combine(
            target.DestinationDirectory,
            $".{key.Id:N}{FilePathExtensions.TempDownloadFileSuffix}"
        );
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(bytes));
            if (staged)
            {
                fs.AddFile(target.DestinationFilePath, new MockFileData(previous));
                fs.AddFile(stage, new MockFileData(unverified));
            }
        });
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        using var realDispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        Func<
            DownloadTaskKey,
            DownloadStatus,
            long,
            DownloadStatus,
            CancellationToken,
            Result?,
            Task<(bool Committed, Result Outcome)>
        > changeStatus = realDispatcher.TryChangeStatusAsync;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        var before = target.DownloadStatus;
        dispatcher.Setup(x => x.GetLifecycleRevision(key.Id)).Returns(0L).Verifiable(Times.Exactly(2));
        Exception failure = cancelled
            ? new OperationCanceledException("moving dispatch cancelled")
            : new InvalidOperationException("moving dispatch failed");
        var admission = dispatcher.Setup(x =>
            x.TryChangeStatusAsync(key, before, 0L, DownloadStatus.Moving, CancellationToken)
        );
        if (returnsFailure)
            admission
                .Returns(async () =>
                {
                    if (committed)
                    {
                        var claim = await changeStatus(key, before, 0L, DownloadStatus.Moving, CancellationToken, null);
                        (claim.Committed, claim.Outcome.IsSuccess, claim.Outcome.Errors.Count).ShouldBe(
                            (true, true, 0)
                        );
                    }
                    return (committed, Result.Fail(new ExceptionalError(failure)));
                })
                .Verifiable(Times.Once());
        else
            admission.ThrowsAsync(failure).Verifiable(Times.Once());
        var terminal = cancelled ? DownloadStatus.MovePaused : DownloadStatus.MoveError;
        var expected = committed ? DownloadStatus.Moving : before;
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(
                    key,
                    expected,
                    committed ? 1L : 0L,
                    terminal,
                    CancellationToken.None,
                    It.Is<Result?>(error => (error == null) == cancelled)
                )
            )
            .Returns<DownloadTaskKey, DownloadStatus, long, DownloadStatus, CancellationToken, Result?>(
                realDispatcher.TryChangeStatusAsync
            )
            .Verifiable(Times.Once());
        Result? notification = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Callback<IEvent, CancellationToken>(
                (message, _) => notification = ((SendNotificationResult)message).Result
            )
            .Returns(Task.CompletedTask)
            .Verifiable(cancelled ? Times.Never() : Times.Once());
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var subjectCompleted = false;
        using var subscription = progress.Subscribe(updates.Add, _ => { }, () => subjectCompleted = true);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        if (returnsFailure || !cancelled)
            result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        if (cancelled)
            notification.ShouldBeNull();
        else
            notification.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.DownloadStatus.ShouldBe(cancelled ? DownloadStatus.MovePaused : DownloadStatus.MoveError);
        persisted.DirectoryMeta.MoveDestinationWasAbsent.ShouldBe(!staged);
        if (cancelled)
            persisted.TimeRemaining.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(checkpoint);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(0);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        if (staged)
        {
            (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(previous);
            (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(unverified);
        }
        else
            fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        if (cancelled)
        {
            var update = updates.ShouldHaveSingleItem();
            update.FileDataTransferred.ShouldBe(checkpoint);
            update.CurrentFileTransferBytesOffset.ShouldBe(0);
            update.TimeRemaining.ShouldBe(0);
        }
        else
            updates.ShouldBeEmpty();
        subjectCompleted.ShouldBeTrue();
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.ShouldBeEmpty();
        var expectedLogs = new List<DownloadStatus> { DownloadStatus.Moving };
        if (committed)
            expectedLogs.Add(DownloadStatus.Moving);
        expectedLogs.Add(terminal);
        if (!cancelled)
            expectedLogs.Add(DownloadStatus.MoveError);
        logs.Value.Select(x => x.Status).ShouldBe(expectedLogs);
        logs.Value.Last()
            .Message.ShouldBe(
                cancelled
                    ? $"Download {target.FileName} transitioned to status: {DownloadStatus.MovePaused}"
                    : notification!.ToString()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Arguments(true, true)]
    public async Task ShouldKeepTheNewPauseAndBothFiles_WhenResumeLosesItsClaim(bool keep, bool staged = false)
    {
        // Arrange
        await SetupDatabase(52241, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        byte[] source = [11, 23, 37, 41];
        task.DownloadStatus = DownloadStatus.MovePaused;
        task.DataTotal = task.DataReceived = source.Length;
        task.CurrentFileTransferBytesOffset = staged ? 0 : 2;
        task.FileDataTransferred = 2;
        task.DirectoryMeta.KeepCompletedInDownloadFolder = keep;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var plain = task.DownloadFilePath.RemoveReapTempSuffix();
        plain.ShouldNotBe(task.DestinationFilePath);
        var stage = Path.Combine(task.DestinationDirectory, $".{key.Id:N}.reaptemp");
        SetupFileSystem(fs =>
        {
            fs.AddFile(task.DownloadFilePath, new MockFileData(source));
            fs.AddFile(task.DestinationFilePath, new MockFileData(source[..2]));
            if (staged)
                fs.AddFile(stage, new MockFileData(source[..2]));
        });
        using var real = Mock.Create<DownloadTaskUpdateDispatcher>();
        Func<
            DownloadTaskKey,
            DownloadStatus,
            long,
            DownloadStatus,
            CancellationToken,
            Result?,
            Task<(bool Committed, Result Outcome)>
        > changeStatus = real.TryChangeStatusAsync;
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        dispatcher
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns<Guid>(real.GetLifecycleRevision)
            .Verifiable(Times.Once());
        var claim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher
            .Setup(x =>
                x.TryChangeStatusAsync(key, DownloadStatus.MovePaused, 0L, DownloadStatus.Moving, CancellationToken)
            )
            .Returns(async () =>
            {
                claim.SetResult();
                await resume.Task.WaitAsync(CancellationToken);
                return await changeStatus(
                    key,
                    DownloadStatus.MovePaused,
                    0L,
                    DownloadStatus.Moving,
                    CancellationToken,
                    null
                );
            })
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);

        // Act
        var pending = TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key)
            {
                ExpectedStatus = DownloadStatus.MovePaused,
                ResumeRevision = 0L,
            }
        );
        try
        {
            await claim.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            await real.OnStatusChangedAsync(key, DownloadStatus.MovePaused, CancellationToken);
        }
        finally
        {
            resume.TrySetResult();
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        // Assert
        (result.IsFailed, result.IsCancelled, result.Errors.Count).ShouldBe((true, true, 1));
        real.GetLifecycleRevision(key.Id).ShouldBe(1L);
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, DownloadStatus.MovePaused, 4L, 2L, staged ? 0L : 2L));
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(source);
        (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(source[..2]);
        if (staged)
            (await file.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(source[..2]);
        file.Exists(plain).ShouldBeFalse();
        using var released = Mock.Container.Resolve<DownloadOutputPaths>().TryReservePartial(task.DownloadFilePath);
        released.ShouldNotBeNull();
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("cancelled", DownloadStatus.Stopped)]
    [Arguments("failed", DownloadStatus.Restarting)]
    [Arguments("published", DownloadStatus.Queued)]
    public async Task ShouldRejectLateTransferWrites_WhenStopResetsProgressDuringCopy(
        string outcome,
        DownloadStatus winner
    )
    {
        // Arrange
        await SetupDatabase(52242, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        byte[] bytes = [11, 23, 37, 41];
        task.DataReceived = task.DataTotal = bytes.Length;
        task.FileDataTransferred = task.CurrentFileTransferBytesOffset = 2;
        task.DownloadStatus = DownloadStatus.AutoMovePaused;
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        SetupFileSystem(fs =>
        {
            fs.AddFile(task.DownloadFilePath, new MockFileData(bytes));
            fs.AddFile(task.DestinationFilePath, new MockFileData(bytes[..2]));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var copy = new TaskCompletionSource<MoveFileWithResumeCommand>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var release = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == task.DownloadFilePath
                        && c.TargetPath == task.DestinationFilePath
                        && c.CurrentOffset == 2
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (command, _) =>
                {
                    copy.SetResult(command);
                    return release.Task;
                }
            )
            .Verifiable(Times.Once());
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        // Act
        var pending = TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );
        try
        {
            var command = await copy.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.Moving);
            var moved = outcome switch
            {
                "published" => await Mock.Create<MoveFileWithResumeCommandHandler>()
                    .ExecuteAsync(command, CancellationToken),
                "failed" => Result.Fail("copy failed"),
                _ => ResultExtensions.TaskIsCancelled("copy"),
            };
            if (outcome == "published")
                (moved.IsSuccess, moved.Errors.Count).ShouldBe((true, 0));
            var reset = await db.ResetDownloadTaskProgress(key, DownloadStatus.Stopped, CancellationToken);
            (reset.IsSuccess, reset.Errors.Count).ShouldBe((true, 0));
            if (winner != DownloadStatus.Stopped)
                (await db.SetDownloadStatus(key, winner)).ShouldBe(1);
            release.SetResult(moved);
        }
        finally
        {
            release.TrySetCanceled(CancellationToken);
        }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        // Assert
        (result.IsFailed, result.IsCancelled, result.Errors.Count).ShouldBe((true, true, 1));
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset,
            saved.Percentage
        ).ShouldBe((key, winner, 0L, 0L, 0L, 0m));
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(task.DownloadFilePath).ShouldBe(outcome != "published");
        if (outcome != "published")
            (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(
            outcome == "published" ? bytes : bytes[..2]
        );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotWriteTransferState_WhenCancelledWhileWaitingForTheDownloadWriter(bool stopped)
    {
        // Arrange
        await SetupDatabase(52243, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DownloadStatus = DownloadStatus.DownloadFinished;
        task.DataReceived = task.DataTotal = 4;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = 2;
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        byte[] bytes = [2, 4, 6, 8];
        SetupFileSystem(fs => fs.AddFile(task.DownloadFilePath, new MockFileData(bytes)));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        using var writer = await outputs.TryReserveAsync(db, task, CancellationToken);
        writer.ShouldNotBeNull();
        using var interruption = new CancellationTokenSource();
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Mock<IDownloadManagerSettings>()
            .SetupGet(x => x.KeepCompletedInDownloadFolder)
            .Callback(() => loaded.SetResult())
            .Returns(false)
            .Verifiable(Times.Once());

        // Act
        // The command harness supplies the test token; this interruption must cancel only the waiting move.
        var pending = Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>()
            .ExecuteAsync(
                new MoveDownloadFileFromFileTaskCommand(key, progress)
                {
                    ExpectedStatus = DownloadStatus.DownloadFinished,
                },
                interruption.Token
            );
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
        pending.IsCompleted.ShouldBeFalse();
        if (stopped)
        {
            var reset = await db.ResetDownloadTaskProgress(key, DownloadStatus.Stopped, CancellationToken);
            (reset.IsSuccess, reset.Errors.Count).ShouldBe((true, 0));
        }
        await interruption.CancelAsync();
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);

        // Assert
        (result.IsFailed, result.IsCancelled, result.Errors.Count).ShouldBe((true, true, 1));
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe(
            stopped ? (key, DownloadStatus.Stopped, 0L, 0L, 0L) : (key, DownloadStatus.DownloadFinished, 4L, 2L, 2L)
        );
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        Mock.Mock<IDownloadManagerSettings>().Verify();
        outputs.TryReservePartial(task.DownloadFilePath).ShouldBeNull();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        file.Exists(task.DestinationFilePath).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("in-place", 3)]
    [Arguments("in-place", 9)]
    [Arguments("keep", 3)]
    [Arguments("keep", 9)]
    [Arguments("paused", 3)]
    [Arguments("auto-paused", 8)]
    [Arguments("retry", 3)]
    [Arguments("retry", 8)]
    [Arguments("retry-ahead", 6)]
    [Arguments("retry-ahead", 8)]
    [Arguments("retry-ahead", 9)]
    public async Task ShouldPreserveBothFilesAndReportMoveError_WhenRenameOrResumeIsUnsafe(string strategy, int length)
    {
        await SetupDatabase(52233, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var root = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DownloadRootPath = root;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(
            root,
            strategy == "in-place" ? "Movies" : "move-destination"
        );
        task.DirectoryMeta.KeepCompletedInDownloadFolder = strategy == "keep";
        task.DataTotal = 8;
        task.DownloadStatus = strategy switch
        {
            "paused" => DownloadStatus.MovePaused,
            "auto-paused" => DownloadStatus.AutoMovePaused,
            "retry" or "retry-ahead" => DownloadStatus.MoveError,
            _ => DownloadStatus.DownloadFinished,
        };
        var resume = task.DownloadStatus != DownloadStatus.DownloadFinished;
        var offset = strategy switch
        {
            "retry-ahead" => 3,
            "paused" or "auto-paused" or "retry" => length,
            _ => 0,
        };
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = offset;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var finalPath = strategy == "keep" ? task.DownloadFilePath.RemoveReapTempSuffix() : task.DestinationFilePath;
        if (strategy == "in-place")
            finalPath.ShouldBe(task.DownloadFilePath.RemoveReapTempSuffix());
        var source = Enumerable.Range(1, resume ? 8 : length).Select(x => (byte)x).ToArray();
        var existing = Enumerable.Range(1, resume ? length : 8).Select(x => (byte)x).ToArray();
        existing[^1] = 99;
        SetupFileSystem(fs =>
        {
            fs.AddFile(task.DownloadFilePath, new MockFileData(source));
            fs.AddFile(finalPath, new MockFileData(existing));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == task.DownloadFilePath
                        && c.TargetPath == finalPath
                        && c.CurrentOffset == offset
                        && c.DataTotal == 8
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(resume && length <= task.DataTotal ? Times.Once() : Times.Never());
        Result? notified = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Callback<IEvent, CancellationToken>((message, _) => notified = ((SendNotificationResult)message).Result)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(resume ? finalPath : task.DownloadFilePath);
        notified.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        var persisted = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        persisted.Id.ShouldBe(key.Id);
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveError);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(offset);
        persisted.FileDataTransferred.ShouldBe(offset);
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(source);
        (await file.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(existing);
        if (strategy == "keep")
            file.Exists(task.DestinationFilePath).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    public async Task ShouldRetryFromLastFlushedPrefix_WhenFinalBufferedWriteFailsToFlush()
    {
        // Arrange
        await SetupDatabase(52236, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        const int prefix = 1_048_576;
        var content = new byte[prefix + 3];
        content[0] = 17;
        content[prefix - 1] = 23;
        content[^1] = 42;
        task.DownloadStatus = DownloadStatus.DownloadFinished;
        task.DataReceived = task.DataTotal = content.Length;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = 0;
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var source = task.DownloadFilePath;
        var target = task.DestinationFilePath;
        var stage = Path.Combine(task.DestinationDirectory, $".{key.Id:N}.new.reaptemp");
        SetupFileSystem(fs => fs.AddFile(source, new MockFileData(content)));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        var fs = (MockFileSystem)Mock.Container.Resolve<IFileSystem>();
        var failure = new IOException("Buffered write could not be flushed");
        var file = new Mock<IFile>(MockBehavior.Strict);
        file.SetupGet(x => x.FileSystem).Returns(fs);
        file.Setup(x => x.Exists(stage)).Returns(() => fs.File.Exists(stage));
        file.Setup(x => x.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            .Returns(() => fs.File.OpenRead(source));
        file.Setup(x => x.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            .Returns(() =>
            {
                var stream = new Mock<MockFileStream>(
                    fs,
                    stage,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read,
                    FileOptions.None
                )
                {
                    CallBase = true,
                };
                // The final three bytes are accepted into a buffer but never reach the file.
                var pending = false;
                stream
                    .Setup(x => x.WriteAsync(It.IsAny<byte[]>(), 0, 3, CancellationToken))
                    .Callback(() => pending = true)
                    .Returns(Task.CompletedTask);
                stream
                    .Setup(x => x.FlushAsync(It.IsAny<CancellationToken>()))
                    .Returns(() => pending ? Task.FromException(failure) : Task.CompletedTask);
                return stream.Object;
            });
        var copy = new MoveFileWithResumeCommandHandler(Mock.Container.Resolve<ILogger>(), file.Object);
        var offsets = new List<long>();
        var progress = new List<long>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), CancellationToken))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (command, token) =>
                {
                    offsets.Add(command.CurrentOffset);
                    var handler = offsets.Count == 1 ? copy : Mock.Create<MoveFileWithResumeCommandHandler>();
                    return handler.ExecuteAsync(
                        command with
                        {
                            Progress = update =>
                            {
                                progress.Add(update.Transferred);
                                command.Progress(update with { FileTransferSpeed = 1 });
                            },
                        },
                        token
                    );
                }
            );
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.HasException<IOException>()),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        offsets.ShouldBe([0L]);
        progress.ShouldBe([prefix]);
        var failed = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (
            failed.ToKey(),
            failed.DownloadStatus,
            failed.CurrentFileTransferBytesOffset,
            failed.FileDataTransferred
        ).ShouldBe((key, DownloadStatus.MoveError, 0L, (long)prefix));
        failed.DirectoryMeta.MoveDestinationWasAbsent.ShouldBeTrue();
        (failed.FileTransferSpeed, failed.TimeRemaining).ShouldBe((0L, 0));
        var snapshot = await IDbContext.GetDownloadSnapshotByServerAsync(key.PlexServerId, CancellationToken);
        var movie = snapshot.Single().Downloads.Single();
        var leaf = movie.Children.Single();
        (movie.Id, leaf.Id).ShouldBe((task.ParentId, task.Id));
        foreach (var row in new[] { movie, leaf })
        {
            (row.Status, row.DownloadSpeed, row.TimeRemaining).ShouldBe((DownloadStatus.MoveError, 0L, 0));
            row.Percentage.ShouldBe(DataFormat.GetPercentage(prefix, content.Length));
        }
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(content[..prefix]);
        fs.File.Exists(target).ShouldBeFalse();
        file.Verify(x => x.Delete(It.IsAny<string>()), Times.Never());
        file.Verify(x => x.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never());

        var retry = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.ShouldBeEmpty();
        retry.Value.ShouldBe(new MovedDownloadFile(target, content.Length));
        offsets.ShouldBe([0L, prefix]);
        progress.ShouldBe([prefix, content.LongLength]);
        fs.File.Exists(source).ShouldBeFalse();
        fs.File.Exists(stage).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(target, CancellationToken)).ShouldBe(content);
        var finished = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (
            finished.ToKey(),
            finished.DownloadStatus,
            finished.CurrentFileTransferBytesOffset,
            finished.FileDataTransferred
        ).ShouldBe((key, DownloadStatus.MoveFinished, content.LongLength, content.LongLength));
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldResumeFromOnlyCommittedBytes_WhenCancellationRacesAWrite(bool writeCompleted)
    {
        // Arrange
        await SetupDatabase(52235, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        byte[] content = [1, 3, 5, 7, 9, 11, 13, 15];
        const int offset = 3;
        task.DownloadStatus = DownloadStatus.MovePaused;
        task.DataReceived = task.DataTotal = content.Length;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = offset;
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var source = task.DownloadFilePath;
        var target = task.DestinationFilePath;
        SetupFileSystem(fs =>
        {
            fs.AddFile(source, new MockFileData(content));
            fs.AddFile(target, new MockFileData(content[..offset]));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var fs = (MockFileSystem)Mock.Container.Resolve<IFileSystem>();
        var file = new Mock<IFile>(MockBehavior.Strict);
        file.SetupGet(x => x.FileSystem).Returns(fs);
        file.Setup(x => x.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            .Returns(() => fs.File.OpenRead(source));
        using var cancellation = new CancellationTokenSource();
        var interruptToken = cancellation.Token;
        Action cancel = cancellation.Cancel;
        var stream = new Mock<MockFileStream>(
            fs,
            target,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.Read,
            FileOptions.None
        )
        {
            CallBase = true,
        };
        stream
            .Setup(x => x.WriteAsync(It.IsAny<byte[]>(), 0, content.Length - offset, interruptToken))
            .Returns(
                async (byte[] buffer, int start, int count, CancellationToken token) =>
                {
                    // The uncancelled write calls the backing stream, not this token-specific setup.
                    if (writeCompleted)
                        await stream.Object.WriteAsync(buffer, start, count, CancellationToken.None);
                    cancel();
                    if (!writeCompleted)
                        await Task.FromCanceled(token);
                }
            );
        file.Setup(x => x.Open(target, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)).Returns(stream.Object);
        var copy = new MoveFileWithResumeCommandHandler(Mock.Container.Resolve<ILogger>(), file.Object);
        var progress = new List<MoveFileTransferProgressDTO>();
        var offsets = new List<long>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (command, token) =>
                {
                    offsets.Add(command.CurrentOffset);
                    var handler = token == interruptToken ? copy : Mock.Create<MoveFileWithResumeCommandHandler>();
                    return handler.ExecuteAsync(
                        command with
                        {
                            Progress = update =>
                            {
                                progress.Add(update);
                                command.Progress(update);
                            },
                        },
                        token
                    );
                }
            );
        var move = Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>();

        // Act
        var interrupted = await move.ExecuteAsync(new MoveDownloadFileFromFileTaskCommand(key), interruptToken);

        // Assert
        cancellation.IsCancellationRequested.ShouldBeTrue();
        interrupted.IsCancelled.ShouldBeTrue();
        interrupted
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeAssignableTo<OperationCanceledException>();
        offsets.ShouldBe([offset]);
        file.Verify(x => x.Delete(It.IsAny<string>()), Times.Never());
        file.Verify(x => x.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        var committed = writeCompleted ? content.Length : offset;
        if (writeCompleted)
        {
            var update = progress.ShouldHaveSingleItem();
            (update.Transferred, update.DataTotal).ShouldBe((content.LongLength, content.LongLength));
            update.FileTransferSpeed.ShouldBeGreaterThanOrEqualTo(0);
        }
        else
            progress.ShouldBeEmpty();
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(target, CancellationToken)).ShouldBe(content[..committed]);
        var paused = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (
            paused.ToKey(),
            paused.DownloadStatus,
            paused.CurrentFileTransferBytesOffset,
            paused.FileDataTransferred
        ).ShouldBe((key, DownloadStatus.MovePaused, (long)committed, (long)committed));
        (paused.FileTransferSpeed, paused.TimeRemaining).ShouldBe((0L, 0));

        var resumed = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        resumed.IsSuccess.ShouldBeTrue();
        resumed.Errors.ShouldBeEmpty();
        resumed.Value.ShouldBe(new MovedDownloadFile(target, content.Length));
        offsets.ShouldBe([offset, committed]);
        progress.ShouldHaveSingleItem().Transferred.ShouldBe(content.Length);
        fs.File.Exists(source).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(target, CancellationToken)).ShouldBe(content);
        var completed = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (
            completed.ToKey(),
            completed.DownloadStatus,
            completed.CurrentFileTransferBytesOffset,
            completed.FileDataTransferred
        ).ShouldBe((key, DownloadStatus.MoveFinished, content.LongLength, content.LongLength));
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPersistOnlyVerifiedBytes_WhenResumedMoveIsInterruptedAgain(bool cancelAfterVerification)
    {
        await SetupDatabase(52235, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var root = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DownloadRootPath = root;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(root, "move-destination");
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        byte[] content = [1, 2, 3, 4, 5, 6, 7, 8];
        var destination = cancelAfterVerification ? content[..6] : content;
        task.DataTotal = task.DataReceived = content.Length;
        task.DownloadStatus = DownloadStatus.MoveError;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = 3;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        SetupFileSystem(fs =>
        {
            fs.AddFile(task.DownloadFilePath, new MockFileData(content));
            fs.AddFile(task.DestinationFilePath, new MockFileData(destination));
            if (!cancelAfterVerification)
                fs.File.SetAttributes(task.DownloadFilePath, FileAttributes.ReadOnly);
        });
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        Action cancel = cts.Cancel;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), token))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (command, ct) =>
                    Mock.Create<MoveFileWithResumeCommandHandler>()
                        .ExecuteAsync(
                            command with
                            {
                                Progress = p =>
                                {
                                    command.Progress(p);
                                    if (cancelAfterVerification)
                                        cancel();
                                },
                            },
                            ct
                        )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(cancelAfterVerification ? Times.Never() : Times.Once());

        var result = await Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>()
            .ExecuteAsync(new MoveDownloadFileFromFileTaskCommand(key), token);

        result.IsCancelled.ShouldBe(cancelAfterVerification);
        result.Errors.Count.ShouldBe(cancelAfterVerification ? 1 : 2);
        if (!cancelAfterVerification)
            result.Errors.ShouldContain(x =>
                x.Message == $"Failed to delete source file after move: {task.DownloadFilePath}"
            );
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken))!;
        saved.DownloadStatus.ShouldBe(cancelAfterVerification ? DownloadStatus.MovePaused : DownloadStatus.MoveError);
        saved.CurrentFileTransferBytesOffset.ShouldBe(destination.Length);
        saved.FileDataTransferred.ShouldBe(destination.Length);
        saved.FileTransferSpeed.ShouldBe(0);
        saved.TimeRemaining.ShouldBe(0);
        saved.Percentage.ShouldBe(cancelAfterVerification ? 75 : 100);
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(destination);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments("during-copy")]
    [Arguments("during-pause")]
    [Arguments("before-write")]
    [Arguments("zero-after-restart")]
    [Arguments("missing-stage")]
    [Arguments("longer-destination")]
    public async Task ShouldPreserveLateDestinationAcrossRetriesUntilRemoved(string scenario)
    {
        await SetupDatabase(52235, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var root = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DownloadRootPath = root;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(root, "move-destination");
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        byte[] content = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] other = [8, 7, 6, 5, 4, 3, 2, 1];
        task.DataTotal = task.DataReceived = content.Length;
        var fresh = scenario is "during-copy" or "before-write";
        var missingStage =
            scenario is "before-write" or "zero-after-restart" or "missing-stage" or "longer-destination";
        if (scenario == "longer-destination")
            other = [.. content, 99];
        task.DownloadStatus = fresh ? DownloadStatus.DownloadFinished : DownloadStatus.Moving;
        task.DirectoryMeta.MoveDestinationWasAbsent = !fresh;
        task.FileDataTransferred = scenario is "missing-stage" or "longer-destination" ? 3 : 0;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var stage = Path.Combine(task.DestinationDirectory, $".{key.Id:N}.new.reaptemp");
        SetupFileSystem(fs =>
        {
            fs.AddFile(task.DownloadFilePath, new MockFileData(content));
            if (!fresh)
                fs.AddFile(task.DestinationFilePath, new MockFileData(other));
            if (scenario == "during-pause")
                fs.AddFile(stage, new MockFileData(content[..3]));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        if (!fresh)
        {
            var recovered = await Mock.Create<RecoverInterruptedDownloadsCommandHandler>()
                .ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);
            (recovered.IsSuccess, recovered.Errors.Count).ShouldBe((true, 0));
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.AutoMovePaused);
        }
        var file = Mock.Container.Resolve<IFile>();
        var offsets = new List<long>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), CancellationToken))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (move, ct) =>
                {
                    offsets.Add(move.CurrentOffset);
                    if (scenario == "before-write" && offsets.Count == 1)
                        return Mock.Create<MoveFileWithResumeCommandHandler>()
                            .ExecuteAsync(move, new CancellationToken(canceled: true));
                    return Mock.Create<MoveFileWithResumeCommandHandler>()
                        .ExecuteAsync(
                            move with
                            {
                                Progress = progress =>
                                {
                                    move.Progress(progress);
                                    if (scenario == "during-copy" && offsets.Count == 1)
                                        file.WriteAllBytes(task.DestinationFilePath, other);
                                },
                            },
                            ct
                        );
                }
            );
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));

        var command = new MoveDownloadFileFromFileTaskCommand(key);
        if (scenario == "before-write")
        {
            var cancelled = await TestHandlerExecuteAsync<MovedDownloadFile>(command);
            (cancelled.IsCancelled, cancelled.Errors.Count).ShouldBe((true, 1));
            (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MovePaused);
            file.Exists(stage).ShouldBeFalse();
            file.Exists(task.DestinationFilePath).ShouldBeFalse();
            await file.WriteAllBytesAsync(task.DestinationFilePath, other, CancellationToken);
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var failed = await TestHandlerExecuteAsync<MovedDownloadFile>(command);
            (failed.IsFailed, failed.IsCancelled, failed.Errors.Count).ShouldBe((true, false, 1));
            var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
            (saved.DownloadStatus, saved.CurrentFileTransferBytesOffset).ShouldBe((DownloadStatus.MoveError, 0L));
            saved.DirectoryMeta.MoveDestinationWasAbsent.ShouldBeTrue();
            (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(content);
            (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(other);
            if (missingStage)
                file.Exists(stage).ShouldBeFalse();
            else
                (await file.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(
                    scenario == "during-copy" ? content : content[..3]
                );
        }

        file.Delete(task.DestinationFilePath);
        var resumed = await TestHandlerExecuteAsync<MovedDownloadFile>(command);
        (resumed.IsSuccess, resumed.Errors.Count).ShouldBe((true, 0));
        resumed.Value.ShouldBe(new MovedDownloadFile(task.DestinationFilePath, content.Length));
        offsets.ShouldBe(
            scenario switch
            {
                "during-copy" => new long[] { 0, content.Length },
                "during-pause" => [3L],
                "before-write" => [0L, content.Length, content.Length, 0L],
                _ => [content.Length, content.Length, 0L],
            }
        );
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MoveFinished);
        (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(content);
        file.Exists(stage).ShouldBeFalse();
        file.Exists(task.DownloadFilePath).ShouldBeFalse();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(0)]
    [Arguments(3)]
    public async Task ShouldVerifyPublishedCopyAndRemoveSource_WhenRestartedAfterRenameBeforeCleanup(int savedBytes)
    {
        // Arrange
        await SetupDatabase(52236, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var root = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DownloadRootPath = root;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(root, "move-destination");
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        byte[] content = [1, 2, 3, 4, 5, 6, 7, 8];
        task.DataTotal = task.DataReceived = content.Length;
        task.DownloadStatus = DownloadStatus.Moving;
        task.DirectoryMeta.MoveDestinationWasAbsent = true;
        task.CurrentFileTransferBytesOffset = 0;
        task.FileDataTransferred = savedBytes;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        SetupFileSystem(fs =>
        {
            fs.AddFile(task.DownloadFilePath, new MockFileData(content));
            fs.AddFile(task.DestinationFilePath, new MockFileData(content));
            fs.File.SetAttributes(task.DestinationFilePath, FileAttributes.ReadOnly);
        });
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), CancellationToken))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (move, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(move, ct)
            )
            .Verifiable(Times.Once());
        var recovery = await Mock.Create<RecoverInterruptedDownloadsCommandHandler>()
            .ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);
        (recovery.IsSuccess, recovery.Errors.Count).ShouldBe((true, 0));
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.AutoMovePaused);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.ShouldBe(new MovedDownloadFile(task.DestinationFilePath, content.Length));
        var saved = (await db.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (saved.DownloadStatus, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (DownloadStatus.MoveFinished, 8L, 8L)
        );
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(content);
        file.Exists(task.DownloadFilePath).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments("empty")]
    [Arguments("partial")]
    [Arguments("full")]
    [Arguments("corrupt")]
    [Arguments("missing-source")]
    [Arguments("direct-ahead")]
    [Arguments("direct-corrupt")]
    [Arguments("direct-full")]
    [Arguments("ambiguous-source")]
    public async Task ShouldVerifyInterruptedReplacementBeforePublishing_WhenRecoveringAfterRestart(string scenario)
    {
        await SetupDatabase(52234, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var root = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DownloadRootPath = root;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(root, "move-destination");
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        byte[] content = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] original = [8, 7, 6, 5, 4, 3, 2, 1];
        task.DataTotal = task.DataReceived = content.Length;
        task.DownloadStatus = DownloadStatus.Moving;
        var direct = scenario is "direct-ahead" or "direct-corrupt" or "direct-full";
        var checkpoint = direct ? 3 : 0;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = checkpoint;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var stage = Path.Combine(task.DestinationDirectory, $".{task.Id:N}{FilePathExtensions.TempDownloadFileSuffix}");
        var prefix = content[
            ..(
                scenario switch
                {
                    "empty" => 0,
                    "full" or "direct-full" => content.Length,
                    "direct-ahead" or "direct-corrupt" => 5,
                    _ => 3,
                }
            )
        ];
        if (scenario == "corrupt")
            prefix[1] ^= 0xff;
        if (scenario == "direct-corrupt")
            prefix[4] ^= 0xff;
        var plain = task.DownloadFilePath.RemoveReapTempSuffix();
        SetupFileSystem(fs =>
        {
            if (scenario != "missing-source")
                fs.AddFile(task.DownloadFilePath, new MockFileData(content));
            fs.AddFile(task.DestinationFilePath, new MockFileData(direct ? prefix : original));
            if (!direct)
                fs.AddFile(stage, new MockFileData(prefix));
            if (scenario == "ambiguous-source")
                fs.AddFile(plain, new MockFileData(original));
        });
        var calendar = new Mock<IServerDownloadCalendar>(MockBehavior.Strict);
        SetupDependencies(b =>
        {
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            b.RegisterInstance(calendar.Object).As<IServerDownloadCalendar>();
        });
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x => x.TrackDownloadPausedAsync(key.Id, key.Type, DownloadStatus.AutoMovePaused))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var recovery = await Mock.Create<RecoverInterruptedDownloadsCommandHandler>()
            .ExecuteAsync(new RecoverInterruptedDownloadsCommand(), CancellationToken);
        recovery.IsSuccess.ShouldBeTrue();
        recovery.Errors.ShouldBeEmpty();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.AutoMovePaused);
        notifications.Verify();
        var noCopy = scenario is "missing-source" or "ambiguous-source";
        var rejected = noCopy || scenario is "corrupt" or "direct-corrupt";
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.CurrentOffset == (direct ? checkpoint : prefix.Length)
                        && c.TargetPath == task.DestinationFilePath
                        && c.SourcePath == task.DownloadFilePath
                        && c.StagingPath == (direct ? null : stage)
                    ),
                    CancellationToken
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(noCopy ? Times.Never() : Times.Once());
        Result? notification = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Callback<IEvent, CancellationToken>(
                (message, _) => notification = ((SendNotificationResult)message).Result
            )
            .Returns(Task.CompletedTask)
            .Verifiable(rejected ? Times.Once() : Times.Never());

        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        var file = Mock.Container.Resolve<IFile>();
        var persisted = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        persisted.DownloadStatus.ShouldBe(rejected ? DownloadStatus.MoveError : DownloadStatus.MoveFinished);
        result.IsCancelled.ShouldBeFalse();
        result.IsFailed.ShouldBe(rejected);
        if (rejected)
        {
            result
                .Errors.ShouldHaveSingleItem()
                .Message.ShouldContain(
                    noCopy ? task.DownloadFilePath
                    : direct ? task.DestinationFilePath
                    : stage
                );
            notification.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
            persisted.CurrentFileTransferBytesOffset.ShouldBe(checkpoint);
            persisted.FileDataTransferred.ShouldBe(checkpoint);
            if (direct)
                file.Exists(stage).ShouldBeFalse();
            else
                (await file.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(prefix);
            (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(
                direct ? prefix : original
            );
            if (scenario == "ambiguous-source")
                (await file.ReadAllBytesAsync(plain, CancellationToken)).ShouldBe(original);
            if (scenario != "missing-source")
                (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(content);
            else
                file.Exists(task.DownloadFilePath).ShouldBeFalse();
        }
        else
        {
            result.Errors.ShouldBeEmpty();
            result.Value.ShouldBe(new MovedDownloadFile(task.DestinationFilePath, content.Length));
            persisted.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
            persisted.FileDataTransferred.ShouldBe(content.Length);
            (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(content);
            file.Exists(stage).ShouldBeFalse();
            file.Exists(task.DownloadFilePath).ShouldBeFalse();
        }
        calendar.Verify(
            x => x.UpdateScheduledLimitsAsync(It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        notifications.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("destination")]
    [Arguments("stage")]
    [Arguments("source")]
    [Arguments("renamed")]
    [Arguments("completed")]
    [Arguments("paused-partial")]
    [Arguments("missing-source")]
    public async Task ShouldPreserveBothOutputs_WhenAnotherOperationOwnsMovePath(string conflict)
    {
        await SetupDatabase(52236, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var task = files[0];
        var other = files[1];
        var root = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DownloadRootPath = root;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(root, "publication");
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        byte[] source = [1, 2, 3, 4];
        byte[] previous = [5, 6, 7, 8];
        task.DataTotal = task.DataReceived = source.Length;
        task.DownloadStatus = DownloadStatus.DownloadFinished;
        task.CurrentFileTransferBytesOffset = task.FileDataTransferred = 0;
        other.DirectoryMeta.DownloadRootPath = Path.Combine(root, "other");
        other.DirectoryMeta.DestinationRootPath = task.DirectoryMeta.DestinationRootPath;
        other.DirectoryMeta.MovieFolder = task.DirectoryMeta.MovieFolder;
        other.FileName = task.FileName;
        other.DownloadStatus = conflict == "completed" ? DownloadStatus.Completed : DownloadStatus.Queued;
        if (conflict == "paused-partial")
        {
            other.DownloadStatus = DownloadStatus.Paused;
            other.DataReceived = 2;
            other.DataTotal = previous.Length;
            other.DirectDownloadSnapshot = null;
            other.FileName = "movie.mkv";
            task.FileName = other.FileName + FilePathExtensions.TempDownloadFileSuffix;
            task.DirectoryMeta.DestinationRootPath = Path.Combine(other.DirectoryMeta.DownloadRootPath, "Movies");
        }
        db.Entry(task).State = db.Entry(other).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        (conflict == "paused-partial" ? other.DownloadFilePath : other.DestinationFilePath).ShouldBe(
            task.DestinationFilePath
        );
        other.DownloadFilePath.ShouldNotBe(task.DownloadFilePath);
        var key = task.ToKey();
        var stage = Path.Combine(task.DestinationDirectory, $".{key.Id:N}{FilePathExtensions.TempDownloadFileSuffix}");
        var heldPath = conflict switch
        {
            "stage" => stage,
            "source" => task.DownloadFilePath,
            "renamed" => task.DownloadFilePath.RemoveReapTempSuffix(),
            _ => task.DestinationFilePath,
        };
        SetupFileSystem(fs =>
        {
            if (conflict != "missing-source")
                fs.AddFile(task.DownloadFilePath, new MockFileData(source));
            fs.AddFile(task.DestinationFilePath, new MockFileData(previous));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Result? notified = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
            .Callback<IEvent, CancellationToken>((message, _) => notified = ((SendNotificationResult)message).Result)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var outputs = Mock.Container.Resolve<DownloadOutputPaths>();
        var persistedOwner = conflict is "completed" or "paused-partial";
        using var owner = persistedOwner ? null : outputs.TryReservePartial(heldPath);
        if (!persistedOwner)
            owner.ShouldNotBeNull();

        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(key.Id.ToString());
        notified.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.MoveError);
        (await db.GetDownloadStatusAsync(other.ToKey())).ShouldBe(other.DownloadStatus);
        var file = Mock.Container.Resolve<IFile>();
        if (conflict != "missing-source")
            (await file.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(source);
        else
            file.Exists(task.DownloadFilePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(previous);
        file.Exists(stage).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IEventPublisher>().Verify();
        if (owner is not null)
            outputs.TryReservePartial(heldPath).ShouldBeNull();
        using var available = outputs.TryReservePartial(heldPath == stage ? task.DestinationFilePath : stage);
        available.ShouldNotBeNull();
    }

    [Test]
    public async Task ShouldRefuseOverwrite_WhenLinkedDestinationBelongsToCompletedMovie()
    {
        if (OperatingSystem.IsWindows())
            Skip.Test("Creating symbolic links on Windows requires elevated privileges or developer mode");

        var root = Directory.CreateTempSubdirectory();
        try
        {
            await SetupDatabase(52238, config => config.MovieDownloadTasksCount = 2);
            using var db = IDbContext;
            var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
            var owner = files[0];
            var task = files[1];
            owner.DirectoryMeta.DestinationRootPath = Path.Combine(root.FullName, "library");
            owner.DownloadStatus = DownloadStatus.Completed;
            task.DirectoryMeta.DownloadRootPath = root.FullName;
            task.DirectoryMeta.DestinationRootPath = Path.Combine(root.FullName, "linked");
            task.DirectoryMeta.MovieFolder = owner.DirectoryMeta.MovieFolder;
            task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
            task.FileName = owner.FileName;
            task.DownloadStatus = DownloadStatus.DownloadFinished;
            task.DataReceived = task.DataTotal = 4;
            db.Entry(owner).State = db.Entry(task).State = EntityState.Modified;
            await db.SaveChangesAsync(CancellationToken);
            Directory.CreateDirectory(owner.DestinationDirectory);
            Directory.CreateDirectory(task.DownloadDirectory);
            Directory.CreateSymbolicLink(
                task.DirectoryMeta.DestinationRootPath,
                owner.DirectoryMeta.DestinationRootPath
            );
            byte[] retained = [1, 3, 5, 7];
            byte[] incoming = [2, 4, 6, 8];
            await File.WriteAllBytesAsync(owner.DestinationFilePath, retained, CancellationToken);
            await File.WriteAllBytesAsync(task.DownloadFilePath, incoming, CancellationToken);
            task.DestinationFilePath.ShouldNotBe(owner.DestinationFilePath);
            (await File.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(retained);
            var fs = new System.IO.Abstractions.FileSystem();
            SetupDependencies(b =>
            {
                b.RegisterInstance(fs.File).As<IFile>();
                b.RegisterInstance(fs.Path).As<IPath>();
                b.RegisterInstance(fs.Directory).As<IDirectory>();
                b.RegisterInstance(fs.DirectoryInfo).As<IDirectoryInfoFactory>();
                b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            });
            Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
            Result? notified = null;
            Mock.Mock<IEventPublisher>()
                .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None))
                .Callback<IEvent, CancellationToken>(
                    (message, _) => notified = ((SendNotificationResult)message).Result
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());

            var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
                new MoveDownloadFileFromFileTaskCommand(task.ToKey())
            );

            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
            result.Errors.ShouldHaveSingleItem().Message.ShouldContain(task.Id.ToString());
            notified.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
            (await db.GetDownloadStatusAsync(task.ToKey())).ShouldBe(DownloadStatus.MoveError);
            (await db.GetDownloadStatusAsync(owner.ToKey())).ShouldBe(DownloadStatus.Completed);
            (await File.ReadAllBytesAsync(owner.DestinationFilePath, CancellationToken)).ShouldBe(retained);
            (await File.ReadAllBytesAsync(task.DownloadFilePath, CancellationToken)).ShouldBe(incoming);
            Directory.GetFiles(task.DestinationDirectory).ShouldBe([task.DestinationFilePath]);
            Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
            Mock.Mock<IEventPublisher>().Verify();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task ShouldCompleteWithoutCopying_WhenRenamedSourceIsUnderLinkedDestinationRoot()
    {
        if (OperatingSystem.IsWindows())
            Skip.Test("Creating symbolic links on Windows requires elevated privileges or developer mode");

        var root = Directory.CreateTempSubdirectory();
        try
        {
            await SetupDatabase(52237, config => config.MovieDownloadTasksCount = 1);
            var db = IDbContext;
            var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
            task.DirectoryMeta.DownloadRootPath = root.FullName;
            task.DirectoryMeta.DestinationRootPath = Path.Combine(root.FullName, "linked");
            task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
            byte[] content = [3, 1, 4, 1, 5];
            task.DataTotal = task.DataReceived = content.Length;
            task.DownloadStatus = DownloadStatus.DownloadFinished;
            db.Entry(task).State = EntityState.Modified;
            await db.SaveChangesAsync(CancellationToken);
            var finalPath = task.DownloadFilePath.RemoveReapTempSuffix();
            Directory.CreateDirectory(task.DownloadDirectory);
            Directory.CreateSymbolicLink(task.DirectoryMeta.DestinationRootPath, Path.Combine(root.FullName, "Movies"));
            await File.WriteAllBytesAsync(finalPath, content, CancellationToken);
            (await File.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(content);
            var fs = new System.IO.Abstractions.FileSystem();
            SetupDependencies(b =>
            {
                b.RegisterInstance(fs.File).As<IFile>();
                b.RegisterInstance(fs.Path).As<IPath>();
                b.RegisterInstance(fs.Directory).As<IDirectory>();
                b.RegisterInstance(fs.DirectoryInfo).As<IDirectoryInfoFactory>();
                b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance();
            });
            Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);

            var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
                new MoveDownloadFileFromFileTaskCommand(task.ToKey())
            );

            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            result.Value.ShouldBe(new MovedDownloadFile(finalPath, content.Length));
            var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
            saved.DownloadStatus.ShouldBe(DownloadStatus.MoveFinished);
            saved.CurrentFileTransferBytesOffset.ShouldBe(content.Length);
            (await File.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(content);
            (await File.ReadAllBytesAsync(task.DestinationFilePath, CancellationToken)).ShouldBe(content);
            Mock.Mock<ICommandExecutor>()
                .Verify(
                    x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()),
                    Times.Never()
                );
            Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    [Arguments(8)]
    [Arguments(3)]
    public async Task ShouldCheckRenamedFileWithoutDeletingIt_WhenDestinationAliasesDownloads(int length)
    {
        await SetupDatabase(52232, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var task = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        task.DirectoryMeta.DownloadRootPath = Mock.Container.Resolve<IPathProvider>().DefaultDownloadsDestinationFolder;
        task.DirectoryMeta.DestinationRootPath = Path.Combine(task.DirectoryMeta.DownloadRootPath, ".", "Movies");
        task.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        task.DataTotal = 8;
        task.DownloadStatus = DownloadStatus.DownloadFinished;
        db.Entry(task).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken);
        var key = task.ToKey();
        var finalPath = task.DownloadFilePath.RemoveReapTempSuffix();
        finalPath.ShouldNotBe(task.DestinationFilePath);
        Path.GetFullPath(task.DestinationFilePath).ShouldBe(Path.GetFullPath(finalPath));
        var content = Enumerable.Range(1, length).Select(x => (byte)x).ToArray();
        SetupFileSystem(fs => fs.AddFile(finalPath, new MockFileData(content)));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(task.DownloadFilePath).ShouldBeFalse();
        file.Exists(task.DestinationFilePath).ShouldBeTrue();
        var complete = length == task.DataTotal;
        Result? notification = null;
        if (!complete)
            Mock.Mock<IEventPublisher>()
                .Setup(x =>
                    x.PublishAsync(It.Is<SendNotificationResult>(n => n.Result.IsFailed), CancellationToken.None)
                )
                .Callback<IEvent, CancellationToken>(
                    (message, _) => notification = ((SendNotificationResult)message).Result
                )
                .Returns(Task.CompletedTask);

        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));
        result.IsCancelled.ShouldBeFalse();
        result.IsSuccess.ShouldBe(complete);
        result.Errors.Count.ShouldBe(complete ? 0 : 1);
        if (complete)
            result.Value.ShouldBe(new MovedDownloadFile(finalPath, length));
        else
        {
            result.Errors.Single().Message.ShouldContain("unexpected size");
            notification.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        }
        var persisted = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        persisted.Id.ShouldBe(key.Id);
        persisted.DownloadStatus.ShouldBe(complete ? DownloadStatus.MoveFinished : DownloadStatus.MoveError);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(complete ? length : 0);
        (await file.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(content);
        file.Exists(task.DownloadFilePath).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken.None),
                complete ? Times.Never() : Times.Once()
            );
    }

    [Test]
    [Arguments(PlexMediaType.Movie, false, 3)]
    [Arguments(PlexMediaType.Episode, false, 3)]
    [Arguments(PlexMediaType.MusicTrack, false, 3)]
    [Arguments(PlexMediaType.PhotoImage, false, 3)]
    [Arguments(PlexMediaType.OtherVideos, false, 3)]
    [Arguments(PlexMediaType.Movie, true, 3)]
    [Arguments(PlexMediaType.Episode, true, 3)]
    [Arguments(PlexMediaType.MusicTrack, true, 3)]
    [Arguments(PlexMediaType.PhotoImage, true, 3)]
    [Arguments(PlexMediaType.OtherVideos, true, 3)]
    [Arguments(PlexMediaType.Movie, false, 9)]
    [Arguments(PlexMediaType.Episode, false, 9)]
    [Arguments(PlexMediaType.MusicTrack, false, 9)]
    [Arguments(PlexMediaType.PhotoImage, false, 9)]
    [Arguments(PlexMediaType.OtherVideos, false, 9)]
    [Arguments(PlexMediaType.Movie, true, 9)]
    [Arguments(PlexMediaType.Episode, true, 9)]
    [Arguments(PlexMediaType.MusicTrack, true, 9)]
    [Arguments(PlexMediaType.PhotoImage, true, 9)]
    [Arguments(PlexMediaType.OtherVideos, true, 9)]
    public async Task ShouldPersistMoveErrorAndRetainBytes_WhenShortcutFileSizeDoesNotMatch(
        PlexMediaType family,
        bool renamedInDownloads,
        int shortcutLength
    )
    {
        // Arrange
        await SetupDatabase(52229, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 1 : 0;
            c.TvShowDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowSeasonDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowEpisodeDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexPhotoLibraryCount = family == PlexMediaType.PhotoImage ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target;
        switch (family)
        {
            case PlexMediaType.MusicTrack:
                target = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
                break;
            case PlexMediaType.OtherVideos:
                target = await dbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
                break;
            case PlexMediaType.PhotoImage:
                var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
                var folder = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(52229))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(52230)).Generate(1))
                    .Generate();
                foreach (var node in new DownloadTaskBase[] { folder }.Concat(folder.Files))
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(folder);
                await dbContext.SaveChangesAsync(CancellationToken);
                target = folder.Files.Single();
                break;
            default:
                target =
                    family == PlexMediaType.Movie
                        ? await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)
                        : await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
                break;
        }

        var paths = Mock.Container.Resolve<IPathProvider>();
        var category = family switch
        {
            PlexMediaType.Movie => "Movies",
            PlexMediaType.Episode => "TvShows",
            PlexMediaType.MusicTrack => "Music",
            PlexMediaType.PhotoImage => "Photos",
            _ => "OtherVideos",
        };
        var relative = family switch
        {
            PlexMediaType.Episode => Path.Combine(target.DirectoryMeta.TvShowFolder, target.DirectoryMeta.SeasonFolder),
            PlexMediaType.MusicTrack => Path.Combine(
                target.DirectoryMeta.MusicArtistFolder,
                target.DirectoryMeta.MusicAlbumFolder
            ),
            PlexMediaType.PhotoImage => target.DirectoryMeta.PhotoFolder,
            PlexMediaType.OtherVideos => target.DirectoryMeta.OtherVideoFolder,
            _ => target.DirectoryMeta.MovieFolder,
        };
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        target.DirectoryMeta.KeepCompletedInDownloadFolder = renamedInDownloads;
        target.DataTotal = 8;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);

        var key = target.ToKey();
        var sourcePath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            category,
            relative,
            target.FileName.AddReaparrTempSuffixToFileName()
        );
        var destinationPath = Path.Combine(target.DirectoryMeta.DestinationRootPath, relative, target.FileName);
        var shortcutPath = renamedInDownloads ? sourcePath.RemoveReapTempSuffix() : destinationPath;
        var retainedBytes = Enumerable.Range(1, shortcutLength).Select(x => (byte)x).ToArray();
        SetupFileSystem(fs => fs.AddFile(shortcutPath, new MockFileData(retainedBytes)));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());
        Result? notifiedResult = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.IsFailed && n.Result.Errors.Count == 1),
                    CancellationToken.None
                )
            )
            .Callback<IEvent, CancellationToken>(
                (message, _) => notifiedResult = ((SendNotificationResult)message).Result
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        // Assert
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        notifiedResult.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveError);
        persisted.DataReceived.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(0);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(0);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(shortcutPath, CancellationToken)).ShouldBe(retainedBytes);
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        if (renamedInDownloads)
            fs.File.Exists(destinationPath).ShouldBeFalse();
        else
            fs.File.Exists(destinationPath).ShouldBeTrue();
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.Count.ShouldBe(0);
        logs.Value.Select(x => x.Status).ShouldBe([DownloadStatus.MoveError, DownloadStatus.MoveError]);
        logs.Value.Last().Message.ShouldBe(notifiedResult.ToString());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MoveError, false)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MoveError, true)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MovePaused, false)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.MovePaused, false)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.MovePaused, false)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.MovePaused, false)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.MovePaused, false)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.AutoMovePaused, true)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.AutoMovePaused, true)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.AutoMovePaused, true)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.AutoMovePaused, true)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.AutoMovePaused, true)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MovePaused, true)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.MovePaused, true)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.MovePaused, true)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.MovePaused, true)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.MovePaused, true)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.AutoMovePaused, false)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.AutoMovePaused, false)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.AutoMovePaused, false)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.AutoMovePaused, false)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.AutoMovePaused, false)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MovePaused, false, "stale-stage")]
    [Arguments(PlexMediaType.Movie, DownloadStatus.AutoMovePaused, false, "oversized")]
    public async Task ShouldPreservePausedMoveBytesAndRejectUnconfirmedDestination(
        PlexMediaType family,
        DownloadStatus status,
        bool missingDestination,
        string scenario = "short"
    )
    {
        // Arrange
        await SetupDatabase(52230, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 1 : 0;
            c.TvShowDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowSeasonDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowEpisodeDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexPhotoLibraryCount = family == PlexMediaType.PhotoImage ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target;
        switch (family)
        {
            case PlexMediaType.MusicTrack:
                target = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
                break;
            case PlexMediaType.OtherVideos:
                target = await dbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
                break;
            case PlexMediaType.PhotoImage:
                var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
                var folder = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(52230))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(52231)).Generate(1))
                    .Generate();
                foreach (var node in new DownloadTaskBase[] { folder }.Concat(folder.Files))
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(folder);
                await dbContext.SaveChangesAsync(CancellationToken);
                target = folder.Files.Single();
                break;
            default:
                target =
                    family == PlexMediaType.Movie
                        ? await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)
                        : await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
                break;
        }

        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        var total = 8;
        var offset = 3;
        target.DataTotal = total;
        target.DataReceived = total;
        target.FileDataTransferred = offset;
        target.CurrentFileTransferBytesOffset = offset;
        target.FileTransferSpeed = 17;
        target.TimeRemaining = 13;
        target.DownloadStatus = status;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);

        var key = target.ToKey();
        byte[] sourceBytes = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] destinationBytes = scenario switch
        {
            "stale-stage" => [9, 10, 11],
            "oversized" => [.. sourceBytes, 9],
            _ => [9, 10],
        };
        var stage = Path.Combine(target.DestinationDirectory, $".{key.Id:N}.reaptemp");
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(sourceBytes));
            if (scenario == "stale-stage")
                fs.AddFile(stage, new MockFileData(sourceBytes[..offset]));
            if (!missingDestination)
                fs.AddFile(target.DestinationFilePath, new MockFileData(destinationBytes));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()))
            .Verifiable(Times.Never());
        Result? notifiedResult = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.IsFailed && n.Result.Errors.Count == 1),
                    CancellationToken.None
                )
            )
            .Callback<IEvent, CancellationToken>(
                (message, _) => notifiedResult = ((SendNotificationResult)message).Result
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        using var progress = new Subject<IDownloadFileTransferProgress>();
        var updates = new List<IDownloadFileTransferProgress>();
        var completed = false;
        using var subscription = progress.Subscribe(updates.Add, () => completed = true);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key, progress)
        );

        // Assert
        completed.ShouldBeTrue();
        updates.ShouldBeEmpty();
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        notifiedResult.ShouldNotBeNull().Errors.ShouldBe(result.Errors);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveError);
        persisted.DataReceived.ShouldBe(total);
        persisted.FileDataTransferred.ShouldBe(offset);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(offset);
        persisted.FileTransferSpeed.ShouldBe(0);
        persisted.TimeRemaining.ShouldBe(0);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(sourceBytes);
        if (scenario == "stale-stage")
            (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(sourceBytes[..offset]);
        if (missingDestination)
            fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        else
            (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(destinationBytes);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, false, false)]
    [Arguments(PlexMediaType.Episode, false, false)]
    [Arguments(PlexMediaType.MusicTrack, false, false)]
    [Arguments(PlexMediaType.PhotoImage, false, false)]
    [Arguments(PlexMediaType.OtherVideos, false, false)]
    [Arguments(PlexMediaType.Movie, true, false)]
    [Arguments(PlexMediaType.Episode, true, false)]
    [Arguments(PlexMediaType.MusicTrack, true, false)]
    [Arguments(PlexMediaType.PhotoImage, true, false)]
    [Arguments(PlexMediaType.OtherVideos, true, false)]
    [Arguments(PlexMediaType.Movie, true, true)]
    [Arguments(PlexMediaType.Movie, false, true)]
    [Arguments(PlexMediaType.Movie, false, false, true)]
    [Arguments(PlexMediaType.Movie, false, true, true)]
    [Arguments(PlexMediaType.Movie, true, true, true, true)]
    public async Task ShouldPreservePartialMoveAcrossPauseAndResume_WhenMoveIsInterrupted(
        PlexMediaType family,
        bool autoPause,
        bool overwrite,
        bool retainOnResume = false,
        bool alreadyRenamed = false
    )
    {
        // Arrange
        await SetupDatabase(52231, c =>
        {
            c.MovieDownloadTasksCount = family == PlexMediaType.Movie ? 1 : 0;
            c.TvShowDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowSeasonDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.TvShowEpisodeDownloadTasksCount = family == PlexMediaType.Episode ? 1 : 0;
            c.PlexMusicLibraryCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicArtistDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicAlbumDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.MusicTrackFileDownloadTasksCount = family == PlexMediaType.MusicTrack ? 1 : 0;
            c.PlexPhotoLibraryCount = family == PlexMediaType.PhotoImage ? 1 : 0;
            c.PlexOtherVideoLibraryCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
            c.OtherVideoFileDownloadTasksCount = family == PlexMediaType.OtherVideos ? 1 : 0;
        });
        var dbContext = IDbContext;
        DownloadTaskFileBase target;
        switch (family)
        {
            case PlexMediaType.MusicTrack:
                target = await dbContext.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
                break;
            case PlexMediaType.OtherVideos:
                target = await dbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
                break;
            case PlexMediaType.PhotoImage:
                var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
                var folder = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(52231))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(52232)).Generate(1))
                    .Generate();
                foreach (var node in new DownloadTaskBase[] { folder }.Concat(folder.Files))
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(folder);
                await dbContext.SaveChangesAsync(CancellationToken);
                target = folder.Files.Single();
                break;
            default:
                target =
                    family == PlexMediaType.Movie
                        ? await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)
                        : await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
                break;
        }

        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(
            paths.DefaultDownloadsDestinationFolder,
            "move-destination"
        );
        var total = 3 * 1024 * 1024;
        var prefixLength = 1024 * 1024;
        target.DataTotal = total;
        target.DataReceived = total;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        var rootKey = (await dbContext.GetRootDownloadTaskKeyAsync(key, cancellationToken: CancellationToken.None))!;
        var content = new byte[total];
        new Random(52231).NextBytes(content);
        // A legacy worker trusts an equal-length destination as the saved prefix on downgrade.
        var previous = new byte[overwrite ? prefixLength : 0];
        var partial = Path.Combine(
            target.DestinationDirectory,
            overwrite ? $".{key.Id:N}.reaptemp" : $".{key.Id:N}.new.reaptemp"
        );
        SetupFileSystem(fs =>
        {
            fs.AddFile(target.DownloadFilePath, new MockFileData(content));
            if (overwrite)
                fs.AddFile(target.DestinationFilePath, new MockFileData(previous));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        using var cancellation = new CancellationTokenSource();
        Action cancel = cancellation.Cancel;
        Mock.Mock<IHostApplicationLifetime>()
            .SetupGet(x => x.ApplicationStopping)
            .Returns(autoPause ? cancellation.Token : CancellationToken.None);
        var moveOffsets = new List<long>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()))
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (moveCommand, ct) =>
                {
                    moveOffsets.Add(moveCommand.CurrentOffset);
                    var moveHandler = Mock.Create<MoveFileWithResumeCommandHandler>();
                    if (moveCommand.CurrentOffset == 0)
                    {
                        return moveHandler.ExecuteAsync(
                            moveCommand with
                            {
                                Progress = progress =>
                                {
                                    moveCommand.Progress(progress);
                                    cancel();
                                },
                            },
                            ct
                        );
                    }

                    return moveHandler.ExecuteAsync(moveCommand, ct);
                }
            )
            .Verifiable(retainOnResume ? Times.Once() : Times.Exactly(2));
        var moveHandler = Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>();

        // Act
        var interrupted = await moveHandler.ExecuteAsync(
            new MoveDownloadFileFromFileTaskCommand(key),
            cancellation.Token
        );

        // Assert interruption and pause state before starting the resumed job.
        interrupted.IsCancelled.ShouldBeTrue();
        interrupted.Errors.Count.ShouldBe(1);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(partial, CancellationToken)).ShouldBe(content[..prefixLength]);
        if (overwrite)
            (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(previous);
        else
            fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        var paused = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken.None))!;
        paused.DownloadStatus.ShouldBe(autoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused);
        paused.FileTransferSpeed.ShouldBe(0);
        paused.TimeRemaining.ShouldBe(0);
        paused.DataReceived.ShouldBe(total);
        paused.FileDataTransferred.ShouldBe(prefixLength);
        paused.CurrentFileTransferBytesOffset.ShouldBe(0);
        if (overwrite)
            paused.CurrentFileTransferBytesOffset.ShouldNotBe(fs.FileInfo.New(target.DestinationFilePath).Length);

        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.IsDownloadFileMoving(key, CancellationToken.None))
            .ReturnsAsync(false)
            .Verifiable(Times.Exactly(autoPause ? 2 : 1));
        var pauseHandler = Mock.Create<PauseDownloadTaskCommandHandler>();
        var pausedResult = await pauseHandler.ExecuteAsync(
            new PauseDownloadTaskCommand(rootKey.Id, autoPause),
            CancellationToken.None
        );
        pausedResult.IsSuccess.ShouldBeTrue();
        pausedResult.Errors.Count.ShouldBe(0);
        var pausedAfterCommand = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken.None))!;
        pausedAfterCommand.DownloadStatus.ShouldBe(
            autoPause ? DownloadStatus.AutoMovePaused : DownloadStatus.MovePaused
        );
        pausedAfterCommand.DataReceived.ShouldBe(total);
        pausedAfterCommand.FileDataTransferred.ShouldBe(prefixLength);
        pausedAfterCommand.CurrentFileTransferBytesOffset.ShouldBe(0);
        pausedAfterCommand.FileTransferSpeed.ShouldBe(0);
        pausedAfterCommand.TimeRemaining.ShouldBe(0);
        (await fs.File.ReadAllBytesAsync(partial, CancellationToken)).ShouldBe(content[..prefixLength]);
        if (overwrite)
            (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(previous);

        long? resumeRevision = autoPause
            ? null
            : Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>().GetLifecycleRevision(key.Id);
        Mock.Mock<IMoveDownloadFileScheduler>()
            .Setup(x => x.StartMoveDownloadFileJob(key, CancellationToken.None, resumeRevision))
            .Returns<DownloadTaskKey, CancellationToken, long?>(
                async (resumeKey, ct, _) =>
                    (await moveHandler.ExecuteAsync(new MoveDownloadFileFromFileTaskCommand(resumeKey), ct)).ToResult()
            )
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { target.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        if (retainOnResume)
        {
            Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(true);
            await fs.File.WriteAllBytesAsync(target.DestinationFilePath, [9, 8, 7], CancellationToken);
            if (alreadyRenamed)
                fs.File.Move(target.DownloadFilePath, target.DownloadFilePath.RemoveReapTempSuffix());
        }
        var startHandler = Mock.Create<StartDownloadTaskCommandHandler>();
        var resumed = await startHandler.ExecuteAsync(new StartDownloadTaskCommand(rootKey.Id), CancellationToken.None);

        resumed.IsSuccess.ShouldBeTrue();
        resumed.Errors.Count.ShouldBe(0);
        moveOffsets.ShouldBe(retainOnResume ? [0L] : new long[] { 0, prefixLength });
        fs.File.Exists(partial).ShouldBeFalse();
        var finalPath = retainOnResume ? target.DownloadFilePath.RemoveReapTempSuffix() : target.DestinationFilePath;
        (await fs.File.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(content);
        if (retainOnResume)
            (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(
                new byte[] { 9, 8, 7 }
            );
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        var completed = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken.None))!;
        completed.DownloadStatus.ShouldBe(DownloadStatus.MoveFinished);
        completed.DataReceived.ShouldBe(total);
        completed.FileDataTransferred.ShouldBe(total);
        completed.CurrentFileTransferBytesOffset.ShouldBe(total);
        completed.TimeRemaining.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileScheduler>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    public async Task ShouldNotOverwritePausedOffsets_WhenSecondPauseSupersedesMovePausedRecovery()
    {
        // Arrange
        await SetupDatabase(52260, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var target = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(paths.DefaultDownloadsDestinationFolder, "final");
        target.DownloadStatus = DownloadStatus.MovePaused;
        db.Entry(target).State = EntityState.Modified;
        byte[] bytes = [1, 2, 3, 4];
        target.DataTotal = target.DataReceived = bytes.Length;
        target.FileDataTransferred = target.CurrentFileTransferBytesOffset = 1;
        target.Percentage = 25m;
        await db.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        SetupFileSystem(fs => fs.AddFile(target.DestinationFilePath, new MockFileData(bytes)));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        var dispatcher = Mock.Container.Resolve<IDownloadTaskUpdateDispatcher>();
        var staleRevision = dispatcher.GetLifecycleRevision(key.Id);
        // Simulate a second manual pause advancing LifecycleRevision while keeping MovePaused.
        await dispatcher.OnStatusChangedAsync(key, DownloadStatus.MovePaused, CancellationToken);
        dispatcher.GetLifecycleRevision(key.Id).ShouldBe(staleRevision + 1);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(
            new MoveDownloadFileFromFileTaskCommand(key)
            {
                ExpectedStatus = DownloadStatus.MovePaused,
                ResumeRevision = staleRevision,
            }
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        using var after = IDbContext;
        var saved = await after.DownloadTaskMovieFile.SingleAsync(x => x.Id == key.Id, CancellationToken);
        (
            saved.DownloadStatus,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset,
            saved.Percentage
        ).ShouldBe((DownloadStatus.MovePaused, 1L, 1L, 25m));
    }

    [Test]
    public async Task ShouldRenameInPlace_WhenDestinationMatchesDownloadPathViaDotSegment()
    {
        // Arrange
        await SetupDatabase(52261, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var target = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var paths = Mock.Container.Resolve<IPathProvider>();
        target.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        target.DirectoryMeta.DestinationRootPath = Path.Combine(paths.DefaultDownloadsDestinationFolder, ".", "Movies");
        target.DirectoryMeta.KeepCompletedInDownloadFolder = false;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        db.Entry(target).State = EntityState.Modified;
        byte[] bytes = [5, 6, 7, 8];
        target.DataTotal = target.DataReceived = bytes.Length;
        await db.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        SetupFileSystem(fs => fs.AddFile(target.DownloadFilePath, new MockFileData(bytes)));
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);

        // Act
        var result = await TestHandlerExecuteAsync<MovedDownloadFile>(new MoveDownloadFileFromFileTaskCommand(key));

        // Assert
        (result.IsSuccess, result.Errors.Count).ShouldBe((true, 0));
        result.Value.FilePath.ShouldBe(target.DownloadFilePath.RemoveReapTempSuffix());
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
