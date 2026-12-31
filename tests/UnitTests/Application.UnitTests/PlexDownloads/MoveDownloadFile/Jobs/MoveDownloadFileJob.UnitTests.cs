using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class MoveDownloadFileJobUnitTests : BaseUnitTest<MoveDownloadFileJob>
{
    private static IJobExecutionContext SetupJobContext(
        DownloadTaskKey key,
        CancellationToken cancellationToken = default,
        long? resumeRevision = null
    )
    {
        var payload = new MoveDownloadFileJobPayload(key, resumeRevision).ToJobDataMap();
        var jobDetail = JobBuilder
            .Create<MoveDownloadFileJob>()
            .WithIdentity(MoveDownloadFileJob.GetJobKey(key.Id))
            .UsingJobData(payload)
            .Build();
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail);
        context.SetupGet(x => x.MergedJobDataMap).Returns(payload);
        context.SetupGet(x => x.CancellationToken).Returns(cancellationToken);
        context.SetupGet(x => x.FireInstanceId).Returns("move-job-test");
        context.SetupGet(x => x.Scheduler).Returns(Moq.Mock.Of<IScheduler>());
        context.SetupProperty(x => x.Result);
        return context.Object;
    }

    [Test]
    [Arguments(PlexMediaType.Movie, "normal")]
    [Arguments(PlexMediaType.Episode, "normal")]
    [Arguments(PlexMediaType.MusicTrack, "normal")]
    [Arguments(PlexMediaType.PhotoImage, "normal")]
    [Arguments(PlexMediaType.OtherVideos, "normal")]
    [Arguments(PlexMediaType.Movie, "keep")]
    [Arguments(PlexMediaType.Episode, "keep")]
    [Arguments(PlexMediaType.MusicTrack, "keep")]
    [Arguments(PlexMediaType.PhotoImage, "keep")]
    [Arguments(PlexMediaType.OtherVideos, "keep")]
    [Arguments(PlexMediaType.Movie, "late-cancellation")]
    [Arguments(PlexMediaType.Episode, "late-cancellation")]
    [Arguments(PlexMediaType.MusicTrack, "late-cancellation")]
    [Arguments(PlexMediaType.PhotoImage, "late-cancellation")]
    [Arguments(PlexMediaType.OtherVideos, "late-cancellation")]
    [Arguments(PlexMediaType.Movie, "cleanup-cancelled")]
    [Arguments(PlexMediaType.Movie, "replayed")]
    [Arguments(PlexMediaType.Movie, "cleanup-failure")]
    [Arguments(PlexMediaType.Episode, "cleanup-failure")]
    [Arguments(PlexMediaType.MusicTrack, "cleanup-failure")]
    [Arguments(PlexMediaType.PhotoImage, "cleanup-failure")]
    [Arguments(PlexMediaType.OtherVideos, "cleanup-failure")]
    [Arguments(PlexMediaType.Movie, "post-commit-failure")]
    [Arguments(PlexMediaType.Movie, "failed-completion-cancelled-cleanup")]
    [Arguments(PlexMediaType.Movie, "cancelled-completion-failed-cleanup")]
    [Arguments(PlexMediaType.Movie, "cancelled-completion")]
    [Arguments(PlexMediaType.Movie, "shared-directory")]
    [Arguments(PlexMediaType.Movie, "retry")]
    [Arguments(PlexMediaType.Episode, "retry")]
    [Arguments(PlexMediaType.MusicTrack, "retry")]
    [Arguments(PlexMediaType.PhotoImage, "retry")]
    [Arguments(PlexMediaType.OtherVideos, "retry")]
    [Arguments(PlexMediaType.Movie, "already-moved")]
    [Arguments(PlexMediaType.Episode, "already-moved")]
    [Arguments(PlexMediaType.MusicTrack, "already-moved")]
    [Arguments(PlexMediaType.PhotoImage, "already-moved")]
    [Arguments(PlexMediaType.OtherVideos, "already-moved")]
    [Arguments(PlexMediaType.Movie, "paused")]
    [Arguments(PlexMediaType.Episode, "paused")]
    [Arguments(PlexMediaType.MusicTrack, "paused")]
    [Arguments(PlexMediaType.PhotoImage, "paused")]
    [Arguments(PlexMediaType.OtherVideos, "paused")]
    [Arguments(PlexMediaType.Movie, "auto-paused")]
    [Arguments(PlexMediaType.Episode, "auto-paused")]
    [Arguments(PlexMediaType.MusicTrack, "auto-paused")]
    [Arguments(PlexMediaType.PhotoImage, "auto-paused")]
    [Arguments(PlexMediaType.OtherVideos, "auto-paused")]
    public async Task ShouldMoveOriginalBytesCompleteAndCleanOnlyUnusedFolders_WhenJobFinishes(
        PlexMediaType family,
        string scenario
    )
    {
        // Arrange
        var sharedDirectory = scenario == "shared-directory";
        await SetupDatabase(11001, c =>
        {
            if (sharedDirectory)
                c.PlexServerCount = 2;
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
                    .GetDownloadTaskPhotoFolder(new Seed(11001))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(11002)).Generate(2))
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
        control.DirectoryMeta.DownloadRootPath = paths.DefaultDownloadsDestinationFolder;
        if (sharedDirectory)
        {
            var library = await dbContext.PlexLibraries.SingleAsync(
                x => x.PlexServerId != target.PlexServerId && x.Type == PlexMediaType.Movie,
                CancellationToken
            );
            var parentId = control.ToParentKey()!.Id;
            var parent = await dbContext
                .DownloadTaskMovie.AsTracking()
                .SingleAsync(x => x.Id == parentId, CancellationToken);
            parent.PlexServerId = control.PlexServerId = library.PlexServerId;
            parent.PlexLibraryId = control.PlexLibraryId = library.Id;
            control.DirectoryMeta.DownloadRootPath = Path.Combine(paths.DefaultDownloadsDestinationFolder, ".");
            control.DirectoryMeta.MovieFolder = target.DirectoryMeta.MovieFolder;
            control.FileName = "other-server.mkv";
            control.DownloadStatus = DownloadStatus.Queued;
        }
        target.DataReceived = 0;
        byte[] bytes = [1, 2, 3, 4];
        target.DataTotal = bytes.LongLength;
        target.FileTransferSpeed = 2048;
        target.DownloadStatus = scenario switch
        {
            "paused" => DownloadStatus.MovePaused,
            "auto-paused" => DownloadStatus.AutoMovePaused,
            "retry" => DownloadStatus.MoveError,
            "already-moved" => DownloadStatus.MoveFinished,
            _ => DownloadStatus.DownloadFinished,
        };
        target.Percentage = 75;
        dbContext.Entry(target).State = EntityState.Modified;
        dbContext.Entry(control).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        var ancestorKeys = new List<DownloadTaskKey>();
        var parentKey = target.ToParentKey();
        while (parentKey is not null)
        {
            ancestorKeys.Add(parentKey);
            var parent = await dbContext.GetDownloadTaskAsync(parentKey.Id, parentKey.Type, CancellationToken);
            parent.ShouldNotBeNull();
            parentKey =
                parent.ParentId == Guid.Empty
                    ? null
                    : await dbContext.GetDownloadTaskKeyAsync(parent.ParentId, CancellationToken);
        }
        var controlBefore = (
            control.DownloadStatus,
            control.FileDataTransferred,
            control.CurrentFileTransferBytesOffset,
            control.Percentage,
            control.DirectoryMeta
        );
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
        var expectedDestination = Path.Combine(target.DirectoryMeta.DestinationRootPath, relative, target.FileName);
        target.DestinationFilePath.ShouldBe(expectedDestination);
        target.DownloadFilePath.ShouldBe(
            Path.Combine(
                paths.DefaultDownloadsDestinationFolder,
                category,
                relative,
                target.FileName.AddReaparrTempSuffixToFileName()
            )
        );
        byte[] controlBytes = [99, 100];
        SetupFileSystem(fs =>
        {
            fs.AddFile(
                scenario == "already-moved" ? expectedDestination : target.DownloadFilePath,
                new MockFileData(bytes)
            );
            if (!sharedDirectory)
                fs.AddFile(control.DownloadFilePath, new MockFileData(controlBytes));
        });
        var fs = Mock.Container.Resolve<IFileSystem>();
        (
            await fs.File.ReadAllBytesAsync(
                scenario == "already-moved" ? expectedDestination : target.DownloadFilePath,
                CancellationToken
            )
        ).ShouldBe(bytes);
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(target.DownloadStatus);
        if (sharedDirectory)
        {
            var sibling = (
                await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken)
            ).ShouldNotBeNull();
            sibling.PlexServerId.ShouldNotBe(key.PlexServerId);
            sibling.PlexLibraryId.ShouldNotBe(key.PlexLibraryId);
            sibling.DownloadDirectory.ShouldNotBe(target.DownloadDirectory);
            Path.GetFullPath(sibling.DownloadDirectory).ShouldBe(Path.GetFullPath(target.DownloadDirectory));
            fs.Directory.GetFiles(target.DownloadDirectory).ShouldBe([target.DownloadFilePath]);
        }
        using var cancellation = new CancellationTokenSource();
        Action cancel = cancellation.Cancel;
        var token = scenario == "late-cancellation" ? cancellation.Token : CancellationToken.None;
        var context = SetupJobContext(key, token, resumeRevision: scenario == "paused" ? 0L : null);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>()
            .SetupGet(x => x.KeepCompletedInDownloadFolder)
            .Returns(scenario == "keep");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key && c.MoveDownloadFileProgress == null),
                    token
                )
            )
            .Returns<MoveDownloadFileFromFileTaskCommand, CancellationToken>(
                (c, ct) =>
                {
                    return Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>().ExecuteAsync(c, ct);
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == target.DownloadFilePath
                        && c.TargetPath == expectedDestination
                        && c.CurrentOffset == 0
                        && c.DataTotal == 4
                    ),
                    token
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                async (c, ct) =>
                {
                    var result = await Mock.Create<MoveFileWithResumeCommandHandler>().ExecuteAsync(c, ct);
                    if (scenario == "late-cancellation")
                        cancel();
                    return result;
                }
            )
            .Verifiable(scenario is "keep" or "already-moved" ? Times.Never() : Times.Once());
        var finalPath = scenario == "keep" ? target.DownloadFilePath.RemoveReapTempSuffix() : expectedDestination;
        var publicationOrder = new MockSequence();
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .InSequence(publicationOrder)
            .Setup(x =>
                x.TrackDownloadCompletedAsync(key.Id, key.Type, null, target.FileName, finalPath, bytes.LongLength)
            )
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .InSequence(publicationOrder)
            .Setup(x =>
                x.Send(It.Is<CleanUpDownloadTaskFoldersCommand>(c => c.DownloadTaskKey == key), CancellationToken.None)
            )
            .Returns<CleanUpDownloadTaskFoldersCommand, CancellationToken>(
                (c, ct) =>
                    scenario switch
                    {
                        "cleanup-failure" or "cancelled-completion-failed-cleanup" => Task.FromResult(
                            Result.Fail("cleanup unavailable")
                        ),
                        "cleanup-cancelled" or "failed-completion-cancelled-cleanup" => Task.FromResult(
                            ResultExtensions.TaskIsCancelled(nameof(CleanUpDownloadTaskFoldersCommand))
                        ),
                        _ => Mock.Create<CleanUpDownloadTaskFoldersCommandHandler>().ExecuteAsync(c, ct),
                    }
            )
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(scenario == "replayed" ? Times.Exactly(2) : Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.StartMoveDownloadFile(
                    It.Is<DownloadTaskFileBase>(task => task.Id == target.Id),
                    scenario == "keep",
                    scenario == "keep" ? TelemetryRetentionReason.GlobalSetting : TelemetryRetentionReason.Destination
                )
            )
            .Returns((Activity?)null)
            .Verifiable(Times.Once());
        var completionFailed = scenario is "post-commit-failure" or "failed-completion-cancelled-cleanup";
        var completionCancelled = scenario is "cancelled-completion" or "cancelled-completion-failed-cleanup";
        if (completionFailed || completionCancelled)
            Mock.Mock<ITelemetry>()
                .Setup(x =>
                    x.DownloadLifecycleChanged(
                        It.IsAny<DownloadTaskKey>(),
                        DownloadStatus.Completed,
                        It.IsAny<DateTime>(),
                        It.IsAny<IntegrationIdentity?>(),
                        It.IsAny<DateTime>()
                    )
                )
                .Throws(
                    completionCancelled
                        ? new OperationCanceledException("completion cancelled")
                        : new InvalidOperationException("completion telemetry failed")
                )
                .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        if (scenario == "replayed")
        {
            (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.Completed);
            var replay = SetupJobContext(key, token);
            await Sut.Execute(replay, token);
            replay.Result.ShouldBeNull();
        }
        if (completionFailed || scenario is "cleanup-failure" or "cancelled-completion-failed-cleanup")
        {
            var outcome = context.Result.ShouldBeOfType<BackgroundJobResult>();
            outcome.Status.ShouldBe(JobStatus.Failed);
            outcome.ErrorSummary.ShouldBe(completionFailed ? "completion telemetry failed" : "cleanup unavailable");
        }
        else if (scenario is "cleanup-cancelled" or "cancelled-completion")
            context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        else
            context.Result.ShouldBeNull();
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.Id.ShouldBe(target.Id);
        persisted.ToParentKey().ShouldBe(target.ToParentKey());
        persisted.DownloadStatus.ShouldBe(DownloadStatus.Completed);
        persisted.DataReceived.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(target.DataTotal);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(target.DataTotal);
        persisted.Percentage.ShouldBe(100);
        persisted.TimeRemaining.ShouldBe(0);
        persisted.FileTransferSpeed.ShouldBe(0);
        persisted.DirectoryMeta.ShouldBe(
            target.DirectoryMeta with
            {
                MoveDestinationWasAbsent = scenario is not ("keep" or "already-moved"),
            }
        );
        (await fs.File.ReadAllBytesAsync(finalPath, CancellationToken)).ShouldBe(bytes);
        fs.Path.GetFileName(finalPath).ShouldBe(target.FileName);
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        fs.Directory.Exists(target.DownloadDirectory)
            .ShouldBe(
                scenario
                    is "keep"
                        or "cleanup-failure"
                        or "cleanup-cancelled"
                        or "failed-completion-cancelled-cleanup"
                        or "cancelled-completion-failed-cleanup"
                    || sharedDirectory
                    || family is PlexMediaType.Episode or PlexMediaType.PhotoImage
            );
        fs.Directory.Exists(Path.Combine(paths.DefaultDownloadsDestinationFolder, category)).ShouldBeTrue();
        if (scenario == "keep")
            fs.File.Exists(expectedDestination).ShouldBeFalse();
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        (
            retained.DownloadStatus,
            retained.FileDataTransferred,
            retained.CurrentFileTransferBytesOffset,
            retained.Percentage,
            retained.DirectoryMeta
        ).ShouldBe(controlBefore);
        if (sharedDirectory)
        {
            retained.ToKey().ShouldBe(control.ToKey());
            fs.Directory.GetFileSystemEntries(target.DownloadDirectory).ShouldBeEmpty();
        }
        else
            (await fs.File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)).ShouldBe(controlBytes);
        foreach (var ancestor in ancestorKeys)
        {
            var containsQueuedControl =
                family == PlexMediaType.PhotoImage
                || (family == PlexMediaType.Episode && ancestor.Id != target.ToParentKey()!.Id);
            var expected = containsQueuedControl ? DownloadStatus.Queued : DownloadStatus.Completed;
            (await dbContext.GetDownloadTaskStatusAsync(ancestor, CancellationToken)).ShouldBe(expected);
        }
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.Count.ShouldBe(0);
        logs.Value.Last().Status.ShouldBe(DownloadStatus.Completed);
        logs.Value.Count(x => x.Status == DownloadStatus.Completed).ShouldBe(1);
        logs.Value.Last()
            .Message.ShouldBe($"Download {target.FileName} transitioned to status: {DownloadStatus.Completed}");
        var controlLogs = await dbContext.GetDownloadTaskLogsAsync(control.ToKey(), null, null, CancellationToken);
        controlLogs.IsSuccess.ShouldBeTrue();
        controlLogs.Errors.Count.ShouldBe(0);
        controlLogs.Value.ShouldBeEmpty();
        cancellation.IsCancellationRequested.ShouldBe(scenario == "late-cancellation");
        notifications.Verify(
            x => x.TrackDownloadCompletedAsync(key.Id, key.Type, null, target.FileName, finalPath, bytes.LongLength),
            Times.Once()
        );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Moq.Mock.Get(context.Scheduler)
            .Verify(
                x => x.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<ScheduleJobOptions>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(PlexMediaType.Movie, "missing")]
    [Arguments(PlexMediaType.Episode, "missing")]
    [Arguments(PlexMediaType.MusicTrack, "missing")]
    [Arguments(PlexMediaType.PhotoImage, "missing")]
    [Arguments(PlexMediaType.OtherVideos, "missing")]
    [Arguments(PlexMediaType.Movie, "incomplete")]
    [Arguments(PlexMediaType.Episode, "incomplete")]
    [Arguments(PlexMediaType.MusicTrack, "incomplete")]
    [Arguments(PlexMediaType.PhotoImage, "incomplete")]
    [Arguments(PlexMediaType.OtherVideos, "incomplete")]
    [Arguments(PlexMediaType.Movie, "incomplete-keep")]
    [Arguments(PlexMediaType.Episode, "incomplete-keep")]
    [Arguments(PlexMediaType.MusicTrack, "incomplete-keep")]
    [Arguments(PlexMediaType.PhotoImage, "incomplete-keep")]
    [Arguments(PlexMediaType.OtherVideos, "incomplete-keep")]
    [Arguments(PlexMediaType.Movie, "cancelled")]
    [Arguments(PlexMediaType.Episode, "cancelled")]
    [Arguments(PlexMediaType.MusicTrack, "cancelled")]
    [Arguments(PlexMediaType.PhotoImage, "cancelled")]
    [Arguments(PlexMediaType.OtherVideos, "cancelled")]
    public async Task ShouldPreserveSourceAndSkipCompletionAndCleanup_WhenRealMovementDoesNotFinish(
        PlexMediaType family,
        string scenario
    )
    {
        // Arrange
        await SetupDatabase(11002, c =>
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
                    .GetDownloadTaskPhotoFolder(new Seed(11002))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(11003)).Generate(2))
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
        var bytes = scenario == "cancelled" ? new byte[3 * 1024 * 1024] : new byte[] { 1, 2, 3, 4 };
        new Random(17).NextBytes(bytes);
        var keep = scenario == "incomplete-keep";
        target.DataTotal = scenario == "cancelled" ? bytes.Length : 8;
        target.DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        byte[] controlBytes = [99, 100];
        SetupFileSystem(fs =>
        {
            if (scenario != "missing")
                fs.AddFile(target.DownloadFilePath, new MockFileData(bytes));
            fs.AddFile(control.DownloadFilePath, new MockFileData(controlBytes));
        });
        var fs = Mock.Container.Resolve<IFileSystem>();
        using var cancellation = new CancellationTokenSource();
        Action cancel = cancellation.Cancel;
        var token = scenario == "cancelled" ? cancellation.Token : CancellationToken.None;
        var context = SetupJobContext(key, token);
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(keep);
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        Result<MovedDownloadFile>? moveOutcome = null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), token))
            .Returns<MoveDownloadFileFromFileTaskCommand, CancellationToken>(
                async (c, ct) =>
                {
                    moveOutcome = await Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>().ExecuteAsync(c, ct);
                    return moveOutcome;
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<MoveFileWithResumeCommand>(c =>
                        c.SourcePath == target.DownloadFilePath
                        && c.TargetPath == target.DestinationFilePath
                        && c.CurrentOffset == 0
                        && c.DataTotal == target.DataTotal
                    ),
                    token
                )
            )
            .Returns<MoveFileWithResumeCommand, CancellationToken>(
                (c, ct) =>
                    Mock.Create<MoveFileWithResumeCommandHandler>()
                        .ExecuteAsync(
                            scenario == "cancelled"
                                ? c with
                                {
                                    Progress = dto =>
                                    {
                                        c.Progress(dto);
                                        cancel();
                                    },
                                }
                                : c,
                            ct
                        )
            )
            .Verifiable(scenario == "missing" || keep ? Times.Never() : Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CleanUpDownloadTaskFoldersCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Result? notified = null;
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<SendNotificationResult>(n => n.Result.IsFailed && n.Result.Errors.Count == 1),
                    CancellationToken.None
                )
            )
            .Callback<IEvent, CancellationToken>((n, _) => notified = ((SendNotificationResult)n).Result)
            .Returns(Task.CompletedTask)
            .Verifiable(scenario == "cancelled" ? Times.Never() : Times.Once());

        // Act
        await Sut.Execute(context, context.CancellationToken);

        moveOutcome.ShouldNotBeNull();
        moveOutcome!.Errors.Count.ShouldBe(1);
        moveOutcome.IsCancelled.ShouldBe(scenario == "cancelled");
        context
            .Result.ShouldBeOfType<BackgroundJobResult>()
            .Status.ShouldBe(scenario == "cancelled" ? JobStatus.Cancelled : JobStatus.Failed);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.DownloadStatus.ShouldBe(
            scenario == "cancelled" ? DownloadStatus.MovePaused : DownloadStatus.MoveError
        );
        persisted.CurrentFileTransferBytesOffset.ShouldBe(0);
        persisted.FileDataTransferred.ShouldBe(scenario == "cancelled" ? 1024 * 1024 : 0);
        if (scenario == "missing")
        {
            fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
            fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        }
        else
        {
            (await fs.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
            if (scenario == "cancelled")
            {
                fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
                var stage = Path.Combine(target.DestinationDirectory, $".{key.Id:N}.new.reaptemp");
                (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(bytes[..(1024 * 1024)]);
            }
            else
            {
                fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
                fs.File.Exists(target.DownloadFilePath.RemoveReapTempSuffix()).ShouldBeFalse();
            }
        }
        if (scenario != "cancelled")
            notified.ShouldNotBeNull().Errors.ShouldBe(moveOutcome.Errors);
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        retained.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        retained.FileDataTransferred.ShouldBe(0);
        retained.CurrentFileTransferBytesOffset.ShouldBe(0);
        (await fs.File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)).ShouldBe(controlBytes);
        var logs = await dbContext.GetDownloadTaskLogsAsync(key, null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.ShouldBeEmpty();
        logs.Value.Select(x => x.Status)
            .ShouldBe(
                scenario switch
                {
                    "cancelled" => [DownloadStatus.Moving, DownloadStatus.Moving, DownloadStatus.MovePaused],
                    "missing" or "incomplete-keep" => [DownloadStatus.MoveError, DownloadStatus.MoveError],
                    _ =>
                    [
                        DownloadStatus.Moving,
                        DownloadStatus.Moving,
                        DownloadStatus.MoveError,
                        DownloadStatus.MoveError,
                    ],
                }
            );
        logs.Value.Last()
            .Message.ShouldBe(
                scenario == "cancelled"
                    ? $"Download {target.FileName} transitioned to status: {DownloadStatus.MovePaused}"
                    : notified!.ToString()
            );
        var controlLogs = await dbContext.GetDownloadTaskLogsAsync(control.ToKey(), null, null, CancellationToken);
        controlLogs.IsSuccess.ShouldBeTrue();
        controlLogs.Errors.ShouldBeEmpty();
        controlLogs.Value.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        var scheduler = Moq.Mock.Get(context.Scheduler);
        if (scenario == "cancelled")
            scheduler.VerifyNoOtherCalls();
        else
            scheduler.Verify(
                x =>
                    x.ScheduleJob(
                        It.Is<ITrigger>(t =>
                            t.JobKey.Equals(MoveDownloadFileJob.GetJobKey(key.Id))
                            && t.Key.Name == $"{MoveDownloadFileJob.GetJobKey(key.Id).Name}_Retry_move-job-test"
                        ),
                        It.IsAny<ScheduleJobOptions>(),
                        token
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(PlexMediaType.Movie, DownloadStatus.MovePaused)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.MovePaused)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.MovePaused)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.MovePaused)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.MovePaused)]
    [Arguments(PlexMediaType.Movie, DownloadStatus.Stopped)]
    [Arguments(PlexMediaType.Episode, DownloadStatus.Stopped)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.Stopped)]
    [Arguments(PlexMediaType.PhotoImage, DownloadStatus.Stopped)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.Stopped)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.Paused)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.Paused)]
    [Arguments(PlexMediaType.MusicTrack, DownloadStatus.Completed)]
    [Arguments(PlexMediaType.OtherVideos, DownloadStatus.Completed)]
    public async Task ShouldLeaveFilesAndStatusUnchanged_WhenQueuedJobIsNotAuthorizedToMove(
        PlexMediaType family,
        DownloadStatus status
    )
    {
        // Arrange
        await SetupDatabase(11003, c =>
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
                var album = FakeData
                    .GetDownloadTaskPhotoFolder(new Seed(11003))
                    .RuleFor(x => x.Files, _ => FakeData.GetDownloadTaskPhotoImageFile(new Seed(11004)).Generate(1))
                    .Generate();
                var photo = album.Files.Single();
                foreach (var node in new DownloadTaskBase[] { album, photo })
                {
                    node.PlexServerId = library.PlexServerId;
                    node.PlexLibraryId = library.Id;
                }
                dbContext.DownloadTaskPhotoFolders.Add(album);
                await dbContext.SaveChangesAsync(CancellationToken);
                target = photo;
                break;
            default:
                target =
                    family == PlexMediaType.Movie
                        ? await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)
                        : await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
                break;
        }
        var key = target.ToKey();
        await dbContext.SetDownloadStatus(key, status);
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(status);
        SetupFileSystem(fs => fs.AddFile(target.DownloadFilePath, new MockFileData(new byte[] { 1, 2, 3, 4 })));
        var context = SetupJobContext(key);
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        context.Result.ShouldBeNull();
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(status);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.FileDataTransferred.ShouldBe(target.FileDataTransferred);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(target.CurrentFileTransferBytesOffset);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(target.DownloadFilePath, CancellationToken)).ShouldBe(
            new byte[] { 1, 2, 3, 4 }
        );
        fs.File.Exists(target.DestinationFilePath).ShouldBeFalse();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<MoveDownloadFileFromFileTaskCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CleanUpDownloadTaskFoldersCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldContainCompletionExceptionAndQueueNext_WhenCompletedStatusDispatchThrows(
        PlexMediaType family
    )
    {
        // Arrange
        await SetupDatabase(11004, c =>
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
        target.DataTotal = 4;
        target.FileDataTransferred = 4;
        target.CurrentFileTransferBytesOffset = 4;
        target.Percentage = 100;
        target.DownloadStatus = DownloadStatus.MoveFinished;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        SetupFileSystem(fs => fs.AddFile(target.DestinationFilePath, new MockFileData(new byte[] { 1, 2, 3, 4 })));
        Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
        var context = SetupJobContext(key);
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.GetLifecycleRevision(key.Id))
            .Returns(0L)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnFileMovedAsync(key, target.DestinationFilePath, 4))
            .ThrowsAsync(new InvalidOperationException("completion dispatch failed"))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken.None))
            .Returns<MoveDownloadFileFromFileTaskCommand, CancellationToken>(
                (c, ct) => Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>().ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<CleanUpDownloadTaskFoldersCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        var persisted = (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken))!;
        persisted.DownloadStatus.ShouldBe(DownloadStatus.MoveFinished);
        persisted.FileDataTransferred.ShouldBe(4);
        persisted.CurrentFileTransferBytesOffset.ShouldBe(4);
        persisted.Percentage.ShouldBe(100);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(target.DestinationFilePath, CancellationToken)).ShouldBe(
            new byte[] { 1, 2, 3, 4 }
        );
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<MoveFileWithResumeCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments("automatic")]
    [Arguments("retry")]
    [Arguments("paused-again")]
    [Arguments("pause-after-admission")]
    [Arguments("stop-after-admission")]
    [Arguments("restart-after-admission")]
    [Arguments("requeue-after-admission")]
    [Arguments("download-pause-after-admission")]
    [Arguments("repeat-after-admission")]
    public async Task ShouldRespectNewerStatusAndScheduleWaitingEpisode_WhenStaleMoveFires(string scenario)
    {
        await SetupDatabase(11007, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });
        var db = IDbContext;
        var movie = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var episode = await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken);
        byte[] bytes = [11, 23, 37, 41];
        movie.DataReceived = movie.DataTotal = bytes.Length;
        movie.FileDataTransferred = movie.CurrentFileTransferBytesOffset = 2;
        var manual = scenario is "paused-again" or "repeat-after-admission";
        var afterAdmission = scenario.EndsWith("-after-admission", StringComparison.Ordinal);
        var winner = scenario switch
        {
            "stop-after-admission" => DownloadStatus.Stopped,
            "restart-after-admission" => DownloadStatus.Restarting,
            "requeue-after-admission" => DownloadStatus.Queued,
            "download-pause-after-admission" => DownloadStatus.Paused,
            _ => DownloadStatus.MovePaused,
        };
        movie.DownloadStatus =
            manual ? DownloadStatus.MovePaused
            : scenario == "retry" ? DownloadStatus.MoveError
            : DownloadStatus.DownloadFinished;
        episode.DownloadStatus = DownloadStatus.DownloadFinished;
        await db.SaveChangesAsync(CancellationToken);
        var key = movie.ToKey();
        var next = episode.ToKey();
        var context = SetupJobContext(key, CancellationToken, manual || scenario == "retry" ? 0L : null);
        if (scenario == "retry")
            context.MergedJobDataMap[MoveDownloadFileJob.RetryCountKey] = 1;
        if (scenario == "automatic")
            context.MergedJobDataMap["resumeManualPause"] = true; // An old Boolean is not a revision.
        SetupFileSystem(fs =>
        {
            fs.AddFile(movie.DownloadFilePath, new MockFileData(bytes));
            fs.AddFile(movie.DestinationFilePath, new MockFileData(bytes[..2]));
        });
        SetupDependencies(b => b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>());
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.StartMoveDownloadFileJob(next, CancellationToken.None, null))
            .ReturnOk()
            .Verifiable(Times.Once());

        var dispatcher = Mock.Create<DownloadTaskUpdateDispatcher>();
        if (manual)
            Mock.Mock<IDownloadTaskUpdateDispatcher>()
                .Setup(x => x.GetLifecycleRevision(key.Id))
                .Returns(() => dispatcher.GetLifecycleRevision(key.Id))
                .Verifiable(Times.Exactly(afterAdmission ? 2 : 1));
        async Task SupersedeAsync()
        {
            if (manual)
            {
                await dispatcher.OnStatusChangedAsync(key, DownloadStatus.MovePaused, CancellationToken);
                dispatcher.GetLifecycleRevision(key.Id).ShouldBe(1L);
            }
            else
                (await db.SetDownloadStatus(key, winner)).ShouldBe(1);
        }
        if (afterAdmission)
        {
            Mock.Mock<IDownloadManagerSettings>().SetupGet(x => x.KeepCompletedInDownloadFolder).Returns(false);
            Mock.Mock<ICommandExecutor>()
                .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken))
                .Returns<MoveDownloadFileFromFileTaskCommand, CancellationToken>(
                    async (command, ct) =>
                    {
                        await SupersedeAsync();
                        return await Mock.Create<MoveDownloadFileFromFileTaskCommandHandler>()
                            .ExecuteAsync(command, ct);
                    }
                )
                .Verifiable(Times.Once());
        }
        else
            await SupersedeAsync();

        await Sut.Execute(context, CancellationToken);

        if (afterAdmission)
            context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        else
            context.Result.ShouldBeNull();
        var saved = await db.DownloadTaskMovieFile.AsNoTracking().SingleAsync(CancellationToken);
        (
            saved.ToKey(),
            saved.DownloadStatus,
            saved.DataReceived,
            saved.FileDataTransferred,
            saved.CurrentFileTransferBytesOffset
        ).ShouldBe((key, winner, 4L, 2L, 2L));
        (await db.GetDownloadStatusAsync(next)).ShouldBe(DownloadStatus.DownloadFinished);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(movie.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        (await fs.File.ReadAllBytesAsync(movie.DestinationFilePath, CancellationToken)).ShouldBe(bytes[..2]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Moq.Mock.Get(context.Scheduler).VerifyNoOtherCalls();
        moves.Verify();
        moves.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished)]
    [Arguments(DownloadStatus.AutoMovePaused)]
    public async Task ShouldScheduleNextFileWithoutReselectingCurrentJob_WhenCancelledBeforeLookup(
        DownloadStatus status
    )
    {
        // Arrange
        await SetupDatabase(11008, config => config.MovieDownloadTasksCount = 2);
        var db = IDbContext;
        var files = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var current = files[0];
        var next = files[1];
        current.DownloadStatus = status;
        current.FileDataTransferred = current.CurrentFileTransferBytesOffset = 19;
        next.DownloadStatus = DownloadStatus.DownloadFinished;
        db.Entry(current).Property(nameof(current.CreatedAt)).CurrentValue = DateTime.UnixEpoch;
        db.Entry(next).Property(nameof(next.CreatedAt)).CurrentValue = DateTime.UnixEpoch.AddMinutes(1);
        await db.SaveChangesAsync(CancellationToken);
        SetupDependencies(b => b.RegisterType<MoveDownloadFileJobQueue>().As<IMoveDownloadFileQueue>());
        Mock.Mock<IHostApplicationLifetime>().SetupGet(x => x.ApplicationStopping).Returns(CancellationToken.None);
        var moves = Mock.Mock<IMoveDownloadFileScheduler>();
        moves
            .Setup(x => x.StartMoveDownloadFileJob(next.ToKey(), CancellationToken.None, null))
            .ReturnOk()
            .Verifiable(Times.Once());
        var context = SetupJobContext(current.ToKey(), new CancellationToken(canceled: true));

        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Cancelled);
        var saved = (await db.GetDownloadTaskFileAsync(current.ToKey(), CancellationToken)).ShouldNotBeNull();
        (saved.DownloadStatus, saved.FileDataTransferred, saved.CurrentFileTransferBytesOffset).ShouldBe(
            (status, 19L, 19L)
        );
        (await db.GetDownloadStatusAsync(next.ToKey())).ShouldBe(DownloadStatus.DownloadFinished);
        moves.Verify();
        moves.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Moq.Mock.Get(context.Scheduler).VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("superseded")]
    [Arguments("cancelled")]
    [Arguments("failed")]
    public async Task ShouldSkipCleanupAndContinueQueue_WhenCompletionIsNotCommitted(string outcome)
    {
        // Arrange
        await SetupDatabase(11006, c => c.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var target = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        target.DownloadStatus = DownloadStatus.MoveFinished;
        dbContext.Entry(target).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        var key = target.ToKey();
        var context = SetupJobContext(key);
        var movedFile = new MovedDownloadFile(target.DestinationFilePath, 4);
        var completion = outcome switch
        {
            "cancelled" => ResultExtensions.TaskIsCancelled("completion"),
            "failed" => Result.Fail("completion failed"),
            _ => Result.Ok(),
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken.None))
            .ReturnsAsync(Result.Ok(movedFile))
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnFileMovedAsync(key, movedFile.FilePath, movedFile.FinalBytes))
            .ReturnsAsync((false, completion))
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        if (outcome == "superseded")
            context.Result.ShouldBeNull();
        else
        {
            var job = context.Result.ShouldBeOfType<BackgroundJobResult>();
            job.Status.ShouldBe(outcome == "cancelled" ? JobStatus.Cancelled : JobStatus.Failed);
            if (outcome == "failed")
                job.ErrorSummary.ShouldBe("completion failed");
        }
        Moq.Mock.Get(context.Scheduler).VerifyNoOtherCalls();
        (await dbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(DownloadStatus.MoveFinished);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CleanUpDownloadTaskFoldersCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }

    [Test]
    [Arguments("{")]
    [Arguments("{}")]
    public async Task ShouldFailAndContinueQueueWithoutMovingFiles_WhenMoveKeyIsMalformedOrIncomplete(string keyJson)
    {
        // Arrange
        await SetupDatabase(11006, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var key = (await db.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        await db.SetDownloadStatus(key, DownloadStatus.DownloadFinished);
        var context = SetupJobContext(key, CancellationToken);
        context.MergedJobDataMap["downloadTaskKey"] = keyJson;
        var queue = Mock.Mock<IMoveDownloadFileQueue>();
        queue.Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None)).ReturnOk().Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, CancellationToken);

        // Assert
        var failure = context.Result.ShouldBeOfType<BackgroundJobResult>();
        failure.Status.ShouldBe(JobStatus.Failed);
        failure.ErrorSummary.ShouldNotBeNullOrWhiteSpace();
        (await db.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.DownloadFinished);
        Mock.Mock<ITelemetry>()
            .Verify(x => x.SetMoveDownloadJobContext(It.IsAny<DownloadTaskKey>(), It.IsAny<int>()), Times.Never());
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        queue.Verify();
        queue.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(DownloadTaskType.MovieData, false)]
    [Arguments(DownloadTaskType.EpisodeData, false)]
    [Arguments(DownloadTaskType.MusicTrackData, false)]
    [Arguments(DownloadTaskType.PhotoAsset, false)]
    [Arguments(DownloadTaskType.OtherVideoData, false)]
    [Arguments(DownloadTaskType.MovieData, true)]
    public async Task ShouldLeaveControlTaskAndBytesUntouched_WhenTaskOrPayloadDoesNotExist(
        DownloadTaskType type,
        bool missingPayload
    )
    {
        // Arrange
        await SetupDatabase(11005, c => c.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var control = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var before = (
            control.DownloadStatus,
            control.FileDataTransferred,
            control.CurrentFileTransferBytesOffset,
            control.Percentage,
            control.DirectoryMeta
        );
        var key = new DownloadTaskKey
        {
            Id = Guid.Parse("24ea01c9-5755-435c-a0cd-a17a11704045"),
            Type = type,
            PlexServerId = control.PlexServerId,
            PlexLibraryId = control.PlexLibraryId,
        };
        (await dbContext.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldBeNull();
        byte[] bytes = [99, 100];
        SetupFileSystem(fs => fs.AddFile(control.DownloadFilePath, new MockFileData(bytes)));
        var context = SetupJobContext(key);
        if (missingPayload)
            context.MergedJobDataMap.Clear();
        Guid? executingFileId = missingPayload ? null : key.Id;
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, executingFileId))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, context.CancellationToken);

        // Assert
        if (missingPayload)
        {
            var failure = context.Result.ShouldBeOfType<BackgroundJobResult>();
            failure.Status.ShouldBe(JobStatus.Failed);
            failure.ErrorSummary.ShouldNotBeNullOrWhiteSpace();
            Mock.Mock<ITelemetry>()
                .Verify(x => x.SetMoveDownloadJobContext(It.IsAny<DownloadTaskKey>(), It.IsAny<int>()), Times.Never());
        }
        else
            context.Result.ShouldBeNull();
        var retained = (await dbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))!;
        (
            retained.DownloadStatus,
            retained.FileDataTransferred,
            retained.CurrentFileTransferBytesOffset,
            retained.Percentage,
            retained.DirectoryMeta
        ).ShouldBe(before);
        var fs = Mock.Container.Resolve<IFileSystem>();
        (await fs.File.ReadAllBytesAsync(control.DownloadFilePath, CancellationToken)).ShouldBe(bytes);
        fs.File.Exists(control.DestinationFilePath).ShouldBeFalse();
        var logs = await dbContext.GetDownloadTaskLogsAsync(control.ToKey(), null, null, CancellationToken);
        logs.IsSuccess.ShouldBeTrue();
        logs.Errors.ShouldBeEmpty();
        logs.Value.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<MoveDownloadFileFromFileTaskCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<CleanUpDownloadTaskFoldersCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, executingFileId), Times.Once());
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<SendNotificationResult>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldCompleteMoveFinishedTask_WhenLibraryIsDisabledMidTransfer()
    {
        // Arrange
        await SetupDatabase(11020, c => c.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        var target = await dbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = target.ToKey();
        (await dbContext.SetDownloadStatus(key, DownloadStatus.DownloadFinished)).ShouldBe(1);
        var context = SetupJobContext(key);
        var movedFile = new MovedDownloadFile(target.DestinationFilePath, 1024);

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<MoveDownloadFileFromFileTaskCommand>(c => c.Key == key), CancellationToken.None))
            .Returns(async () =>
            {
                // Disable the library mid-move after committing MoveFinished.
                (await dbContext.SetDownloadStatus(key, DownloadStatus.MoveFinished)).ShouldBe(1);
                (
                    await dbContext
                        .PlexLibraries.Where(x => x.Id == key.PlexLibraryId)
                        .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
                ).ShouldBe(1);
                return Result.Ok(movedFile);
            })
            .Verifiable(Times.Once());
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x => x.OnFileMovedAsync(key, movedFile.FilePath, movedFile.FinalBytes))
            .ReturnsAsync((true, Result.Ok()))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<CleanUpDownloadTaskFoldersCommand>(c => c.DownloadTaskKey == key), CancellationToken.None)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken.None, key.Id))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        await Sut.Execute(context, CancellationToken.None);

        // Assert
        context.Result.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
    }
}
