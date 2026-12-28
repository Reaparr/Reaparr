using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class DownloadTaskCreationReportUnitTests
{
    [Test]
    public void ShouldAddCountsAndUnionRootIds_WhenReportsAreCombined()
    {
        // Arrange
        var sharedRootId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var leftOnlyRootId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var rightOnlyRootId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var left = new DownloadTaskCreationReport { Movies = 1, RootTaskIds = [sharedRootId, leftOnlyRootId] };
        var right = new DownloadTaskCreationReport { Episodes = 2, RootTaskIds = [sharedRootId, rightOnlyRootId] };

        // Act
        var combined = left + right;

        // Assert
        combined.Movies.ShouldBe(1);
        combined.Episodes.ShouldBe(2);
        combined.RootTaskIds.Order().ShouldBe(new[] { sharedRootId, leftOnlyRootId, rightOnlyRootId }.Order());
    }
}

public class CreateDownloadTasksCommandHandlerUnitTests : BaseCommandUnitTest<CreateDownloadTasksCommand>
{
    [Test]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.PhotoImage)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldRejectIntegratedBatchBeforeDispatch_WhenAnotherFamilyIsUnsupported(
        PlexMediaType unsupported
    )
    {
        var movie = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            PlexServerId = 1,
            PlexLibraryId = 2,
            MediaIds = [3],
            Qualities = [],
            SelectionKind = null,
        };
        var second = movie with
        {
            Type = unsupported,
            SelectionKind = unsupported switch
            {
                PlexMediaType.PhotoAlbum => PhotoItemKind.Album,
                PlexMediaType.PhotoImage => PhotoItemKind.Asset,
                _ => null,
            },
        };
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(
                new CreateDownloadTasksRequest(
                    [movie, second],
                    integration: new IntegrationIdentity(
                        IntegrationType.Sonarr,
                        Guid.Parse("00000000-0000-0000-0000-000000000001")
                    )
                )
            )
        );
        result.ToResult().Has400BadRequestError().ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldCreateDirectPhotoFolderAndFile_AndReportPhotoFolderAndImageCounts()
    {
        // Arrange
        await SetupDatabase(62501, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var media = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var request = new CreateDownloadTasksRequest(
            [CreatePhotoAssetSelection(media)],
            customDestinationFolderPath: "/create-target"
        );
        var command = new CreateDownloadTasksCommand(request);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<GenerateDownloadTaskPhotoImagesCommand>(c => c.Request == request), CancellationToken)
            )
            .Returns(
                (GenerateDownloadTaskPhotoImagesCommand c, CancellationToken ct) =>
                    new GenerateDownloadTaskPhotoImagesCommandHandler(Serilog.Log.Logger, dbContext).ExecuteAsync(c, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { media.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var folder = await dbContext.DownloadTaskPhotoFolders.Include(x => x.Files).SingleAsync(CancellationToken);
        result.Value.PhotoFolders.ShouldBe(1);
        result.Value.PhotoImages.ShouldBe(1);
        result.Value.RootTaskIds.ShouldBe([folder.Id]);
        var file = folder.Files.Single();
        file.ParentId.ShouldBe(folder.Id);
        file.DirectoryMeta.DestinationRootPath.ShouldBe("/create-target");
        (await dbContext.DownloadTaskPhotoImageFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldKeepOtherFamilyValidationAndNotDispatchPhotoGenerator_WhenQualityIsInvalid()
    {
        // Arrange
        await SetupDatabase(62502, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoCount = 1;
        });
        var media = await IDbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var command = new CreateDownloadTasksCommand(
            new CreateDownloadTasksRequest([
                CreatePhotoAssetSelection(
                    media,
                    [
                        new PlexMediaQualityDTO
                        {
                            MediaId = media.Id,
                            DataId = media.Id,
                            MediaDataType = PlexMediaType.PhotoImage,
                            VideoQuality = VideoQuality.Unknown,
                        },
                    ]
                ),
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.Movie,
                    SelectionKind = null,
                    PlexServerId = media.PlexServerId,
                    PlexLibraryId = media.PlexLibraryId,
                    MediaIds = [media.Id],
                    Qualities = [],
                },
            ])
        );

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.ToResult().Has400BadRequestError().ShouldBeTrue();
        result.Errors.ShouldContain(x => x.Message == "Photo selections must not include quality or part selectors.");
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<DownloadTaskCreationReport>>>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        (await IDbContext.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
        (await IDbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldReturnGeneratorFailureWithoutNotification_WhenPhotoGeneratorFails()
    {
        // Arrange
        await SetupDatabase(62503, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoCount = 1;
        });
        var media = await IDbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var request = new CreateDownloadTasksRequest([CreatePhotoAssetSelection(media)]);
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskPhotoImagesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>("photo generator failed"))
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x => x.PublishAsync(It.IsAny<CheckDownloadQueueEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(new CreateDownloadTasksCommand(request));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRejectMissingSelectionsWithoutDispatchingGenerators(bool nullRequest)
    {
        // Arrange
        var command = nullRequest
            ? new CreateDownloadTasksCommand((CreateDownloadTasksRequest)null!)
            : new CreateDownloadTasksCommand([]);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ICommand<Result<DownloadTaskCreationReport>>>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<CheckDownloadQueueEvent>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
    }

    [Test]
    public async Task ShouldWakeEachRequestedServerOnce_WhenSelectionsRepeatAcrossMediaTypes()
    {
        // Arrange
        var movie = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = 7,
            PlexLibraryId = 11,
            MediaIds = [10],
            Qualities = [],
        };
        var command = new CreateDownloadTasksCommand([
            movie,
            movie with
            {
                PlexServerId = 2,
                PlexLibraryId = 20,
            },
            movie with
            {
                Type = PlexMediaType.Episode,
                PlexLibraryId = 12,
            },
        ]);
        Mock.SetupCommand(It.IsAny<GenerateDownloadTaskMoviesCommand>)
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { Movies = 2 }));
        Mock.SetupCommand(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>)
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { Episodes = 1 }));
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { 7, 2 })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (result.Value.Movies, result.Value.Episodes, result.Value.Total).ShouldBe((2, 1, 3));
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GenerateDownloadTaskMoviesCommand>(), CancellationToken), Times.Once);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), CancellationToken), Times.Once);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.Season)]
    [Arguments(PlexMediaType.Episode)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldStopWithoutQueueNotification_WhenNonPhotoGeneratorFails(PlexMediaType failedType)
    {
        // Arrange
        var command = new CreateDownloadTasksCommand([
            new DownloadMediaDTO
            {
                Type = failedType,
                SelectionKind = null,
                PlexServerId = 1,
                PlexLibraryId = 11,
                MediaIds = [101],
                Qualities = [],
            },
        ]);
        var error = new Error("Generation failure");
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMoviesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.Movie ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowsCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.TvShow ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.Season ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.Episode ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMusicArtistsCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.MusicArtist ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMusicAlbumsCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.MusicAlbum ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMusicTracksCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.MusicTrack ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskOtherVideosCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(failedType == PlexMediaType.OtherVideos ? Times.Once() : Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().ShouldBeSameAs(error);
        executor.Verify();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<CheckDownloadQueueEvent>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<INotificationHubService>()
            .Verify(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()), Times.Never());
    }

    [Test]
    public async Task ShouldAdmitOneMovieAndWakeOnce_WhenTwoRequestsOverlap()
    {
        // Arrange
        await SetupDatabase(62517, config =>
        {
            config.MovieCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        using var db = IDbContext;
        var movie = await db.PlexMovies.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        movie.MediaDataList.Select(x => x.PlexApiPartId).Distinct().Count().ShouldBe(2);
        (await db.DownloadTaskMovie.AnyAsync(CancellationToken)).ShouldBeFalse();
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = movie.PlexServerId,
            PlexLibraryId = movie.PlexLibraryId,
            MediaIds = [movie.Id],
            Qualities = [],
        };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMoviesCommand>(), CancellationToken))
            .Returns(
                async (ICommand<Result<DownloadTaskCreationReport>> command, CancellationToken token) =>
                {
                    if (entered.TrySetResult())
                        await release.Task.WaitAsync(token);
                    using var context = IDbContext;
                    return await new GenerateDownloadTaskMoviesCommandHandler(Serilog.Log.Logger, context).ExecuteAsync(
                        (GenerateDownloadTaskMoviesCommand)command,
                        token
                    );
                }
            );
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { movie.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);

        // Act
        var first = TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand([selection, selection with { KeepCompletedInDownloadFolder = true }])
        );
        await entered.Task.WaitAsync(CancellationToken);
        var second = TestHandlerExecuteAsync<DownloadTaskCreationReport>(new CreateDownloadTasksCommand([selection]));
        var dispatchedBeforeCommit = executor.Invocations.Count;
        release.SetResult();
        var results = await Task.WhenAll(first, second);

        // Assert
        dispatchedBeforeCommit.ShouldBe(1);
        results.ShouldAllBe(x => x.IsSuccess && x.Errors.Count == 0);
        results.Select(x => x.Value.Total).ShouldBe([1, 0]);
        using var after = IDbContext;
        var root = await after.DownloadTaskMovie.Include(x => x.Children).SingleAsync(CancellationToken);
        root.PlexApiRatingKey.ShouldBe(movie.PlexApiRatingKey);
        foreach (var result in results)
            result.Value.RootTaskIds.ShouldBe([root.Id]);
        root.Children.Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal))
            .Order()
            .ShouldBe(movie.MediaDataList.Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.Size)).Order());
        root.Children.ShouldAllBe(x => x.DirectoryMeta.KeepCompletedInDownloadFolder);
        var logs = await after
            .DownloadTaskMovieFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskMovieId, x.DownloadTaskFileId, x.Status))
            .ShouldBe(root.Children.OrderBy(x => x.Id).Select(x => (root.Id, x.Id, DownloadStatus.Queued)));
        executor.Verify(
            x => x.Send(It.IsAny<GenerateDownloadTaskMoviesCommand>(), CancellationToken),
            Times.Exactly(2)
        );
        executor.VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldStillWakeAdmittedServers_WhenLaterFamilyFails(bool cancelled)
    {
        // Arrange
        var movie = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = 7,
            PlexLibraryId = 11,
            MediaIds = [10],
            Qualities = [],
        };
        var tvShow = movie with { Type = PlexMediaType.TvShow };
        var command = new CreateDownloadTasksCommand([movie, tvShow, movie with { Type = PlexMediaType.MusicTrack }]);
        var movieRootId = Guid.Parse("00000000-0000-0000-0000-000000000007");
        IError failure = cancelled
            ? new ExceptionalError(new OperationCanceledException())
            : new Error("Generation failure");
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMoviesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { Movies = 1, RootTaskIds = [movieRootId] }))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowsCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(failure))
            .Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { 7 })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Single().ShouldBeSameAs(failure);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPersistAllFiveFamiliesAndReportEveryCreatedTask_WhenSelectionsAreMixed()
    {
        // Arrange
        await SetupDatabase(62504, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        var movie = await dbContext.PlexMovies.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var show = await dbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
                    .ThenInclude(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var artist = await dbContext
            .PlexMusicArtists.Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
                    .ThenInclude(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var photo = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var video = await dbContext.PlexOtherVideos.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.Movie,
                    SelectionKind = null,
                    PlexServerId = movie.PlexServerId,
                    PlexLibraryId = movie.PlexLibraryId,
                    MediaIds = [movie.Id],
                    Qualities = [],
                },
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.TvShow,
                    SelectionKind = null,
                    PlexServerId = show.PlexServerId,
                    PlexLibraryId = show.PlexLibraryId,
                    MediaIds = [show.Id],
                    Qualities = [],
                },
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicArtist,
                    SelectionKind = null,
                    PlexServerId = artist.PlexServerId,
                    PlexLibraryId = artist.PlexLibraryId,
                    MediaIds = [artist.Id],
                    Qualities = [],
                },
                CreatePhotoAssetSelection(photo),
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.OtherVideos,
                    SelectionKind = null,
                    PlexServerId = video.PlexServerId,
                    PlexLibraryId = video.PlexLibraryId,
                    MediaIds = [video.Id],
                    Qualities = [],
                },
            ],
            customDestinationFolderPath: "/mixed-target"
        );
        UseRealGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { movie.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(new CreateDownloadTasksCommand(request));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Movies.ShouldBe(1);
        result.Value.TvShows.ShouldBe(1);
        result.Value.Seasons.ShouldBe(1);
        result.Value.Episodes.ShouldBe(1);
        result.Value.MusicArtists.ShouldBe(1);
        result.Value.MusicAlbums.ShouldBe(1);
        result.Value.MusicTracks.ShouldBe(1);
        result.Value.PhotoFolders.ShouldBe(1);
        result.Value.PhotoImages.ShouldBe(1);
        result.Value.OtherVideos.ShouldBe(1);
        result.Value.Total.ShouldBe(10);
        (await dbContext.DownloadTaskTvShowSeason.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTvShowEpisode.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMusicAlbums.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMusicTracks.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMovieFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTvShowEpisodeFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTrackFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskPhotoImageFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        var rootTaskIds = new[]
        {
            await dbContext.DownloadTaskMovie.Select(x => x.Id).SingleAsync(CancellationToken),
            await dbContext.DownloadTaskTvShow.Select(x => x.Id).SingleAsync(CancellationToken),
            await dbContext.DownloadTaskMusicArtists.Select(x => x.Id).SingleAsync(CancellationToken),
            await dbContext.DownloadTaskPhotoFolders.Select(x => x.Id).SingleAsync(CancellationToken),
            await dbContext.DownloadTaskOtherVideos.Select(x => x.Id).SingleAsync(CancellationToken),
        };
        result.Value.RootTaskIds.Order().ShouldBe(rootTaskIds.Order());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.TvShow, "server")]
    [Arguments(PlexMediaType.Season, "server")]
    [Arguments(PlexMediaType.Episode, "server")]
    [Arguments(PlexMediaType.TvShow, "mixed")]
    [Arguments(PlexMediaType.Season, "mixed")]
    [Arguments(PlexMediaType.Episode, "mixed")]
    [Arguments(PlexMediaType.TvShow, "later")]
    [Arguments(PlexMediaType.Season, "later")]
    [Arguments(PlexMediaType.Episode, "later")]
    [Arguments(PlexMediaType.TvShow, "foreign-child")]
    [Arguments(PlexMediaType.Season, "foreign-child")]
    public async Task ShouldRejectForeignTvSelectionsBeforePreviewOrPersistence(PlexMediaType type, string mismatch)
    {
        // Arrange
        await SetupDatabase(62514, config =>
        {
            config.PlexServerCount = 2;
            config.PlexTvShowLibraryCount = 2;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var shows = await db
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = shows[0];
        var other = shows.Single(x => x.PlexServerId == target.PlexServerId && x.PlexLibraryId != target.PlexLibraryId);
        var foreignServer = shows.First(x => x.PlexServerId != target.PlexServerId);
        int SelectedId(PlexTvShow show) =>
            type switch
            {
                PlexMediaType.TvShow => show.Id,
                PlexMediaType.Season => show.Seasons.Single().Id,
                PlexMediaType.Episode => show.Seasons.Single().Episodes.Single().Id,
                _ => throw new ArgumentOutOfRangeException(nameof(type)),
            };
        var selection = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = target.PlexServerId,
            PlexLibraryId = target.PlexLibraryId,
            MediaIds = [SelectedId(target)],
            Qualities = [],
        };
        List<DownloadMediaDTO> selections = mismatch switch
        {
            "server" => [selection with { PlexServerId = foreignServer.PlexServerId }],
            "mixed" => [selection with { MediaIds = [SelectedId(target), SelectedId(other)] }],
            "later" => [selection, selection with { PlexLibraryId = other.PlexLibraryId }],
            "foreign-child" =>
            [
                selection,
                selection with
                {
                    Type = PlexMediaType.Episode,
                    MediaIds = [other.Seasons.Single().Episodes.Single().Id],
                },
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(mismatch)),
        };
        (await db.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
        UseTvGenerators();

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand(selections), CancellationToken);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(new CreateDownloadTasksRequest(selections))
        );

        // Assert
        preview.IsFailed.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(1);
        preview.ToResult().Has400BadRequestError().ShouldBeTrue();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ToResult().Has400BadRequestError().ShouldBeTrue();
        using var after = IDbContext;
        (await after.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowSeason.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowEpisode.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowEpisodeFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.Episode, false, false, false)]
    [Arguments(PlexMediaType.Episode, true, false, false)]
    [Arguments(PlexMediaType.Episode, false, false, true)]
    [Arguments(PlexMediaType.Episode, false, true, true)]
    [Arguments(PlexMediaType.Season, false, true, true)]
    [Arguments(PlexMediaType.TvShow, false, false, true)]
    [Arguments(PlexMediaType.Season, false, false, false)]
    [Arguments(PlexMediaType.Season, false, true, false)]
    [Arguments(PlexMediaType.Season, true, false, false)]
    [Arguments(PlexMediaType.TvShow, true, false, false)]
    public async Task ShouldPreviewOnlyTheQueuedEpisodeVersion_WhenSelectionsOverlapOrQualityIsAutomatic(
        PlexMediaType type,
        bool selectSecondPart,
        bool tied,
        bool stale
    )
    {
        // Arrange
        var seed = await SetupDatabase(62507, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        var db = IDbContext;
        var episode = await db
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var single = episode.MediaDataList.Single();
        db.Entry(single)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiMediaId = 81001L,
                    PlexApiPartId = 82001L,
                    VideoQuality = VideoQuality.UHD_4K,
                    Size = 4000L,
                }
            );
        var multipart = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate(2);
        for (var index = 0; index < multipart.Count; index++)
        {
            db.Entry(multipart[index])
                .CurrentValues.SetValues(
                    new
                    {
                        PlexTvShowEpisodeId = episode.Id,
                        episode.PlexServerId,
                        episode.PlexLibraryId,
                        episode.PlexApiRatingKey,
                        PlexApiMediaId = 81002L,
                        PlexApiPartId = 82002L + index,
                        VideoQuality = tied ? VideoQuality.UHD_4K : VideoQuality.FullHD,
                        Size = index == 0 ? 400L : 600L,
                        OriginalFilename = $"episode.cd{index + 1}.mkv",
                    }
                );
        }
        episode.MediaSize = 5000;
        db.PlexTvShowEpisodeData.AddRange(multipart);
        await db.SaveChangesAsync(CancellationToken);
        episode.MediaDataList.Select(x => x.PlexApiPartId).Order().ShouldBe([82001, 82002, 82003]);
        multipart.Min(x => x.Id).ShouldBeGreaterThan(single.Id);
        (await db.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken)).ShouldBeEmpty();
        var direct = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = episode.PlexLibraryId,
            MediaIds = [episode.Id],
            Qualities =
                selectSecondPart ? [multipart[1].ToPlexMediaQuality(), single.ToPlexMediaQuality()]
                : stale ? [single.ToPlexMediaQuality() with { DataId = int.MaxValue }]
                : [],
        };
        var selections = new List<DownloadMediaDTO>();
        if (type != PlexMediaType.Episode)
            selections.Add(
                direct with
                {
                    Type = type,
                    MediaIds = [type == PlexMediaType.Season ? episode.TvShowSeasonId : episode.TvShowId],
                    Qualities = [],
                }
            );
        if (type == PlexMediaType.Episode || selectSecondPart || stale)
            selections.Add(direct);
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { episode.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand(selections), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(new CreateDownloadTasksRequest(selections))
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(0);
        created.IsSuccess.ShouldBeTrue();
        created.Errors.Count.ShouldBe(0);
        (created.Value.TvShows, created.Value.Seasons, created.Value.Episodes).ShouldBe(
            (type == PlexMediaType.TvShow ? 1 : 0, type == PlexMediaType.Episode ? 0 : 1, 1)
        );
        var root = await db.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        created.Value.RootTaskIds.ShouldBe([root.Id]);
        var queuedEpisode = root.Children.Single().Children.Single();
        queuedEpisode.PlexApiRatingKey.ShouldBe(episode.PlexApiRatingKey);
        var expected = selectSecondPart || tied ? multipart : [single];
        var files = queuedEpisode.Children.OrderBy(x => x.PlexApiPartId).ToList();
        files
            .Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal, x.DownloadStatus, x.ParentId))
            .ShouldBe(
                expected.Select(x =>
                    (x.PlexApiMediaId, x.PlexApiPartId, x.Size, DownloadStatus.Queued, queuedEpisode.Id)
                )
            );
        var total = files.Sum(x => x.DataTotal);
        var shown = preview.Value.ToList().ToDTO();
        var show = shown.Previews.Single();
        var season = show.Children.Single();
        var leaf = season.Children.Single();
        (shown.TotalSize, show.Size, season.Size, leaf.Size).ShouldBe((total, total, total, total));
        leaf.Qualities.Select(x => (x.MediaId, x.DataId, x.VideoQuality, x.MediaDataType))
            .ShouldBe(
                expected.OrderBy(x => x.Id).Select(x => (episode.Id, x.Id, x.VideoQuality, PlexMediaType.Episode))
            );
        season.Qualities.Single().ShouldBe(leaf.Qualities.First());
        show.Qualities.Single().ShouldBe(leaf.Qualities.First());
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldPreviewAndQueueOnlyLocalEpisodeVersions_WhenAnotherSelectionCarriesAConflictingSelector(
        bool automatic,
        bool sameLibrary
    )
    {
        // Arrange
        var seed = await SetupDatabase(62519, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = sameLibrary ? 1 : 2;
            config.TvShowCount = sameLibrary ? 2 : 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var episodes = await db
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.MediaDataList)
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        episodes.Count.ShouldBe(2);
        var control = episodes[0];
        var target = episodes[1];
        (target.PlexLibraryId == control.PlexLibraryId).ShouldBe(sameLibrary);
        target.TvShowId.ShouldNotBe(control.TvShowId);
        var controlPart = control.MediaDataList.Single();
        var original = target.MediaDataList.Single();
        db.Entry(original).CurrentValues.SetValues(new { VideoQuality = VideoQuality.HD, Size = 1000L });
        var alternate = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate();
        db.Entry(alternate)
            .CurrentValues.SetValues(
                new
                {
                    PlexTvShowEpisodeId = target.Id,
                    target.PlexLibraryId,
                    target.PlexServerId,
                    target.PlexApiRatingKey,
                    PlexApiMediaId = original.PlexApiMediaId + 1,
                    PlexApiPartId = original.PlexApiPartId + 1,
                    VideoQuality = VideoQuality.UHD_4K,
                    Size = 4000L,
                }
            );
        db.PlexTvShowEpisodeData.Add(alternate);
        await db.SaveChangesAsync(CancellationToken);
        target.MediaDataList.Count.ShouldBe(2);
        (await db.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        var expected = automatic ? alternate : original;
        var conflict = automatic ? original : alternate;
        var first = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            PlexServerId = control.PlexServerId,
            PlexLibraryId = control.PlexLibraryId,
            MediaIds = [control.Id],
            Qualities = [conflict.ToPlexMediaQuality()],
        };
        List<DownloadMediaDTO> selections =
        [
            first,
            first with
            {
                PlexLibraryId = target.PlexLibraryId,
                MediaIds = [target.Id, int.MaxValue],
                Qualities = automatic ? [] : [original.ToPlexMediaQuality()],
            },
        ];
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { target.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand(selections), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(selections)
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var replay = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(selections)
        );
        replay.IsSuccess.ShouldBeTrue();
        replay.Errors.ShouldBeEmpty();
        replay.Value.Total.ShouldBe(0);
        var shown = preview.Value.OrderBy(x => x.Id).ToList();
        shown
            .Select(x => (x.Id, x.Size, x.Children.Single().Children.Single().Qualities.Single().DataId))
            .ShouldBe(
                new[]
                {
                    (control.TvShowId, controlPart.Size, controlPart.Id),
                    (target.TvShowId, expected.Size, expected.Id),
                }.OrderBy(x => x.TvShowId)
            );
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        (created.Value.Episodes, created.Value.Total).ShouldBe((2, 2));
        using var after = IDbContext;
        var roots = await after
            .DownloadTaskTvShow.IncludeAll()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        created.Value.RootTaskIds.Order().ShouldBe(roots.Select(x => x.Id).Order());
        replay.Value.RootTaskIds.Order().ShouldBe(roots.Select(x => x.Id).Order());
        var files = roots.Select(x => x.Children.Single().Children.Single().Children.Single()).ToList();
        files
            .Select(x => (x.PlexLibraryId, x.PlexApiRatingKey, x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal))
            .ShouldBe(
                new[] { controlPart, expected }.Select(x =>
                    (x.PlexLibraryId, x.PlexApiRatingKey, x.PlexApiMediaId, x.PlexApiPartId, x.Size)
                ),
                ignoreOrder: true
            );
        var logs = await after.DownloadTaskTvShowEpisodeFileLogs.ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.Status))
            .OrderBy(x => x.DownloadTaskFileId)
            .ShouldBe(files.OrderBy(x => x.Id).Select(x => (x.Id, DownloadStatus.Queued)));
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPreviewAndQueueEachFirstRequestedVersion_WhenEpisodeSelectionsSpanTwoSeasons()
    {
        // Arrange
        var seed = await SetupDatabase(62508, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 2;
            config.TvShowEpisodeCount = 1;
        });
        var db = IDbContext;
        var episodes = await db
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.MediaDataList)
            .OrderBy(x => x.TvShowSeasonId)
            .ToListAsync(CancellationToken);
        episodes.Count.ShouldBe(2);
        var originals = episodes.Select(x => x.MediaDataList.Single()).ToList();
        var alternatives = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate(2);
        for (var index = 0; index < episodes.Count; index++)
        {
            var episode = episodes[index];
            var size = 1000L + index;
            db.Entry(originals[index]).CurrentValues.SetValues(new { Size = size, VideoQuality = VideoQuality.HD });
            db.Entry(alternatives[index])
                .CurrentValues.SetValues(
                    new
                    {
                        PlexTvShowEpisodeId = episode.Id,
                        episode.PlexServerId,
                        episode.PlexLibraryId,
                        episode.PlexApiRatingKey,
                        Size = 4000L,
                        VideoQuality = VideoQuality.UHD_4K,
                    }
                );
            episode.MediaSize = size + 4000L;
        }
        db.PlexTvShowEpisodeData.AddRange(alternatives);
        await db.SaveChangesAsync(CancellationToken);
        episodes.ShouldAllBe(x => x.MediaDataList.Count == 2);
        (await db.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken)).ShouldBeEmpty();
        var season = new DownloadMediaDTO
        {
            Type = PlexMediaType.Season,
            SelectionKind = null,
            PlexServerId = episodes[0].PlexServerId,
            PlexLibraryId = episodes[0].PlexLibraryId,
            MediaIds = [episodes[0].TvShowSeasonId],
            Qualities = [],
        };
        var direct = season with
        {
            Type = PlexMediaType.Episode,
            MediaIds = [episodes[1].Id],
            Qualities = [originals[1].ToPlexMediaQuality()],
        };
        List<DownloadMediaDTO> selections =
        [
            season,
            season with
            {
                MediaIds = [episodes[1].TvShowSeasonId],
                KeepCompletedInDownloadFolder = true,
            },
            direct,
            direct with
            {
                MediaIds = [episodes[0].Id, episodes[1].Id],
                Qualities = [originals[0].ToPlexMediaQuality(), alternatives[1].ToPlexMediaQuality()],
            },
        ];
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { season.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand(selections), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(new CreateDownloadTasksRequest(selections))
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(0);
        created.IsSuccess.ShouldBeTrue();
        created.Errors.Count.ShouldBe(0);
        (created.Value.TvShows, created.Value.Seasons, created.Value.Episodes).ShouldBe((0, 2, 2));
        var root = await db.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        created.Value.RootTaskIds.ShouldBe([root.Id]);
        var files = root.Children.SelectMany(x => x.Children).SelectMany(x => x.Children).ToList();
        files
            .OrderBy(x => x.PlexApiRatingKey)
            .Select(x => (x.PlexApiRatingKey, x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal, x.DownloadStatus))
            .ShouldBe(
                originals
                    .OrderBy(x => x.PlexApiRatingKey)
                    .Select(x => (x.PlexApiRatingKey, x.PlexApiMediaId, x.PlexApiPartId, x.Size, DownloadStatus.Queued))
            );
        var show = preview.Value.Single();
        (show.Id, show.Size, show.ChildCount).ShouldBe((episodes[0].TvShowId, files.Sum(x => x.DataTotal), 2));
        show.Children.OrderBy(x => x.Id)
            .Select(x =>
                (
                    x.Id,
                    x.Size,
                    x.Children.Single().Id,
                    x.Children.Single().Size,
                    x.Children.Single().Qualities.Single().DataId
                )
            )
            .ShouldBe(
                episodes.Select(
                    (episode, i) =>
                        (episode.TvShowSeasonId, originals[i].Size, episode.Id, originals[i].Size, originals[i].Id)
                )
            );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(1, 2, false)]
    [Arguments(2, 1, false)]
    [Arguments(1, 2, true)]
    [Arguments(2, 1, true)]
    public async Task ShouldQueueOnlyMissingEpisodes_WhenRequestingTheWholeShowAfterOneEpisode(
        int seasonCount,
        int episodesPerSeason,
        bool firstCompleted
    )
    {
        // Arrange
        await SetupDatabase(62505, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = seasonCount;
            config.TvShowEpisodeCount = episodesPerSeason;
        });
        using var db = IDbContext;
        var show = await db
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .SingleAsync(CancellationToken);
        show.Seasons.Count.ShouldBe(seasonCount);
        show.Seasons.ShouldAllBe(season => season.Episodes.Count == episodesPerSeason);
        var episodes = show.Seasons.SelectMany(x => x.Episodes).OrderBy(x => x.Id).ToList();
        var episodeSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            PlexServerId = show.PlexServerId,
            PlexLibraryId = show.PlexLibraryId,
            MediaIds = [episodes[0].Id],
            Qualities = [],
        };
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { show.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));
        var initial = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(new CreateDownloadTasksRequest([episodeSelection]))
        );
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.Count.ShouldBe(0);
        initial.Value.Episodes.ShouldBe(1);
        var firstFile = await db.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        firstFile.PlexApiRatingKey.ShouldBe(episodes[0].PlexApiRatingKey);
        firstFile.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        if (firstCompleted)
        {
            var completed = await db.DownloadTaskTvShow.AsTracking().IncludeAll().SingleAsync(CancellationToken);
            completed.SetDownloadStatus(DownloadStatus.Completed);
            await db.SaveChangesAsync(CancellationToken);
        }
        var wholeShow = new CreateDownloadTasksCommand(
            new CreateDownloadTasksRequest([
                episodeSelection with
                {
                    Type = PlexMediaType.TvShow,
                    MediaIds = [show.Id],
                },
            ])
        );

        // Act
        var filled = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(wholeShow);
        var repeated = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(wholeShow);

        // Assert
        filled.IsSuccess.ShouldBeTrue();
        filled.Errors.Count.ShouldBe(0);
        (filled.Value.TvShows, filled.Value.Seasons, filled.Value.Episodes, filled.Value.Total).ShouldBe(
            (0, seasonCount - 1, 1, seasonCount)
        );
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.Count.ShouldBe(0);
        repeated.Value.Total.ShouldBe(0);
        var root = await db.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        filled.Value.RootTaskIds.ShouldBe([root.Id]);
        repeated.Value.RootTaskIds.ShouldBe([root.Id]);
        root.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        root.Children.Single(x => x.Children.Any(e => e.PlexApiRatingKey == episodes[1].PlexApiRatingKey))
            .DownloadStatus.ShouldBe(DownloadStatus.Queued);
        (await db.GetDownloadStatusAsync(firstFile.ToKey())).ShouldBe(
            firstCompleted ? DownloadStatus.Completed : DownloadStatus.Queued
        );
        root.Children.Count.ShouldBe(seasonCount);
        foreach (var season in show.Seasons)
        {
            var queuedSeason = root.Children.Single(x => x.PlexApiRatingKey == season.PlexApiRatingKey);
            queuedSeason
                .Children.Select(x => x.PlexApiRatingKey)
                .Order()
                .ShouldBe(season.Episodes.Select(x => x.PlexApiRatingKey).Order());
        }
        var children = root.Children.SelectMany(x => x.Children).ToList();
        children
            .Single(x => x.PlexApiRatingKey == episodes[0].PlexApiRatingKey)
            .Children.Single()
            .Id.ShouldBe(firstFile.Id);
        var files = children.Select(x => x.Children.Single().Id).Order().ToList();
        var loggedFiles = await db
            .DownloadTaskTvShowEpisodeFileLogs.Select(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        loggedFiles.Order().ShouldBe(files);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.TvShow, false)]
    [Arguments(PlexMediaType.Season, false)]
    [Arguments(PlexMediaType.TvShow, true)]
    public async Task ShouldInheritEachParentsPlacement_WhenExpandingDifferentTvSelections(
        PlexMediaType type,
        bool overrideSeasons
    )
    {
        // Arrange
        await SetupDatabase(62506, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 2;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var shows = await db
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var ids = shows.Select(s => type == PlexMediaType.TvShow ? s.Id : s.Seasons.Single().Id).ToList();
        var both = new DownloadMediaDTO
        {
            Type = type,
            MediaIds = ids,
            SelectionKind = null,
            Qualities = [],
            PlexLibraryId = shows[0].PlexLibraryId,
            PlexServerId = shows[0].PlexServerId,
        };
        List<DownloadMediaDTO> selections =
        [
            both,
            both with
            {
                MediaIds = [ids[0]],
                KeepCompletedInDownloadFolder = true,
            },
        ];
        if (overrideSeasons)
        {
            selections.Add(both with { Type = PlexMediaType.Season, MediaIds = [shows[0].Seasons.Single().Id] });
            selections.Add(
                both with
                {
                    Type = PlexMediaType.Season,
                    MediaIds = [shows[1].Seasons.Single().Id],
                    KeepCompletedInDownloadFolder = true,
                }
            );
        }
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { both.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(selections)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (result.Value.TvShows, result.Value.Seasons, result.Value.Episodes).ShouldBe(
            (type == PlexMediaType.TvShow ? 2 : 0, 2, 2)
        );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        using var after = IDbContext;
        var files = await after.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken);
        (await after.DownloadTaskTvShowEpisodeFileLogs.Select(x => x.DownloadTaskFileId).ToListAsync(CancellationToken))
            .Order()
            .ShouldBe(files.Select(x => x.Id).Order());
        files
            .Select(x => (x.PlexApiRatingKey, x.DirectoryMeta.KeepCompletedInDownloadFolder))
            .OrderBy(x => x.PlexApiRatingKey)
            .ShouldBe(
                shows
                    .Select(
                        (s, i) =>
                            (s.Seasons.Single().Episodes.Single().PlexApiRatingKey, i == (overrideSeasons ? 1 : 0))
                    )
                    .OrderBy(x => x.PlexApiRatingKey)
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldQueueOnlyPreviewedShows_WhenSelectionIncludesSeasonlessShows(bool includeValid)
    {
        await SetupDatabase(62512, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 2;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var shows = await db.PlexTvShows.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var empty = shows[0];
        var valid = shows[1];
        (await db.PlexTvShowSeason.Where(x => x.TvShowId == empty.Id).ExecuteDeleteAsync(CancellationToken)).ShouldBe(
            1
        );
        var episode = await db.PlexTvShowEpisodes.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        episode.TvShowId.ShouldBe(valid.Id);
        var part = episode.MediaDataList.Single();
        var selections = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.TvShow,
                SelectionKind = null,
                PlexServerId = empty.PlexServerId,
                PlexLibraryId = empty.PlexLibraryId,
                MediaIds = includeValid ? [empty.Id, valid.Id] : [empty.Id],
                Qualities = [],
            },
        };
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { valid.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(includeValid ? Times.Once() : Times.Never());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(includeValid ? Times.Once() : Times.Never());
        var command = new CreateDownloadTasksCommand(new CreateDownloadTasksRequest(selections));

        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand(selections), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var repeat = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(0);
        created.IsSuccess.ShouldBeTrue();
        created.Errors.Count.ShouldBe(0);
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Errors.Count.ShouldBe(0);
        repeat.Value.Total.ShouldBe(0);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        using var after = IDbContext;
        if (!includeValid)
        {
            preview.Value.ShouldBeEmpty();
            created.Value.Total.ShouldBe(0);
            created.Value.RootTaskIds.ShouldBeEmpty();
            repeat.Value.RootTaskIds.ShouldBeEmpty();
            (await after.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
            (await after.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
            (await after.DownloadTaskTvShowEpisodeFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
            return;
        }
        var shown = preview.Value.Single();
        (shown.Id, shown.Children.Single().Children.Single().Id, shown.Size).ShouldBe(
            (valid.Id, episode.Id, part.Size)
        );
        (created.Value.TvShows, created.Value.Seasons, created.Value.Episodes, created.Value.Total).ShouldBe(
            (1, 1, 1, 3)
        );
        var root = await after.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        root.PlexApiRatingKey.ShouldBe(valid.PlexApiRatingKey);
        created.Value.RootTaskIds.ShouldBe([root.Id]);
        repeat.Value.RootTaskIds.ShouldBe([root.Id]);
        var queued = root.Children.Single().Children.Single();
        queued.PlexApiRatingKey.ShouldBe(episode.PlexApiRatingKey);
        var file = queued.Children.Single();
        (file.PlexApiPartId, file.DataTotal, file.DownloadStatus).ShouldBe(
            (part.PlexApiPartId, part.Size, DownloadStatus.Queued)
        );
        var log = await after.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken);
        (log.DownloadTaskFileId, log.DownloadTaskTvShowId, log.Status).ShouldBe(
            (file.Id, root.Id, DownloadStatus.Queued)
        );
    }

    [Test]
    [Arguments(PlexMediaType.TvShow, true, false)]
    [Arguments(PlexMediaType.TvShow, false, false)]
    [Arguments(PlexMediaType.Season, true, false)]
    [Arguments(PlexMediaType.Season, false, false)]
    [Arguments(PlexMediaType.TvShow, true, true)]
    [Arguments(PlexMediaType.TvShow, false, true)]
    [Arguments(PlexMediaType.Season, true, true)]
    [Arguments(PlexMediaType.Season, false, true)]
    public async Task ShouldQueueOnlySeasonsWithEpisodes_WhenSelectionIncludesEmptySeasons(
        PlexMediaType type,
        bool populated,
        bool keepPartlessEpisodes
    )
    {
        // Arrange
        await SetupDatabase(62513, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 2;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var show = await db.PlexTvShows.SingleAsync(CancellationToken);
        var seasons = await db.PlexTvShowSeason.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        var emptyId = seasons[0].Id;
        var emptyEpisodes = db.PlexTvShowEpisodes.Where(x => !populated || x.TvShowSeasonId == emptyId);
        if (keepPartlessEpisodes)
        {
            var ids = emptyEpisodes.Select(x => x.Id);
            (
                await db
                    .PlexTvShowEpisodeData.Where(x => ids.Contains(x.PlexTvShowEpisodeId))
                    .ExecuteDeleteAsync(CancellationToken)
            ).ShouldBe(populated ? 1 : 2);
            (await db.PlexTvShowEpisodes.CountAsync(CancellationToken)).ShouldBe(2);
        }
        else
            (await emptyEpisodes.ExecuteDeleteAsync(CancellationToken)).ShouldBe(populated ? 1 : 2);
        (await db.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        var selection = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = show.PlexServerId,
            PlexLibraryId = show.PlexLibraryId,
            MediaIds = type == PlexMediaType.TvShow ? [show.Id] : [emptyId, seasons[1].Id],
            Qualities = [],
        };
        var command = new CreateDownloadTasksCommand(new CreateDownloadTasksRequest([selection]));
        UseTvGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { show.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(populated ? Times.Once() : Times.Never());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(populated ? Times.Once() : Times.Never());

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand([selection]), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var repeat = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Errors.ShouldBeEmpty();
        repeat.Value.Total.ShouldBe(0);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        if (!populated)
        {
            preview.Value.ShouldBeEmpty();
            created.Value.Total.ShouldBe(0);
            created.Value.RootTaskIds.ShouldBeEmpty();
            repeat.Value.RootTaskIds.ShouldBeEmpty();
            (await db.GetDownloadSnapshotByServerAsync(show.PlexServerId, CancellationToken)).ShouldBeEmpty();
            (await db.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskTvShowEpisodeFile.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskTvShowEpisodeFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
            return;
        }
        var episode = await db
            .PlexTvShowEpisodes.Include(x => x.MediaDataList)
            .SingleAsync(x => x.TvShowSeasonId == seasons[1].Id, CancellationToken);
        var part = episode.MediaDataList.Single();
        var shown = preview.Value.Single().Children.Single();
        shown.Size.ShouldBe(part.Size);
        shown.Children.Single().Qualities.Single().DataId.ShouldBe(part.Id);
        (shown.Id, shown.Children.Single().Id).ShouldBe((seasons[1].Id, episode.Id));
        (created.Value.TvShows, created.Value.Seasons, created.Value.Episodes).ShouldBe(
            (type == PlexMediaType.TvShow ? 1 : 0, 1, 1)
        );
        var root = await db.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        created.Value.RootTaskIds.ShouldBe([root.Id]);
        repeat.Value.RootTaskIds.ShouldBe([root.Id]);
        var season = root.Children.Single();
        season.PlexApiRatingKey.ShouldBe(seasons[1].PlexApiRatingKey);
        var queuedEpisode = season.Children.Single();
        queuedEpisode.PlexApiRatingKey.ShouldBe(episode.PlexApiRatingKey);
        var file = queuedEpisode.Children.Single();
        (file.PlexApiMediaId, file.PlexApiPartId, file.DataTotal).ShouldBe(
            (part.PlexApiMediaId, part.PlexApiPartId, part.Size)
        );
        var log = await db.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken);
        (
            log.DownloadTaskFileId,
            log.DownloadTaskTvShowEpisodeId,
            log.DownloadTaskTvShowSeasonId,
            log.DownloadTaskTvShowId,
            log.Status
        ).ShouldBe((file.Id, queuedEpisode.Id, season.Id, root.Id, DownloadStatus.Queued));
        await db.SetDownloadStatus(file.ToKey(), DownloadStatus.Completed);
        await db.DetermineDownloadStatus(file.ToKey(), CancellationToken);
        var snapshot = await db.GetDownloadSnapshotByServerAsync(show.PlexServerId, CancellationToken);
        var finished = snapshot.Single().Downloads.Single();
        (finished.Id, finished.Status, finished.Children.Single().Id, finished.Percentage).ShouldBe(
            (root.Id, DownloadStatus.Completed, season.Id, 100m)
        );
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist, PlexMediaType.MusicAlbum, false)]
    [Arguments(PlexMediaType.MusicArtist, PlexMediaType.MusicAlbum, true)]
    [Arguments(PlexMediaType.MusicArtist, PlexMediaType.MusicTrack, false)]
    [Arguments(PlexMediaType.MusicArtist, PlexMediaType.MusicTrack, true)]
    [Arguments(PlexMediaType.MusicAlbum, PlexMediaType.MusicTrack, false)]
    [Arguments(PlexMediaType.MusicAlbum, PlexMediaType.MusicTrack, true)]
    [Arguments(PlexMediaType.MusicArtist, PlexMediaType.MusicAlbum, false, true)]
    [Arguments(PlexMediaType.MusicArtist, PlexMediaType.MusicTrack, false, true)]
    [Arguments(PlexMediaType.MusicAlbum, PlexMediaType.MusicTrack, false, true)]
    public async Task ShouldRejectInvalidMusicChildrenBeforeCreatingTheirParent(
        PlexMediaType parentType,
        PlexMediaType childType,
        bool vanished,
        bool pendingDeletion = false
    )
    {
        // Arrange
        await SetupDatabase(62642, config =>
        {
            config.PlexServerCount = pendingDeletion ? 2 : 1;
            config.PlexMusicLibraryCount = pendingDeletion ? 1 : 2;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        using var db = IDbContext;
        var albums = await db
            .PlexMusicAlbums.Include(x => x.Tracks)
                .ThenInclude(x => x.MediaDataList)
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        albums.Count.ShouldBe(2);
        var album = albums[0];
        var other = albums[1];
        album.PlexLibraryId.ShouldNotBe(other.PlexLibraryId);
        album.Tracks.Single().MediaDataList.Count.ShouldBe(1);
        (await db.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
        var parent = new DownloadMediaDTO
        {
            Type = parentType,
            SelectionKind = null,
            PlexServerId = album.PlexServerId,
            PlexLibraryId = album.PlexLibraryId,
            MediaIds = [parentType == PlexMediaType.MusicArtist ? album.PlexArtistId : album.Id],
            Qualities = [],
        };
        var localId = childType == PlexMediaType.MusicAlbum ? album.Id : album.Tracks.Single().Id;
        var foreignId = childType == PlexMediaType.MusicAlbum ? other.Id : other.Tracks.Single().Id;
        if (pendingDeletion)
        {
            other.PlexServerId.ShouldNotBe(album.PlexServerId);
            var server = await db
                .PlexServers.AsTracking()
                .SingleAsync(x => x.Id == other.PlexServerId, CancellationToken);
            server.DeletionState = PlexServerDeletionState.Pending;
            await db.SaveChangesAsync(CancellationToken);
            (await db.PlexLibraries.AnyAsync(x => x.Id == other.PlexLibraryId, CancellationToken)).ShouldBeFalse();
            (await db.PlexMusicAlbums.AnyAsync(x => x.Id == other.Id, CancellationToken)).ShouldBeTrue();
            (await db.PlexMusicTracks.AnyAsync(x => x.PlexAlbumId == other.Id, CancellationToken)).ShouldBeTrue();
        }
        List<DownloadMediaDTO> selections =
        [
            parent,
            parent with
            {
                Type = childType,
                PlexServerId = pendingDeletion ? other.PlexServerId : album.PlexServerId,
                PlexLibraryId = pendingDeletion ? other.PlexLibraryId : album.PlexLibraryId,
                MediaIds = pendingDeletion ? [foreignId] : [localId, vanished ? int.MaxValue : foreignId],
            },
        ];
        UseRealGenerators();

        // Act
        var preview = await Mock.Create<GetMusicDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetMusicDownloadPreviewCommand(selections), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(selections)
        );

        // Assert
        preview.IsFailed.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(1);
        preview.ToResult().Has400BadRequestError().ShouldBeTrue();
        created.IsFailed.ShouldBeTrue();
        created.Errors.Count.ShouldBe(1);
        created.ToResult().Has400BadRequestError().ShouldBeTrue();
        using var after = IDbContext;
        (await after.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicAlbums.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicTracks.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicTrackFiles.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTrackFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist, false)]
    [Arguments(PlexMediaType.MusicArtist, true)]
    [Arguments(PlexMediaType.MusicAlbum, false)]
    [Arguments(PlexMediaType.MusicAlbum, true)]
    public async Task ShouldQueueOnlyPreviewedMusic_WhenTracksHaveNoFiles(PlexMediaType type, bool keepOneFile)
    {
        // Arrange
        await SetupDatabase(62625, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 2;
        });
        using var db = IDbContext;
        var artist = await db.PlexMusicArtists.SingleAsync(CancellationToken);
        var albums = await db.PlexMusicAlbums.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        albums.Length.ShouldBe(2);
        var track = await db
            .PlexMusicTracks.Where(x => x.PlexAlbumId == albums[1].Id)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        var part = await db.PlexMusicTrackData.SingleAsync(x => x.PlexTrackId == track.Id, CancellationToken);
        (
            await db
                .PlexMusicTrackData.Where(x => !keepOneFile || x.Id != part.Id)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(keepOneFile ? 3 : 4);
        (await db.PlexMusicTracks.CountAsync(CancellationToken)).ShouldBe(4);
        (await db.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
        var selection = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = artist.PlexServerId,
            PlexLibraryId = artist.PlexLibraryId,
            MediaIds = type == PlexMediaType.MusicArtist ? [artist.Id] : [albums[0].Id, albums[1].Id],
            Qualities = [],
        };
        var command = new CreateDownloadTasksCommand([selection]);
        UseRealGenerators();
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { artist.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(keepOneFile ? Times.Once() : Times.Never());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(keepOneFile ? Times.Once() : Times.Never());

        // Act
        var preview = await Mock.Create<GetMusicDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetMusicDownloadPreviewCommand([selection]), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var repeated = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.ShouldBeEmpty();
        repeated.Value.Total.ShouldBe(0);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        if (!keepOneFile)
        {
            preview.Value.ShouldBeEmpty();
            created.Value.Total.ShouldBe(0);
            created.Value.RootTaskIds.ShouldBeEmpty();
            repeated.Value.RootTaskIds.ShouldBeEmpty();
            (await db.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskMusicAlbums.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskMusicTracks.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskMusicTrackFiles.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await db.DownloadTaskTrackFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
            return;
        }

        var shown = preview.Value.Single();
        var shownAlbum = shown.Children.Single();
        var shownTrack = shownAlbum.Children.Single();
        (shown.Id, shownAlbum.Id, shownTrack.Id, shownTrack.Qualities.Single().DataId, shown.Size).ShouldBe(
            (artist.Id, albums[1].Id, track.Id, part.Id, part.Size)
        );
        (created.Value.MusicArtists, created.Value.MusicAlbums, created.Value.MusicTracks).ShouldBe(
            (type == PlexMediaType.MusicArtist ? 1 : 0, 1, 1)
        );
        var root = await db.DownloadTaskMusicArtists.SingleAsync(CancellationToken);
        var albumTask = await db.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        var trackTask = await db.DownloadTaskMusicTracks.SingleAsync(CancellationToken);
        var file = await db.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
        created.Value.RootTaskIds.ShouldBe([root.Id]);
        repeated.Value.RootTaskIds.ShouldBe([root.Id]);
        root.PlexApiRatingKey.ShouldBe(artist.PlexApiRatingKey);
        (albumTask.ParentId, albumTask.PlexApiRatingKey).ShouldBe((root.Id, albums[1].PlexApiRatingKey));
        (trackTask.ParentId, trackTask.PlexApiRatingKey).ShouldBe((albumTask.Id, track.PlexApiRatingKey));
        (file.ParentId, file.PlexApiMediaId, file.PlexApiPartId, file.DataTotal).ShouldBe(
            (trackTask.Id, part.PlexApiMediaId, part.PlexApiPartId, part.Size)
        );
        var log = await db.DownloadTaskTrackFileLogs.SingleAsync(CancellationToken);
        (
            log.DownloadTaskFileId,
            log.DownloadTaskTrackId,
            log.DownloadTaskAlbumId,
            log.DownloadTaskArtistId,
            log.Status
        ).ShouldBe((file.Id, trackTask.Id, albumTask.Id, root.Id, DownloadStatus.Queued));
    }

    [Test]
    public async Task ShouldContinueLaterFamiliesAndWakeOnce_WhenEarlierFamilyCreatesNothing()
    {
        // Arrange
        var movie = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = 9,
            PlexLibraryId = 11,
            MediaIds = [10],
            Qualities = [],
        };
        var season = movie with { Type = PlexMediaType.Season, PlexServerId = 3, PlexLibraryId = 21, MediaIds = [20] };
        var photoAlbum = movie with
        {
            Type = PlexMediaType.PhotoAlbum,
            SelectionKind = PhotoItemKind.Album,
            PlexLibraryId = 12,
            MediaIds = [11],
        };
        var photoImage = movie with
        {
            Type = PlexMediaType.PhotoImage,
            SelectionKind = PhotoItemKind.Asset,
            PlexLibraryId = 12,
            MediaIds = [12],
        };
        var otherVideo = movie with { Type = PlexMediaType.OtherVideos, PlexLibraryId = 13, MediaIds = [13] };
        var command = new CreateDownloadTasksCommand([otherVideo, photoImage, movie, season, photoAlbum, movie]);
        var seasonRootId = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var photoRootId = Guid.Parse("00000000-0000-0000-0000-000000000011");
        var otherRootId = Guid.Parse("00000000-0000-0000-0000-000000000012");
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(It.Is<GenerateDownloadTaskMoviesCommand>(c => c.Request == command.Request), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()))
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GenerateDownloadTaskTvShowSeasonsCommand>(c => c.Request == command.Request),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { Seasons = 1, RootTaskIds = [seasonRootId] }))
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GenerateDownloadTaskPhotoImagesCommand>(c => c.Request == command.Request),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new DownloadTaskCreationReport
                    {
                        PhotoFolders = 1,
                        PhotoImages = 1,
                        RootTaskIds = [photoRootId],
                    }
                )
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GenerateDownloadTaskOtherVideosCommand>(c => c.Request == command.Request),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { OtherVideos = 1, RootTaskIds = [otherRootId] }))
            .Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { 9, 3 })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (result.Value.Seasons, result.Value.PhotoFolders, result.Value.PhotoImages, result.Value.OtherVideos).ShouldBe(
            (1, 1, 1, 1)
        );
        (result.Value.Movies, result.Value.TvShows, result.Value.Episodes, result.Value.Total).ShouldBe((0, 0, 0, 4));
        result.Value.RootTaskIds.Order().ShouldBe(new[] { seasonRootId, photoRootId, otherRootId }.Order());
        executor.Verify();
        executor.VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnLaterFailureWithoutWake_WhenEarlierFamilyCreatesNothing(bool cancelled)
    {
        // Arrange
        var movie = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = 4,
            PlexLibraryId = 7,
            MediaIds = [5],
            Qualities = [],
        };
        var tvShow = movie with { Type = PlexMediaType.TvShow, PlexLibraryId = 8, MediaIds = [6] };
        var otherVideo = movie with { Type = PlexMediaType.OtherVideos, PlexLibraryId = 9, MediaIds = [7] };
        var command = new CreateDownloadTasksCommand([movie, tvShow, otherVideo]);
        IError failure = cancelled
            ? new ExceptionalError(new OperationCanceledException())
            : new Error("Generation failure");
        var existingRootId = Guid.Parse("00000000-0000-0000-0000-000000000014");
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMoviesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { RootTaskIds = [existingRootId] }))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowsCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(failure))
            .Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        publisher
            .Setup(x => x.PublishAsync(It.IsAny<CheckDownloadQueueEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().ShouldBeSameAs(failure);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.TvShow, false)]
    [Arguments(PlexMediaType.Season, false)]
    [Arguments(PlexMediaType.TvShow, true)]
    [Arguments(PlexMediaType.Season, true)]
    public async Task ShouldCommitOnlyOnRetry_WhenEpisodeLoggingFailsUnderAParent(PlexMediaType type, bool existing)
    {
        // Arrange
        await SetupDatabase(62521, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = existing ? 2 : 1;
            config.TvShowEpisodeCount = 1;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var show = await db.PlexTvShows.SingleAsync(CancellationToken);
        var episodes = await db
            .PlexTvShowEpisodes.Include(x => x.MediaDataList)
            .OrderBy(x => x.TvShowSeasonId)
            .ToListAsync(CancellationToken);
        episodes.Count.ShouldBe(existing ? 2 : 1);
        var target = episodes[^1];
        var part = target.MediaDataList.Single();
        var selection = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = show.PlexServerId,
            PlexLibraryId = show.PlexLibraryId,
            MediaIds = [type == PlexMediaType.TvShow ? show.Id : target.TvShowSeasonId],
            Qualities = [],
        };
        var command = new CreateDownloadTasksCommand([selection]);
        UseTvGenerators();
        if (existing)
        {
            var initial = await Mock.Mock<ICommandExecutor>()
                .Object.Send(
                    new GenerateDownloadTaskTvShowEpisodesCommand([
                        selection with
                        {
                            Type = PlexMediaType.Episode,
                            MediaIds = [episodes[0].Id],
                        },
                    ]),
                    CancellationToken
                );
            initial.IsSuccess.ShouldBeTrue();
            initial.Value.Total.ShouldBe(1);
            var completed = await db.DownloadTaskTvShow.AsTracking().IncludeAll().SingleAsync(CancellationToken);
            completed.SetDownloadStatus(DownloadStatus.Completed);
            await db.SaveChangesAsync(CancellationToken);
        }
        var before = await db.DownloadTaskTvShowEpisodeFileLogs.SingleOrDefaultAsync(CancellationToken);
        (before is not null).ShouldBe(existing);
        var table = db.Model.FindEntityType(typeof(DownloadTaskTvShowEpisodeFileLog))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectLog BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'episode log rejected'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);

        // Act
        var failed = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        failed.IsFailed.ShouldBeTrue();
        failed.IsCancelled.ShouldBeFalse();
        failed.Errors.Single().Message.ShouldContain("episode log rejected");
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        using var rolledBack = IDbContext;
        var snapshot = await rolledBack.GetDownloadSnapshotByServerAsync(show.PlexServerId, CancellationToken);
        if (before is null)
        {
            snapshot.ShouldBeEmpty();
            (await rolledBack.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskTvShowEpisode.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskTvShowEpisodeFile.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskTvShowEpisodeFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
        }
        else
        {
            var retained = await rolledBack.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
            var season = retained.Children.Single();
            var episode = season.Children.Single();
            var original = episode.Children.Single();
            (retained.Id, season.Id, episode.Id, original.Id).ShouldBe(
                (
                    before.DownloadTaskTvShowId,
                    before.DownloadTaskTvShowSeasonId,
                    before.DownloadTaskTvShowEpisodeId,
                    before.DownloadTaskFileId
                )
            );
            new DownloadTaskBase[] { retained, season, episode, original }.ShouldAllBe(x =>
                x.DownloadStatus == DownloadStatus.Completed
            );
            (await rolledBack.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken)).Id.ShouldBe(before.Id);
            snapshot.Single().Downloads.Single().Id.ShouldBe(retained.Id);
        }

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectLog", CancellationToken);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { show.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var retry = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.ShouldBeEmpty();
        var newShows = !existing && type == PlexMediaType.TvShow ? 1 : 0;
        (retry.Value.TvShows, retry.Value.Seasons, retry.Value.Episodes, retry.Value.Total).ShouldBe(
            (newShows, 1, 1, newShows + 2)
        );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        var retryFile = await rolledBack.DownloadTaskTvShowEpisodeFile.SingleAsync(
            x => x.PlexApiRatingKey == target.PlexApiRatingKey,
            CancellationToken
        );
        var repeat = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Errors.ShouldBeEmpty();
        repeat.Value.Total.ShouldBe(0);
        using var after = IDbContext;
        var root = await after.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        retry.Value.RootTaskIds.ShouldBe([root.Id]);
        repeat.Value.RootTaskIds.ShouldBe([root.Id]);
        root.Children.Count.ShouldBe(episodes.Count);
        var files = root.Children.Select(x => x.Children.Single().Children.Single()).ToList();
        var file = files.Single(x => x.Id == retryFile.Id);
        (file.PlexApiMediaId, file.PlexApiPartId, file.DataTotal, file.DownloadStatus).ShouldBe(
            (part.PlexApiMediaId, part.PlexApiPartId, part.Size, DownloadStatus.Queued)
        );
        var logs = await after.DownloadTaskTvShowEpisodeFileLogs.ToListAsync(CancellationToken);
        logs.Select(x =>
                (
                    x.DownloadTaskTvShowId,
                    x.DownloadTaskTvShowSeasonId,
                    x.DownloadTaskTvShowEpisodeId,
                    x.DownloadTaskFileId,
                    x.Status
                )
            )
            .Order()
            .ShouldBe(
                root.Children.Select(x =>
                        (
                            root.Id,
                            x.Id,
                            x.Children.Single().Id,
                            x.Children.Single().Children.Single().Id,
                            DownloadStatus.Queued
                        )
                    )
                    .Order()
            );
        if (before is not null)
        {
            root.Id.ShouldBe(before.DownloadTaskTvShowId);
            files.Single(x => x.Id == before.DownloadTaskFileId).DownloadStatus.ShouldBe(DownloadStatus.Completed);
            logs.Single(x => x.DownloadTaskFileId == before.DownloadTaskFileId).Id.ShouldBe(before.Id);
        }
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist, false)]
    [Arguments(PlexMediaType.MusicAlbum, false)]
    [Arguments(PlexMediaType.MusicArtist, true)]
    [Arguments(PlexMediaType.MusicAlbum, true)]
    public async Task ShouldCommitOnlyOnRetry_WhenTrackLoggingFailsUnderAParent(PlexMediaType type, bool existing)
    {
        // Arrange
        await SetupDatabase(62632, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = existing ? 2 : 1;
            config.MusicTrackCount = 1;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var artist = await db.PlexMusicArtists.SingleAsync(CancellationToken);
        var tracks = await db
            .PlexMusicTracks.Include(x => x.MediaDataList)
            .OrderBy(x => x.PlexAlbumId)
            .ToListAsync(CancellationToken);
        tracks.Count.ShouldBe(existing ? 2 : 1);
        var target = tracks[^1];
        var part = target.MediaDataList.Single();
        var selection = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = artist.PlexServerId,
            PlexLibraryId = artist.PlexLibraryId,
            MediaIds = [type == PlexMediaType.MusicArtist ? artist.Id : target.PlexAlbumId],
            Qualities = [],
        };
        var command = new CreateDownloadTasksCommand([selection]);
        UseRealGenerators();
        if (existing)
        {
            var initial = await Mock.Mock<ICommandExecutor>()
                .Object.Send(
                    new GenerateDownloadTaskMusicTracksCommand([
                        selection with
                        {
                            Type = PlexMediaType.MusicTrack,
                            MediaIds = [tracks[0].Id],
                        },
                    ]),
                    CancellationToken
                );
            initial.IsSuccess.ShouldBeTrue();
            initial.Value.Total.ShouldBe(1);
            var completed = await db
                .DownloadTaskMusicArtists.AsTracking()
                .Include(x => x.Children)
                    .ThenInclude(x => x.Children)
                        .ThenInclude(x => x.Children)
                .SingleAsync(CancellationToken);
            var album = completed.Children.Single();
            var track = album.Children.Single();
            completed.DownloadStatus = DownloadStatus.Completed;
            album.DownloadStatus = DownloadStatus.Completed;
            track.DownloadStatus = DownloadStatus.Completed;
            track.Children.Single().DownloadStatus = DownloadStatus.Completed;
            (await db.SaveChangesAsync(CancellationToken)).ShouldBe(4);
        }
        var before = await db.DownloadTaskTrackFileLogs.SingleOrDefaultAsync(CancellationToken);
        (before is not null).ShouldBe(existing);
        var table = db.Model.FindEntityType(typeof(DownloadTaskTrackFileLog))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectLog BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'track log rejected'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);

        // Act
        var failed = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        failed.IsFailed.ShouldBeTrue();
        failed.IsCancelled.ShouldBeFalse();
        failed
            .Errors.Single()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.GetBaseException()
            .Message.ShouldContain("track log rejected");
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        using var rolledBack = IDbContext;
        var snapshot = await rolledBack.GetDownloadSnapshotByServerAsync(artist.PlexServerId, CancellationToken);
        if (before is null)
        {
            snapshot.ShouldBeEmpty();
            (await rolledBack.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskMusicAlbums.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskMusicTracks.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskMusicTrackFiles.AnyAsync(CancellationToken)).ShouldBeFalse();
            (await rolledBack.DownloadTaskTrackFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
        }
        else
        {
            var retained = await rolledBack.DownloadTaskMusicArtists.SingleAsync(CancellationToken);
            var album = await rolledBack.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
            var track = await rolledBack.DownloadTaskMusicTracks.SingleAsync(CancellationToken);
            var original = await rolledBack.DownloadTaskMusicTrackFiles.SingleAsync(CancellationToken);
            (retained.Id, album.Id, track.Id, original.Id).ShouldBe(
                (
                    before.DownloadTaskArtistId,
                    before.DownloadTaskAlbumId,
                    before.DownloadTaskTrackId,
                    before.DownloadTaskFileId
                )
            );
            new DownloadTaskBase[] { retained, album, track, original }.ShouldAllBe(x =>
                x.DownloadStatus == DownloadStatus.Completed
            );
            (await rolledBack.DownloadTaskTrackFileLogs.SingleAsync(CancellationToken)).Id.ShouldBe(before.Id);
            snapshot.Single().Downloads.Single().Id.ShouldBe(retained.Id);
        }

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectLog", CancellationToken);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { artist.PlexServerId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var retry = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.ShouldBeEmpty();
        var newArtists = !existing && type == PlexMediaType.MusicArtist ? 1 : 0;
        (retry.Value.MusicArtists, retry.Value.MusicAlbums, retry.Value.MusicTracks, retry.Value.Total).ShouldBe(
            (newArtists, 1, 1, newArtists + 2)
        );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        var retryFile = await rolledBack.DownloadTaskMusicTrackFiles.SingleAsync(
            x => x.PlexApiRatingKey == target.PlexApiRatingKey,
            CancellationToken
        );
        var repeat = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Errors.ShouldBeEmpty();
        repeat.Value.Total.ShouldBe(0);
        using var after = IDbContext;
        var root = await after
            .DownloadTaskMusicArtists.Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .SingleAsync(CancellationToken);
        retry.Value.RootTaskIds.ShouldBe([root.Id]);
        repeat.Value.RootTaskIds.ShouldBe([root.Id]);
        root.Children.Count.ShouldBe(tracks.Count);
        var files = root.Children.Select(x => x.Children.Single().Children.Single()).ToList();
        var file = files.Single(x => x.Id == retryFile.Id);
        (file.PlexApiMediaId, file.PlexApiPartId, file.DataTotal, file.DownloadStatus).ShouldBe(
            (part.PlexApiMediaId, part.PlexApiPartId, part.Size, DownloadStatus.Queued)
        );
        var logs = await after.DownloadTaskTrackFileLogs.ToListAsync(CancellationToken);
        logs.Select(x =>
                (x.DownloadTaskArtistId, x.DownloadTaskAlbumId, x.DownloadTaskTrackId, x.DownloadTaskFileId, x.Status)
            )
            .Order()
            .ShouldBe(
                root.Children.Select(x =>
                        (
                            root.Id,
                            x.Id,
                            x.Children.Single().Id,
                            x.Children.Single().Children.Single().Id,
                            DownloadStatus.Queued
                        )
                    )
                    .Order()
            );
        if (before is not null)
        {
            root.Id.ShouldBe(before.DownloadTaskArtistId);
            files.Single(x => x.Id == before.DownloadTaskFileId).DownloadStatus.ShouldBe(DownloadStatus.Completed);
            logs.Single(x => x.DownloadTaskFileId == before.DownloadTaskFileId).Id.ShouldBe(before.Id);
        }
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    public async Task ShouldLeaveNoParentsOrNotifications_WhenLeafDispatchIsCancelled(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(62523, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        using var db = IDbContext;
        BasePlexMedia parent =
            type == PlexMediaType.TvShow
                ? await db.PlexTvShows.SingleAsync(CancellationToken)
                : await db.PlexMusicArtists.SingleAsync(CancellationToken);
        var command = new CreateDownloadTasksCommand([
            new DownloadMediaDTO
            {
                Type = type,
                SelectionKind = null,
                PlexServerId = parent.PlexServerId,
                PlexLibraryId = parent.PlexLibraryId,
                MediaIds = [parent.Id],
                Qualities = [],
            },
        ]);
        var error = new ExceptionalError(new OperationCanceledException());
        UseRealGenerators();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(type == PlexMediaType.TvShow ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMusicTracksCommand>(), CancellationToken))
            .ReturnsAsync(Result.Fail<DownloadTaskCreationReport>(error))
            .Verifiable(type == PlexMediaType.MusicArtist ? Times.Once() : Times.Never());

        // Act
        var failed = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        failed.IsCancelled.ShouldBeTrue();
        failed.Errors.Single().ShouldBeSameAs(error);
        executor.Verify();
        using var after = IDbContext;
        (await after.GetDownloadSnapshotByServerAsync(parent.PlexServerId, CancellationToken)).ShouldBeEmpty();
        (await after.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMusicAlbums.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotAdmitEmptyShow_WhenLibraryIsDisabledBeforeExpansion()
    {
        // Arrange
        await SetupDatabase(62524, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var show = await db.PlexTvShows.SingleAsync(CancellationToken);
        (await db.PlexTvShowEpisodeData.CountAsync(CancellationToken)).ShouldBe(1);
        (
            await db
                .PlexLibraries.Where(x => x.Id == show.PlexLibraryId)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        var command = new CreateDownloadTasksCommand([
            new DownloadMediaDTO
            {
                Type = PlexMediaType.TvShow,
                SelectionKind = null,
                PlexServerId = show.PlexServerId,
                PlexLibraryId = show.PlexLibraryId,
                MediaIds = [show.Id],
                Qualities = [],
            },
        ]);
        UseTvGenerators();

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Total.ShouldBe(0);
        result.Value.RootTaskIds.ShouldBeEmpty();
        using var after = IDbContext;
        (await after.DownloadTaskTvShow.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowSeason.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowEpisodeFile.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, true)]
    [Arguments(PlexMediaType.Movie, false)]
    [Arguments(PlexMediaType.Episode, true)]
    [Arguments(PlexMediaType.Episode, false)]
    public async Task ShouldNotFallBackToAnotherPart_WhenTorrentSelectionBecomesStale(
        PlexMediaType type,
        bool staleDataId
    )
    {
        // Arrange
        await SetupDatabase(62832, x =>
        {
            x.PlexServerCount = 1;
            x.PlexMovieLibraryCount = 1;
            x.MovieCount = 1;
            x.PlexTvShowLibraryCount = 1;
            x.TvShowCount = 1;
            x.TvShowSeasonCount = 1;
            x.TvShowEpisodeCount = 1;
            x.RadarrIntegrationCount = 1;
            x.SonarrIntegrationCount = 1;
        });
        using var db = IDbContext;
        var movie = type == PlexMediaType.Movie;
        BasePlexMediaData part = movie
            ? await db.PlexMovieData.SingleAsync(CancellationToken)
            : await db.PlexTvShowEpisodeData.SingleAsync(CancellationToken);
        var mediaId = movie
            ? ((PlexMovieMediaData)part).PlexMovieId
            : ((PlexTvShowEpisodeMediaData)part).PlexTvShowEpisodeId;
        var owner = movie
            ? new IntegrationIdentity(
                IntegrationType.Radarr,
                (await db.RadarrIntegrations.SingleAsync(CancellationToken)).Id
            )
            : new IntegrationIdentity(
                IntegrationType.Sonarr,
                (await db.SonarrIntegrations.SingleAsync(CancellationToken)).Id
            );
        var selection = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexLibraryId = part.PlexLibraryId,
            PlexServerId = part.PlexServerId,
            MediaIds = [mediaId],
            KeepCompletedInDownloadFolder = true,
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaDataType = type,
                    MediaId = mediaId,
                    DataId = staleDataId ? part.Id + 1 : part.Id,
                    VideoQuality = part.VideoQuality,
                },
            ],
        };
        var request = new CreateDownloadTasksRequest([selection], integration: owner)
        {
            TorrentPartId = staleDataId ? part.PlexApiPartId : part.PlexApiPartId + 1,
        };
        UseRealGenerators();

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(new CreateDownloadTasksCommand(request));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.ToResult().Has404NotFoundError().ShouldBeTrue();
        var entity = movie ? nameof(PlexMovieMediaData) : nameof(PlexTvShowEpisodeMediaData);
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldBe(
                $"The entity of type {entity} with data PlexApiPartId={request.TorrentPartId} could not be found"
            );
        using var after = IDbContext;
        (await after.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskMovieFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowSeason.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowEpisode.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await after.DownloadTaskTvShowEpisodeFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRecoverOnlyMissingMovieParts_WhenReplayingAnExistingRoot(bool empty)
    {
        // Arrange
        await SetupDatabase(62831, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var movie = await db.PlexMovies.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var parts = movie.MediaDataList.OrderBy(x => x.Id).ToArray();
        parts.Length.ShouldBe(2);
        parts[0].PlexApiMediaId.ShouldBe(parts[1].PlexApiMediaId);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = movie.PlexServerId,
            PlexLibraryId = movie.PlexLibraryId,
            MediaIds = [movie.Id],
            Qualities = [],
        };
        UseRealGenerators();
        var initial = await Mock.Mock<ICommandExecutor>()
            .Object.Send(new GenerateDownloadTaskMoviesCommand([selection]), CancellationToken);
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.ShouldBeEmpty();
        initial.Value.Movies.ShouldBe(1);
        var rootId = initial.Value.RootTaskIds.Single();
        var missingPart = parts[1].PlexApiPartId;
        (
            await db
                .DownloadTaskMovieFile.Where(x => empty || x.PlexApiPartId == missingPart)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(empty ? 2 : 1);
        var status = empty ? DownloadStatus.Completed : DownloadStatus.Paused;
        (
            await db.DownloadTaskMovie.ExecuteUpdateAsync(
                x => x.SetProperty(t => t.DownloadStatus, status),
                CancellationToken
            )
        ).ShouldBe(1);
        (
            await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
                x =>
                    x.SetProperty(t => t.DownloadStatus, status)
                        .SetProperty(t => t.HashId, "retained")
                        .SetProperty(t => t.DataReceived, 123L),
                CancellationToken
            )
        ).ShouldBe(empty ? 0 : 1);
        var retained = await db.DownloadTaskMovieFileLogs.SingleOrDefaultAsync(CancellationToken);
        (retained is null).ShouldBe(empty);
        if (!empty)
        {
            await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
                x => x.SetProperty(t => t.FileName, "retained.mkv"),
                CancellationToken
            );
            await db
                .PlexMovieData.Where(x => x.PlexApiPartId == missingPart)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.GeneratedFilename, "retained.mkv"), CancellationToken);
        }
        var table = db.Model.FindEntityType(typeof(DownloadTaskMovieFileLog))!.GetTableName()!;
        var sql =
            $"CREATE TRIGGER RejectLog BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'movie log rejected'); END;";
        await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        var command = new CreateDownloadTasksCommand(new CreateDownloadTasksRequest([selection], 8, "/restored"));

        // Act
        var failed = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        failed.IsFailed.ShouldBeTrue();
        failed
            .Errors.Single()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.GetBaseException()
            .Message.ShouldContain("movie log rejected");
        var rolledBack = await db.DownloadTaskMovie.IncludeAll().SingleAsync(CancellationToken);
        (rolledBack.Id, rolledBack.DownloadStatus).ShouldBe((rootId, status));
        rolledBack.Children.Select(x => x.Id).ShouldBe(retained is null ? [] : new[] { retained.DownloadTaskFileId });
        var rolledBackLog = await db.DownloadTaskMovieFileLogs.SingleOrDefaultAsync(CancellationToken);
        (rolledBackLog?.Id).ShouldBe(retained?.Id);
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectLog", CancellationToken);
        ExpectSingleAdmission(movie.PlexServerId);
        var retry = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var replay = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        retry.IsSuccess.ShouldBeTrue();
        retry.Errors.ShouldBeEmpty();
        (retry.Value.Total, retry.Value.Movies).ShouldBe((1, 1));
        retry.Value.RootTaskIds.ShouldBe([rootId]);
        replay.IsSuccess.ShouldBeTrue();
        replay.Errors.ShouldBeEmpty();
        replay.Value.Total.ShouldBe(0);
        replay.Value.RootTaskIds.ShouldBe([rootId]);
        using var after = IDbContext;
        var root = await after.DownloadTaskMovie.IncludeAll().SingleAsync(CancellationToken);
        (root.Id, root.DownloadStatus).ShouldBe((rootId, empty ? DownloadStatus.Queued : DownloadStatus.Paused));
        root.Children.OrderBy(x => x.PlexApiPartId)
            .Select(x => (x.ParentId, x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal))
            .ShouldBe(
                parts.OrderBy(x => x.PlexApiPartId).Select(x => (rootId, x.PlexApiMediaId, x.PlexApiPartId, x.Size))
            );
        var logs = await after
            .DownloadTaskMovieFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskMovieId, x.Status))
            .ShouldBe(root.Children.OrderBy(x => x.Id).Select(x => (x.Id, rootId, DownloadStatus.Queued)));
        if (retained is not null)
        {
            var original = root.Children.Single(x => x.Id == retained.DownloadTaskFileId);
            (original.PlexApiPartId, original.DownloadStatus, original.DataReceived, original.HashId).ShouldBe(
                (parts[0].PlexApiPartId, DownloadStatus.Paused, 123L, (string?)"retained")
            );
            original.DestinationFolderPathId.ShouldBeNull();
            logs.Single(x => x.DownloadTaskFileId == original.Id).Id.ShouldBe(retained.Id);
            original.FileName.ShouldBe("retained.mkv");
            var added = root.Children.Single(x => x.PlexApiPartId == missingPart);
            added.FileName.ShouldBe($"retained.part{missingPart}.mkv");
            added.DownloadFilePath.ShouldNotBe(original.DownloadFilePath);
            logs.Single(x => x.DownloadTaskFileId == added.Id).Message.ShouldContain(added.FileName);
        }
        root.Children.Where(x => x.Id != retained?.DownloadTaskFileId)
            .ShouldAllBe(x =>
                x.DownloadStatus == DownloadStatus.Queued
                && x.DestinationFolderPathId == 8
                && x.DirectoryMeta.DestinationRootPath == "/restored"
                && x.DataReceived == 0
                && x.HashId == null
            );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCompleteOneQueuedVersion_WhenShowAndSeasonOverlap(bool includeSeason)
    {
        // Arrange
        var seed = await SetupDatabase(62834, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var episode = await db
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var original = episode.MediaDataList.Single();
        PlexTvShowEpisodeMediaData[] parts = [original, .. FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate(3)];
        for (var index = 0; index < parts.Length; index++)
        {
            db.Entry(parts[index])
                .CurrentValues.SetValues(
                    new
                    {
                        PlexTvShowEpisodeId = episode.Id,
                        episode.PlexServerId,
                        episode.PlexLibraryId,
                        episode.PlexApiRatingKey,
                        PlexApiMediaId = 101L + index % 2,
                        PlexApiPartId = 1L + index,
                        VideoQuality = index % 2 == 0 ? VideoQuality.HD : VideoQuality.UHD_4K,
                        OriginalFilename = $"episode-{index}.mkv",
                        Size = 1000L + index,
                    }
                );
        }
        db.PlexTvShowEpisodeData.Add(parts[1]);
        await db.SaveChangesAsync(CancellationToken);
        var direct = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = episode.PlexLibraryId,
            MediaIds = [episode.Id],
            Qualities = [],
        };
        UseTvGenerators();
        foreach (var part in parts.Take(2))
        {
            var queued = await Mock.Mock<ICommandExecutor>()
                .Object.Send(
                    new GenerateDownloadTaskTvShowEpisodesCommand([
                        direct with
                        {
                            Qualities = [part.ToPlexMediaQuality()],
                        },
                    ]),
                    CancellationToken
                );
            queued.IsSuccess.ShouldBeTrue();
            queued.Errors.ShouldBeEmpty();
            queued.Value.Episodes.ShouldBe(1);
        }
        var before = await db.DownloadTaskTvShowEpisodeFileLogs.ToListAsync(CancellationToken);
        before.Count.ShouldBe(2);
        var rootId = before.Select(x => x.DownloadTaskTvShowId).Distinct().Single();
        var episodeId = before.Select(x => x.DownloadTaskTvShowEpisodeId).Distinct().Single();
        db.PlexTvShowEpisodeData.AddRange(parts[2], parts[3]);
        await db.SaveChangesAsync(CancellationToken);
        parts[2].Id.ShouldBeLessThan(parts[3].Id);
        List<DownloadMediaDTO> selections =
        [
            direct with
            {
                Type = PlexMediaType.TvShow,
                MediaIds = [episode.TvShowId],
            },
        ];
        if (includeSeason)
            selections.Add(
                direct with
                {
                    Type = PlexMediaType.Season,
                    MediaIds = [episode.TvShowSeasonId],
                    KeepCompletedInDownloadFolder = true,
                }
            );
        ExpectSingleAdmission(episode.PlexServerId);

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand(selections), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(selections)
        );

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var leaf = preview.Value.Single().Children.Single().Children.Single();
        leaf.Qualities.Select(x => x.DataId).ShouldBe([parts[0].Id, parts[2].Id]);
        leaf.Size.ShouldBe(parts[0].Size + parts[2].Size);
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        (created.Value.TvShows, created.Value.Seasons, created.Value.Episodes, created.Value.Total).ShouldBe(
            (0, 0, 1, 1)
        );
        created.Value.RootTaskIds.ShouldBe([rootId]);
        using var after = IDbContext;
        var files = await after
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.PlexApiPartId)
            .ToListAsync(CancellationToken);
        files
            .Select(x => (x.ParentId, x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal))
            .ShouldBe(parts.Take(3).Select(x => (episodeId, x.PlexApiMediaId, x.PlexApiPartId, x.Size)));
        files.Select(x => x.DirectoryMeta.KeepCompletedInDownloadFolder).ShouldBe([false, false, includeSeason]);
        var logs = await after.DownloadTaskTvShowEpisodeFileLogs.ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskTvShowId, x.DownloadTaskTvShowEpisodeId, x.Status))
            .ShouldBe(files.Select(x => (x.Id, rootId, episodeId, DownloadStatus.Queued)), ignoreOrder: true);
        foreach (var log in before)
            logs.Single(x => x.Id == log.Id).DownloadTaskFileId.ShouldBe(log.DownloadTaskFileId);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.Season)]
    public async Task ShouldCompleteTheQueuedEpisodeVersion_WhenParentIsSelectedAfterCatalogRefresh(PlexMediaType type)
    {
        // Arrange
        var seed = await SetupDatabase(62832, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var episode = await db.PlexTvShowEpisodes.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var original = episode.MediaDataList.Single();
        var direct = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = episode.PlexLibraryId,
            MediaIds = [episode.Id],
            Qualities = [],
        };
        UseTvGenerators();
        var initial = await Mock.Mock<ICommandExecutor>()
            .Object.Send(new GenerateDownloadTaskTvShowEpisodesCommand([direct]), CancellationToken);
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.ShouldBeEmpty();
        initial.Value.Episodes.ShouldBe(1);
        var before = await db.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken);
        initial.Value.RootTaskIds.ShouldBe([before.DownloadTaskTvShowId]);
        var added = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate(2);
        for (var i = 0; i < added.Count; i++)
            db.Entry(added[i])
                .CurrentValues.SetValues(
                    new
                    {
                        PlexTvShowEpisodeId = episode.Id,
                        episode.PlexServerId,
                        episode.PlexLibraryId,
                        episode.PlexApiRatingKey,
                        PlexApiMediaId = original.PlexApiMediaId + i,
                        PlexApiPartId = original.PlexApiPartId + i + 1,
                        VideoQuality = i == 0 ? original.VideoQuality : VideoQuality.UHD_4K,
                        OriginalFilename = i == 0 ? "episode.cd2.mkv" : "alternate.mkv",
                        Size = 2000L + i,
                    }
                );
        db.PlexTvShowEpisodeData.AddRange(added);
        await db.SaveChangesAsync(CancellationToken);
        var parent = direct with
        {
            Type = type,
            MediaIds = [type == PlexMediaType.Season ? episode.TvShowSeasonId : episode.TvShowId],
            KeepCompletedInDownloadFolder = true,
        };
        var command = new CreateDownloadTasksCommand([parent]);
        ExpectSingleAdmission(episode.PlexServerId);

        // Act
        var preview = await Mock.Create<GetTvShowDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetTvShowDownloadPreviewCommand([parent]), CancellationToken);
        (await db.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken)).Id.ShouldBe(before.DownloadTaskFileId);
        (await db.DownloadTaskTvShowEpisodeFileLogs.SingleAsync(CancellationToken)).Id.ShouldBe(before.Id);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var replay = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var showPreview = preview.Value.Single();
        var seasonPreview = showPreview.Children.Single();
        var episodePreview = seasonPreview.Children.Single();
        var expectedSize = original.Size + added[0].Size;
        (showPreview.Size, seasonPreview.Size, episodePreview.Size).ShouldBe(
            (expectedSize, expectedSize, expectedSize)
        );
        episodePreview.Qualities.Select(x => x.DataId).ShouldBe([original.Id, added[0].Id]);
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        (created.Value.Total, created.Value.Episodes).ShouldBe((1, 1));
        created.Value.RootTaskIds.ShouldBe([before.DownloadTaskTvShowId]);
        replay.IsSuccess.ShouldBeTrue();
        replay.Errors.ShouldBeEmpty();
        replay.Value.Total.ShouldBe(0);
        replay.Value.RootTaskIds.ShouldBe([before.DownloadTaskTvShowId]);
        using var after = IDbContext;
        var root = await after.DownloadTaskTvShow.IncludeAll().SingleAsync(CancellationToken);
        var season = root.Children.Single();
        var task = season.Children.Single();
        (root.Id, season.Id, task.Id).ShouldBe(
            (before.DownloadTaskTvShowId, before.DownloadTaskTvShowSeasonId, before.DownloadTaskTvShowEpisodeId)
        );
        task.Children.OrderBy(x => x.PlexApiPartId)
            .Select(x =>
                (x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal, x.DirectoryMeta.KeepCompletedInDownloadFolder)
            )
            .ShouldBe(
                new[]
                {
                    (original.PlexApiMediaId, original.PlexApiPartId, original.Size, false),
                    (original.PlexApiMediaId, added[0].PlexApiPartId, added[0].Size, true),
                }
            );
        task.Children.Single(x => x.PlexApiPartId == original.PlexApiPartId).Id.ShouldBe(before.DownloadTaskFileId);
        task.Children.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Queued && x.ParentId == task.Id);
        var logs = await after
            .DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Single(x => x.DownloadTaskFileId == before.DownloadTaskFileId).Id.ShouldBe(before.Id);
        logs.Select(x =>
                (
                    x.DownloadTaskFileId,
                    x.DownloadTaskTvShowEpisodeId,
                    x.DownloadTaskTvShowSeasonId,
                    x.DownloadTaskTvShowId,
                    x.Status
                )
            )
            .ShouldBe(
                task.Children.OrderBy(x => x.Id).Select(x => (x.Id, task.Id, season.Id, root.Id, DownloadStatus.Queued))
            );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.MusicAlbum)]
    public async Task ShouldIgnoreSiblingQuality_WhenExpandingAParentWithOneDirectTrack(PlexMediaType type)
    {
        // Arrange
        var seed = await SetupDatabase(62833, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 2;
        });
        using var db = IDbContext;
        var artist = await db.PlexMusicArtists.SingleAsync(CancellationToken);
        var tracks = await db
            .PlexMusicTracks.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToArrayAsync(CancellationToken);
        tracks.Length.ShouldBe(2);
        var originals = tracks.Select(x => x.MediaDataList.Single()).ToArray();
        var upgrades = FakeData.GetPlexMusicTrackMediaData(seed).Generate(2);
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            db.Entry(upgrades[i])
                .CurrentValues.SetValues(
                    new
                    {
                        Id = 0,
                        PlexTrackId = track.Id,
                        track.PlexServerId,
                        track.PlexLibraryId,
                        track.PlexApiRatingKey,
                        PlexApiMediaId = originals[i].PlexApiMediaId + 100,
                        PlexApiPartId = originals[i].PlexApiPartId + 100,
                        AudioBitDepth = 24,
                        AudioSampleRateHz = 96_000,
                        AudioChannels = 2,
                        AudioChannelLayout = "stereo",
                        AudioQuality = AudioQuality.FLAC_24Bit_96kHz,
                        Size = 3000L + i,
                    }
                );
        }
        db.PlexMusicTrackData.AddRange(upgrades);
        await db.SaveChangesAsync(CancellationToken);
        var parent = new DownloadMediaDTO
        {
            Type = type,
            SelectionKind = null,
            PlexServerId = artist.PlexServerId,
            PlexLibraryId = artist.PlexLibraryId,
            MediaIds = [type == PlexMediaType.MusicArtist ? artist.Id : tracks[0].PlexAlbumId],
            Qualities = [],
            KeepCompletedInDownloadFolder = true,
        };
        var direct = parent with
        {
            Type = PlexMediaType.MusicTrack,
            MediaIds = [tracks[0].Id],
            KeepCompletedInDownloadFolder = false,
            Qualities = originals
                .Select(x => new PlexMediaQualityDTO
                {
                    MediaId = x.PlexTrackId,
                    DataId = x.Id,
                    MediaDataType = PlexMediaType.MusicTrack,
                    VideoQuality = VideoQuality.None,
                })
                .ToList(),
        };
        var command = new CreateDownloadTasksCommand([parent, direct]);
        UseRealGenerators();
        ExpectSingleAdmission(artist.PlexServerId);

        // Act
        var preview = await Mock.Create<GetMusicDownloadPreviewCommandHandler>()
            .ExecuteAsync(new GetMusicDownloadPreviewCommand([parent, direct]), CancellationToken);
        var created = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var replay = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var shown = preview.Value.Single();
        shown.Size.ShouldBe(originals[0].Size + upgrades[1].Size);
        shown
            .Children.Single()
            .Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Qualities.Single().DataId, x.Size))
            .ShouldBe(
                new[]
                {
                    (tracks[0].Id, originals[0].Id, originals[0].Size),
                    (tracks[1].Id, upgrades[1].Id, upgrades[1].Size),
                }
            );
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        (created.Value.MusicArtists, created.Value.MusicAlbums, created.Value.MusicTracks).ShouldBe(
            (type == PlexMediaType.MusicArtist ? 1 : 0, 1, 2)
        );
        replay.IsSuccess.ShouldBeTrue();
        replay.Errors.ShouldBeEmpty();
        replay.Value.Total.ShouldBe(0);
        using var after = IDbContext;
        var root = await after.DownloadTaskMusicArtists.SingleAsync(CancellationToken);
        var album = await after.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        album.ParentId.ShouldBe(root.Id);
        created.Value.RootTaskIds.ShouldBe([root.Id]);
        replay.Value.RootTaskIds.ShouldBe([root.Id]);
        var files = await after.DownloadTaskMusicTrackFiles.Include(x => x.Parent).ToListAsync(CancellationToken);
        files
            .Select(x =>
                (
                    x.Parent!.PlexApiRatingKey,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.DataTotal,
                    x.DirectoryMeta.KeepCompletedInDownloadFolder
                )
            )
            .ShouldBe(
                new[]
                {
                    (
                        tracks[0].PlexApiRatingKey,
                        originals[0].PlexApiMediaId,
                        originals[0].PlexApiPartId,
                        originals[0].Size,
                        false
                    ),
                    (
                        tracks[1].PlexApiRatingKey,
                        upgrades[1].PlexApiMediaId,
                        upgrades[1].PlexApiPartId,
                        upgrades[1].Size,
                        true
                    ),
                },
                ignoreOrder: true
            );
        files.ShouldAllBe(x => x.Parent!.ParentId == album.Id && x.DownloadStatus == DownloadStatus.Queued);
        var logs = await after
            .DownloadTaskTrackFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Select(x =>
                (x.DownloadTaskFileId, x.DownloadTaskTrackId, x.DownloadTaskAlbumId, x.DownloadTaskArtistId, x.Status)
            )
            .ShouldBe(
                files.OrderBy(x => x.Id).Select(x => (x.Id, x.ParentId, album.Id, root.Id, DownloadStatus.Queued))
            );
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    private void ExpectSingleAdmission(int serverId)
    {
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { serverId })),
                    CancellationToken.None
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types => types.SequenceEqual(new[] { RefreshDataType.DownloadTasks }))
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
    }

    private void UseRealGenerators()
    {
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<ICommand<Result<DownloadTaskCreationReport>>>(), CancellationToken))
            .Returns(
                async (ICommand<Result<DownloadTaskCreationReport>> command, CancellationToken ct) =>
                {
                    using var handlerContext = IDbContext;
                    return await (
                        command switch
                        {
                            GenerateDownloadTaskMoviesCommand movies => new GenerateDownloadTaskMoviesCommandHandler(
                                Serilog.Log.Logger,
                                handlerContext
                            ).ExecuteAsync(movies, ct),
                            GenerateDownloadTaskTvShowsCommand shows => new GenerateDownloadTaskTvShowsCommandHandler(
                                Serilog.Log.Logger,
                                handlerContext,
                                executor.Object
                            ).ExecuteAsync(shows, ct),
                            GenerateDownloadTaskTvShowSeasonsCommand seasons =>
                                new GenerateDownloadTaskTvShowSeasonsCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext,
                                    executor.Object
                                ).ExecuteAsync(seasons, ct),
                            GenerateDownloadTaskTvShowEpisodesCommand episodes =>
                                new GenerateDownloadTaskTvShowEpisodesCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext
                                ).ExecuteAsync(episodes, ct),
                            GenerateDownloadTaskMusicArtistsCommand artists =>
                                new GenerateDownloadTaskMusicArtistsCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext,
                                    executor.Object
                                ).ExecuteAsync(artists, ct),
                            GenerateDownloadTaskMusicAlbumsCommand albums =>
                                new GenerateDownloadTaskMusicAlbumsCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext,
                                    executor.Object
                                ).ExecuteAsync(albums, ct),
                            GenerateDownloadTaskMusicTracksCommand tracks =>
                                new GenerateDownloadTaskMusicTracksCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext
                                ).ExecuteAsync(tracks, ct),
                            GenerateDownloadTaskPhotoImagesCommand images =>
                                new GenerateDownloadTaskPhotoImagesCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext
                                ).ExecuteAsync(images, ct),
                            GenerateDownloadTaskOtherVideosCommand otherVideos =>
                                new GenerateDownloadTaskOtherVideosCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext
                                ).ExecuteAsync(otherVideos, ct),
                            _ => throw new InvalidOperationException($"Unexpected generator {command.GetType().Name}"),
                        }
                    );
                }
            )
            .Verifiable();
    }

    private void UseTvGenerators()
    {
        var seasonPipeline = new ValidationPipeline<
            GenerateDownloadTaskTvShowSeasonsCommand,
            Result<DownloadTaskCreationReport>
        >([new GenerateDownloadTaskTvShowSeasonsCommandValidator()]);
        var episodePipeline = new ValidationPipeline<
            GenerateDownloadTaskTvShowEpisodesCommand,
            Result<DownloadTaskCreationReport>
        >([new GenerateDownloadTaskTvShowEpisodesCommandValidator()]);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<ICommand<Result<DownloadTaskCreationReport>>>(), CancellationToken))
            .Returns(
                async (ICommand<Result<DownloadTaskCreationReport>> command, CancellationToken ct) =>
                {
                    using var context = IDbContext;
                    if (command is GenerateDownloadTaskTvShowEpisodesCommand episodes)
                    {
                        var handler = new GenerateDownloadTaskTvShowEpisodesCommandHandler(Serilog.Log.Logger, context);
                        return await episodePipeline.ExecuteAsync(
                            episodes,
                            () => handler.ExecuteAsync(episodes, ct),
                            ct
                        );
                    }

                    if (command is GenerateDownloadTaskTvShowSeasonsCommand seasons)
                    {
                        var handler = new GenerateDownloadTaskTvShowSeasonsCommandHandler(
                            Serilog.Log.Logger,
                            context,
                            executor.Object
                        );
                        return await seasonPipeline.ExecuteAsync(seasons, () => handler.ExecuteAsync(seasons, ct), ct);
                    }

                    return await (
                        command switch
                        {
                            GenerateDownloadTaskTvShowsCommand s => new GenerateDownloadTaskTvShowsCommandHandler(
                                Serilog.Log.Logger,
                                context,
                                executor.Object
                            ).ExecuteAsync(s, ct),
                            _ => throw new InvalidOperationException($"Unexpected generator {command.GetType().Name}"),
                        }
                    );
                }
            );
    }

    private static DownloadMediaDTO CreatePhotoAssetSelection(
        PlexPhotoMediaData media,
        List<PlexMediaQualityDTO>? qualities = null
    ) =>
        new()
        {
            Type = PlexMediaType.PhotoImage,
            SelectionKind = PhotoItemKind.Asset,
            PlexServerId = media.PlexServerId,
            PlexLibraryId = media.PlexLibraryId,
            MediaIds = [media.Id],
            Qualities = qualities ?? [],
        };
}
