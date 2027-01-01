using Autofac.Features.Indexed;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class DownloadJobFoldersUnitTests : BaseUnitTest<DownloadJob>
{
    [Test]
    [Arguments(null, DownloadDestinationSource.Library, false)]
    [Arguments(null, DownloadDestinationSource.Library, true)]
    [Arguments(null, DownloadDestinationSource.SavedFolder, false)]
    [Arguments(IntegrationType.Radarr, DownloadDestinationSource.Library, false)]
    [Arguments(IntegrationType.Sonarr, DownloadDestinationSource.Library, false)]
    [Arguments(null, DownloadDestinationSource.Custom, false)]
    [Arguments(null, DownloadDestinationSource.Custom, true)]
    [Arguments(null, DownloadDestinationSource.Legacy, false)]
    public async Task ShouldPersistOnlyTheSelectedLeafBeforeClientSelection_WhenResolvingFolders(
        IntegrationType? integration,
        DownloadDestinationSource source,
        bool resume
    )
    {
        // Arrange
        var tv = integration == IntegrationType.Sonarr;
        await SetupDatabase(39421, c =>
        {
            c.MovieDownloadTasksCount = 2;
            c.PlexMovieLibraryCount = 1;
            c.SonarrIntegrationCount = tv ? 1 : 0;
            c.RadarrIntegrationCount = integration == IntegrationType.Radarr ? 1 : 0;
            if (tv)
            {
                c.PlexTvShowLibraryCount = 1;
                c.TvShowDownloadTasksCount = 1;
                c.TvShowSeasonDownloadTasksCount = 1;
                c.TvShowEpisodeDownloadTasksCount = 1;
            }
        });
        var db = IDbContext;
        var movies = await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        DownloadTaskFileBase file = tv
            ? await db.DownloadTaskTvShowEpisodeFile.AsTracking().SingleAsync(CancellationToken)
            : movies[0];
        var control = movies[1];
        var key = file.ToKey();
        var assigned = new FolderPath
        {
            Id = 11,
            DisplayName = "Assigned",
            DirectoryPath = "/assigned",
            FolderType = FolderType.DownloadFolder,
            MediaType = PlexMediaType.None,
        };
        var selected = new FolderPath
        {
            Id = 12,
            DisplayName = "Selected",
            DirectoryPath = "/selected",
            FolderType = FolderType.MovieFolder,
            MediaType = PlexMediaType.Movie,
        };
        db.FolderPaths.AddRange(assigned, selected);
        var staging = await db
            .FolderPaths.AsTracking()
            .SingleAsync(x => x.Id == FolderTypeDefaults.DefaultDownloadFolderId, CancellationToken);
        staging.DirectoryPath = source == DownloadDestinationSource.Custom ? "/original/." : "/current";
        if (tv)
        {
            var owner = await db.SonarrIntegrations.AsTracking().SingleAsync(CancellationToken);
            owner.DownloadFolderId = assigned.Id;
            file.SonarrIntegrationId = owner.Id;
        }
        else if (integration == IntegrationType.Radarr)
        {
            var owner = await db.RadarrIntegrations.AsTracking().SingleAsync(CancellationToken);
            owner.DownloadFolderId = assigned.Id;
            file.RadarrIntegrationId = owner.Id;
        }
        var library = await db
            .PlexLibraries.AsTracking()
            .SingleAsync(x => x.Id == file.PlexLibraryId, CancellationToken);
        library.DefaultDestinationId = integration == IntegrationType.Radarr ? selected.Id : null;
        var family = await db
            .FolderPaths.AsTracking()
            .SingleAsync(x => x.Id == library.Type.ToDefaultDestinationFolderId(), CancellationToken);
        family.DirectoryPath = "/family";
        file.DestinationFolderPathId = source == DownloadDestinationSource.SavedFolder ? selected.Id : null;
        var before = file.DirectoryMeta with
        {
            DestinationSource = source,
            RequiresIntegrationFolder = integration is not null,
            DownloadRootPath = resume && source != DownloadDestinationSource.Custom ? "/current" : "/original",
            DestinationRootPath = resume && source != DownloadDestinationSource.Custom ? "/family" : "/specified",
        };
        db.Entry(file).CurrentValues.SetValues(new { DirectoryMeta = before });
        file.DataReceived = resume ? 4 : 0;
        await db.SaveChangesAsync(CancellationToken);
        var pinned = source is DownloadDestinationSource.Legacy or DownloadDestinationSource.Custom;
        var expected = before with
        {
            DownloadRootPath =
                source == DownloadDestinationSource.Custom && !resume ? "/original/."
                : pinned ? "/original"
                : integration is null ? "/current"
                : "/assigned",
            DestinationRootPath =
                pinned ? "/specified"
                : source == DownloadDestinationSource.SavedFolder || integration == IntegrationType.Radarr ? "/selected"
                : "/family",
            MoveDestinationWasAbsent = false,
        };
        var directory = expected.GetDownloadDirectory(key.Type);
        var persisted = (await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken)).ShouldNotBeNull();
        (persisted.DirectoryMeta, persisted.DownloadStatus, persisted.DataReceived).ShouldBe(
            (before, DownloadStatus.Queued, file.DataReceived)
        );
        SetupFileSystem(fs =>
        {
            fs.AddDirectory(directory);
            if (resume)
                fs.AddFile(file.DownloadFilePath, new MockFileData("keep"));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var executor = Mock.Mock<ICommandExecutor>();
        if (!resume && source != DownloadDestinationSource.Legacy)
            executor
                .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(directory, file.DataTotal), CancellationToken))
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        DownloadTaskDirectory? atSelection = null;
        executor
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .Returns(async () =>
            {
                atSelection = (await IDbContext.GetDownloadTaskFileAsync(key, CancellationToken))?.DirectoryMeta;
                return Result.Ok(PlexDownloadClientType.Direct);
            })
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client.Setup(x => x.Start(key, CancellationToken)).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Direct]).Returns(client.Object).Verifiable(Times.Once());
        var job = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));
        var context = CreateContext(key);

        // Act
        await job.Execute(context, CancellationToken);

        // Assert
        BackgroundJobTerminalOutcome.From(context, null).Status.ShouldBe(JobStatus.Completed);
        atSelection.ShouldBe(expected);
        if (resume)
            (await Mock.Container.Resolve<IFile>().ReadAllTextAsync(file.DownloadFilePath, CancellationToken)).ShouldBe(
                "keep"
            );
        (await IDbContext.GetDownloadTaskFileAsync(control.ToKey(), CancellationToken))
            .ShouldNotBeNull()
            .DirectoryMeta.ShouldBe(control.DirectoryMeta);
        executor.Verify();
        client.Verify();
        clients.Verify();
    }

    [Test]
    [Arguments("received")]
    [Arguments("transferred")]
    [Arguments("snapshot")]
    [Arguments("partial")]
    [Arguments("plain")]
    [Arguments("occupied-target")]
    [Arguments("custom")]
    [Arguments("invalid-custom")]
    [Arguments("missing-selection")]
    [Arguments("missing-integration")]
    [Arguments("failed-cleanup")]
    [Arguments("legacy-plain")]
    [Arguments("capacity")]
    [Arguments("denied")]
    public async Task ShouldKeepBothRootsAndRequireManualRecovery_WhenRefreshIsUnsafe(string reason)
    {
        // Arrange
        await SetupDatabase(39422, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var folder = await db.GetDownloadFolder();
        var before = file.DirectoryMeta with
        {
            DownloadRootPath = reason is "invalid-custom" or "transferred" or "failed-cleanup"
                ? folder.DirectoryPath
                : "/previous",
            RequiresIntegrationFolder = reason == "missing-integration",
            RestartCleanupRequired = reason == "failed-cleanup",
            DestinationRootPath = reason == "invalid-custom" ? "relative" : "/previous-destination",
            DestinationSource = reason switch
            {
                "custom" or "invalid-custom" or "failed-cleanup" => DownloadDestinationSource.Custom,
                "missing-selection" => DownloadDestinationSource.SavedFolder,
                _ => DownloadDestinationSource.Library,
            },
            MoveDestinationWasAbsent = true,
        };
        db.Entry(file).CurrentValues.SetValues(new { DirectoryMeta = before });
        file.DestinationFolderPathId = null;
        if (reason == "legacy-plain")
            file.FileName = new string('a', 243) + ".mkv";
        file.DataReceived = reason == "received" ? 17 : 0;
        file.FileDataTransferred = reason == "transferred" ? 19 : 0;
        if (reason == "snapshot")
            file.DirectDownloadSnapshot = new DirectDownloadSnapshot
            {
                FileName = file.DownloadFilePath.RemoveReapTempSuffix(),
                DownloadingFileExtension = FilePathExtensions.TempDownloadFileSuffix,
                SaveProgress = 0,
                Status = 1,
                TotalFileSize = file.DataTotal,
                Urls = [],
                Chunks = [],
                IsSupportDownloadInRange = true,
            };
        await db.SaveChangesAsync(CancellationToken);
        var target = before with { DownloadRootPath = folder.DirectoryPath };
        var directory = target.GetDownloadDirectory(key.Type);
        var artifact = reason switch
        {
            "partial" => file.DownloadFilePath,
            "plain" => file.DownloadFilePath.RemoveReapTempSuffix(),
            "legacy-plain" => Path.Combine(file.DownloadDirectory, file.FileName),
            "occupied-target" => Path.Combine(directory, file.FileName.AddReaparrTempSuffixToFileName(directory)),
            _ => null,
        };
        SetupFileSystem(fs =>
        {
            if (artifact is not null)
                fs.AddFile(artifact, new MockFileData("keep"));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var executor = Mock.Mock<ICommandExecutor>();
        if (reason is "capacity" or "denied")
            executor
                .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(directory, file.DataTotal), CancellationToken))
                .ReturnsAsync(
                    reason == "denied"
                        ? Result.Fail(new DownloadDirectoryAccessDeniedError(directory))
                        : Result.Fail(new DownloadDirectoryStorageError(directory, new Error("disk full")))
                )
                .Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x => x.PublishAsync(It.IsAny<SendNotificationResult>(), CancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var context = CreateContext(key);

        // Act
        await Sut.Execute(context, CancellationToken);

        // Assert
        context.Result.ShouldBeOfType<BackgroundJobResult>().Status.ShouldBe(JobStatus.Failed);
        var expectedStatus = reason is "capacity" or "failed-cleanup"
            ? DownloadStatus.StorageError
            : DownloadStatus.Paused;
        var after = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (after.ToKey(), after.DownloadStatus, after.DirectoryMeta).ShouldBe((key, expectedStatus, before));
        (after.DataReceived, after.FileDataTransferred, after.DirectDownloadSnapshot?.FileName).ShouldBe(
            (file.DataReceived, file.FileDataTransferred, file.DirectDownloadSnapshot?.FileName)
        );
        var candidates = await IDbContext.GetDownloadQueueCandidatesAsync(
            key.PlexServerId,
            [DownloadStatus.StorageError, DownloadStatus.Paused],
            CancellationToken
        );
        var selection = Mock.Create<DownloadQueue>().GetNextDownloadTask(candidates, out _);
        (selection.IsSuccess, selection.Errors.Count).ShouldBe((true, 0));
        if (reason == "capacity")
            selection.Value.ShouldNotBeNull().Id.ShouldBe(key.Id);
        else
            selection.Value.ShouldBeNull();
        if (artifact is not null)
            (await Mock.Container.Resolve<IFile>().ReadAllTextAsync(artifact, CancellationToken)).ShouldBe("keep");
        executor.Verify(
            x => x.Send(It.IsAny<DeterminePlexDownloadClientCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        executor.Verify();
        executor.VerifyNoOtherCalls();
        publisher.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldAllowCleanSameRootDownload_WhenPlainFileExistsOrRetainedSavedFolderWasDeleted(bool retained)
    {
        // Arrange
        await SetupDatabase(39423, c => c.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        var key = file.ToKey();
        var staging = await db.GetDownloadFolder();
        var before = file.DirectoryMeta with
        {
            DownloadRootPath = staging.DirectoryPath,
            DestinationRootPath = retained ? string.Empty : "/movies",
            DestinationSource = retained ? DownloadDestinationSource.SavedFolder : DownloadDestinationSource.Library,
            KeepCompletedInDownloadFolder = retained,
        };
        db.Entry(file).CurrentValues.SetValues(new { DirectoryMeta = before });
        file.DestinationFolderPathId = retained ? 99 : null;
        file.DataReceived = 0;
        await db.SaveChangesAsync(CancellationToken);
        var plainPath = file.DownloadFilePath.RemoveReapTempSuffix();
        var directory = file.DownloadDirectory;
        SetupFileSystem(fs =>
        {
            fs.AddDirectory(directory);
            fs.AddFile(plainPath, new MockFileData("existing"));
        });
        SetupDependencies(b =>
            b.RegisterType<DownloadTaskUpdateDispatcher>().As<IDownloadTaskUpdateDispatcher>().SingleInstance()
        );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new EnsureDownloadDirectoryCommand(directory, file.DataTotal), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(It.Is<DeterminePlexDownloadClientCommand>(c => c.DownloadTaskKey == key), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(PlexDownloadClientType.Direct))
            .Verifiable(Times.Once());
        var client = Mock.Mock<IPlexDownloadClient>();
        client.Setup(x => x.Start(key, CancellationToken)).ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        client.Setup(x => x.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable(Times.Once());
        var clients = new Mock<IIndex<PlexDownloadClientType, IPlexDownloadClient>>(MockBehavior.Strict);
        clients.Setup(x => x[PlexDownloadClientType.Direct]).Returns(client.Object).Verifiable(Times.Once());
        var job = Mock.Create<DownloadJob>(new NamedParameter("plexDownloadClientFactory", clients.Object));
        var context = CreateContext(key);

        // Act
        await job.Execute(context, CancellationToken);

        // Assert
        BackgroundJobTerminalOutcome.From(context, null).Status.ShouldBe(JobStatus.Completed);
        (await Mock.Container.Resolve<IFile>().ReadAllTextAsync(plainPath, CancellationToken)).ShouldBe("existing");
        executor.Verify();
        client.Verify();
        clients.Verify();
    }

    private static IJobExecutionContext CreateContext(DownloadTaskKey key)
    {
        var payload = new DownloadJobPayload(key).ToJobDataMap();
        var job = JobBuilder
            .Create<DownloadJob>()
            .WithIdentity(DownloadJob.GetJobKey(key.Id))
            .UsingJobData(payload)
            .Build();
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(job);
        context.SetupGet(x => x.MergedJobDataMap).Returns(payload);
        context.SetupGet(x => x.FireInstanceId).Returns("folder-refresh");
        context.SetupProperty(x => x.Result);
        return context.Object;
    }
}
