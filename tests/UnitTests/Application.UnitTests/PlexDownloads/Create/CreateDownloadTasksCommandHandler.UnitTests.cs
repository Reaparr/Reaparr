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
                x => x.Send(It.IsAny<GenerateDownloadTaskPhotoImagesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        (await IDbContext.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(0);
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
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        (result.Value.Movies, result.Value.Episodes, result.Value.Total).ShouldBe((2, 1, 3));
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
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
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTvShowSeason.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTvShowEpisode.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMusicArtists.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMusicAlbums.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMusicTracks.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskPhotoFolders.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskPhotoImageFiles.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskOtherVideos.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskMovieFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTvShowEpisodeFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskTrackFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskPhotoImageFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
        (await dbContext.DownloadTaskOtherVideoFileLogs.CountAsync(CancellationToken)).ShouldBe(1);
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
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.Season)]
    public async Task ShouldInheritEachParentsPlacement_WhenExpandingDifferentTvSelections(PlexMediaType type)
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
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new CreateDownloadTasksCommand(
                new CreateDownloadTasksRequest([
                    both,
                    both with
                    {
                        MediaIds = [ids[0]],
                        KeepCompletedInDownloadFolder = true,
                    },
                ])
            )
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Episodes.ShouldBe(2);
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        var files = await db.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken);
        files
            .Select(x => (x.PlexApiRatingKey, x.DirectoryMeta.KeepCompletedInDownloadFolder))
            .OrderBy(x => x.PlexApiRatingKey)
            .ShouldBe(
                shows
                    .Select((s, i) => (s.Seasons.Single().Episodes.Single().PlexApiRatingKey, i == 0))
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
