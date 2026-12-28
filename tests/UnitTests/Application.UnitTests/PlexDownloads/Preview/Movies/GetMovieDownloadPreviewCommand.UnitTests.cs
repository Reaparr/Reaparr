namespace Reaparr.Application.UnitTests;

public class GetMovieDownloadPreviewCommandUnitTests : BaseCommandUnitTest<GetMovieDownloadPreviewCommand>
{
    [Test]
    public async Task ShouldReturnMoviePreviewWithSelectedQualities()
    {
        // Arrange
        await SetupDatabase(23456, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
        });
        var movies = await IDbContext
            .PlexMovies.Include(x => x.MediaDataList)
            .AsNoTracking()
            .ToListAsync(CancellationToken);
        var query = new GetMovieDownloadPreviewCommand([
            new DownloadMediaDTO
            {
                Type = PlexMediaType.Movie,
                SelectionKind = null,
                PlexServerId = movies[0].PlexServerId,
                PlexLibraryId = movies[0].PlexLibraryId,
                MediaIds = movies.Select(x => x.Id).ToList(),
                Qualities = movies
                    .SelectMany(x =>
                        x.MediaDataList.Take(1)
                            .Select(data => new PlexMediaQualityDTO
                            {
                                MediaId = x.Id,
                                DataId = data.Id,
                                MediaDataType = PlexMediaType.Movie,
                                VideoQuality = VideoQuality.UHD_4K,
                            })
                    )
                    .ToList(),
            },
        ]);

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(query);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        movies.Count.ShouldBe(2);
        var previews = result.Value.OrderBy(x => x.Id).ToList();
        previews
            .Select(x => (x.Id, x.Title, x.MediaType, x.Size))
            .ShouldBe(
                movies
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.Title, PlexMediaType.Movie, x.MediaDataList.Single().Size))
            );
        foreach (var preview in previews)
        {
            var data = movies.Single(x => x.Id == preview.Id).MediaDataList.Single();
            var quality = preview.Qualities.Single();
            (quality.MediaId, quality.DataId, quality.VideoQuality, quality.MediaDataType).ShouldBe(
                (preview.Id, data.Id, data.VideoQuality, PlexMediaType.Movie)
            );
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Arguments(true, true)]
    public async Task ShouldRejectUnavailableLibraryBeforePreviewOrPersistence(
        bool includeValidSelectionFirst,
        bool disabledServer = false
    )
    {
        // Arrange
        await SetupDatabase(62571, config =>
        {
            config.PlexServerCount = disabledServer ? 2 : 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var dbContext = IDbContext;
        var movies = await dbContext
            .PlexMovies.Include(x => x.MediaDataList)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        var movie = movies[^1];
        if (disabledServer)
        {
            movie.PlexServerId.ShouldNotBe(movies[0].PlexServerId);
            var server = await dbContext
                .PlexServers.AsTracking()
                .SingleAsync(x => x.Id == movie.PlexServerId, CancellationToken);
            server.IsEnabled = false;
            await dbContext.SaveChangesAsync(CancellationToken);
            (await dbContext.PlexMovies.AnyAsync(x => x.Id == movie.Id, CancellationToken)).ShouldBeTrue();
        }
        (await dbContext.PlexLibraries.AnyAsync(x => x.Id == int.MaxValue, CancellationToken)).ShouldBeFalse();
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = movie.PlexServerId,
            PlexLibraryId = disabledServer ? movie.PlexLibraryId : int.MaxValue,
            MediaIds = [movie.Id],
            Qualities = [],
        };

        List<DownloadMediaDTO> selections = includeValidSelectionFirst
            ?
            [
                selection with
                {
                    PlexLibraryId = movies[0].PlexLibraryId,
                    PlexServerId = movies[0].PlexServerId,
                    MediaIds = [movies[0].Id],
                },
                selection,
            ]
            : [selection];

        // Act
        var preview = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(
            new GetMovieDownloadPreviewCommand(selections)
        );
        var generated = await Mock.Create<GenerateDownloadTaskMoviesCommandHandler>()
            .ExecuteAsync(new GenerateDownloadTaskMoviesCommand(selections), CancellationToken);

        // Assert
        preview.IsFailed.ShouldBeTrue();
        preview.Errors.Count.ShouldBe(1);
        preview.ToResult().Has400BadRequestError().ShouldBeTrue();
        generated.IsFailed.ShouldBeTrue();
        generated.Errors.Count.ShouldBe(1);
        generated.ToResult().Has400BadRequestError().ShouldBeTrue();
        using var after = IDbContext;
        (await after.DownloadTaskMovie.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMovieFile.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskMovieFileLogs.IgnoreQueryFilters().AnyAsync(CancellationToken)).ShouldBeFalse();
        var parts = await after.PlexMovieData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        parts
            .Select(x => (x.Id, x.PlexMovieId, x.Size))
            .ShouldBe(
                movies
                    .Select(x => x.MediaDataList.Single())
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.PlexMovieId, x.Size))
            );
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task ShouldPreviewExactlyTheQueuedVersionParts(bool explicitVersion, bool stale)
    {
        // Arrange: two parts in the original version, plus a higher-quality single-file version.
        await SetupDatabase(53419, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.IncludeMultiPartMovies = true;
        });
        var db = IDbContext;
        var movies = await db
            .PlexMovies.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var control = movies[0];
        var movie = movies[1];
        control.PlexLibraryId.ShouldBe(movie.PlexLibraryId);
        var original = movie.MediaDataList.OrderBy(x => x.Id).ToArray();
        original.Length.ShouldBe(2);
        original.Select(x => x.PlexApiMediaId).Distinct().Count().ShouldBe(1);
        var alternative = FakeData.GetPlexMovieMediaData(new Seed(9021)).Generate();
        db.Entry(alternative)
            .CurrentValues.SetValues(
                new
                {
                    PlexMovieId = movie.Id,
                    movie.PlexLibraryId,
                    movie.PlexServerId,
                    movie.PlexApiRatingKey,
                    VideoQuality = VideoQuality.UHD_4K,
                    Size = 912345L,
                }
            );
        alternative.PlexApiMediaId.ShouldNotBe(original[0].PlexApiMediaId);
        db.PlexMovieData.Add(alternative);
        await db.SaveChangesAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            MediaIds = [movie.Id],
            PlexServerId = movie.PlexServerId,
            PlexLibraryId = movie.PlexLibraryId,
            Qualities =
                explicitVersion || stale
                    ?
                    [
                        new PlexMediaQualityDTO
                        {
                            MediaId = movie.Id,
                            DataId = stale ? int.MaxValue : original[1].Id,
                            MediaDataType = PlexMediaType.Movie,
                            VideoQuality = original[1].VideoQuality,
                        },
                    ]
                    : [],
        };

        // Act
        var conflict = explicitVersion ? alternative : original[0];
        List<DownloadMediaDTO> selections =
        [
            selection with
            {
                MediaIds = [control.Id],
                Qualities =
                [
                    new PlexMediaQualityDTO
                    {
                        MediaId = movie.Id,
                        DataId = conflict.Id,
                        MediaDataType = PlexMediaType.Movie,
                        VideoQuality = conflict.VideoQuality,
                    },
                ],
            },
            selection with
            {
                KeepCompletedInDownloadFolder = true,
            },
        ];
        var preview = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(
            new GetMovieDownloadPreviewCommand(selections)
        );
        var generator = Mock.Create<GenerateDownloadTaskMoviesCommandHandler>();
        var created = await generator.ExecuteAsync(
            new GenerateDownloadTaskMoviesCommand(selections),
            CancellationToken
        );
        var replay = await generator.ExecuteAsync(new GenerateDownloadTaskMoviesCommand(selections), CancellationToken);

        // Assert
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        (created.Value.Movies, created.Value.Total).ShouldBe((2, 2));
        replay.IsSuccess.ShouldBeTrue();
        replay.Errors.ShouldBeEmpty();
        replay.Value.Total.ShouldBe(0);
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var shown = preview.Value.ToDictionary(x => x.Id);
        shown.Keys.Order().ShouldBe(movies.Select(x => x.Id));
        using var after = IDbContext;
        var roots = await after.DownloadTaskMovie.Include(x => x.Children).ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        created.Value.RootTaskIds.Order().ShouldBe(roots.Select(x => x.Id).Order());
        replay.Value.RootTaskIds.Order().ShouldBe(roots.Select(x => x.Id).Order());
        foreach (var source in movies)
        {
            var expected =
                source == control ? control.MediaDataList.ToArray()
                : explicitVersion ? original
                : [alternative];
            var root = roots.Single(x => x.PlexApiRatingKey == source.PlexApiRatingKey);
            root.Children.OrderBy(x => x.PlexApiPartId)
                .Select(x =>
                    (
                        x.ParentId,
                        x.PlexApiMediaId,
                        x.PlexApiPartId,
                        x.DataTotal,
                        x.DirectoryMeta.KeepCompletedInDownloadFolder
                    )
                )
                .ShouldBe(
                    expected
                        .OrderBy(x => x.PlexApiPartId)
                        .Select(x => (root.Id, x.PlexApiMediaId, x.PlexApiPartId, x.Size, source == movie))
                );
            shown[source.Id].Size.ShouldBe(expected.Sum(x => x.Size));
            shown[source.Id].Qualities.Select(x => x.DataId).Order().ShouldBe(expected.Select(x => x.Id).Order());
        }
        var logs = await after.DownloadTaskMovieFileLogs.ToListAsync(CancellationToken);
        logs.Select(x => (x.DownloadTaskFileId, x.DownloadTaskMovieId, x.Status))
            .ShouldBe(
                roots.SelectMany(x => x.Children).Select(x => (x.Id, x.ParentId, DownloadStatus.Queued)),
                ignoreOrder: true
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ShouldSelectTheSameMultipartVersion_WhenTopQualityTiesInEitherOrder(bool reverse)
    {
        // Arrange
        var seed = new Seed(53420);
        var movie = FakeData.GetPlexMovies(seed).Generate();
        var parts = FakeData.GetPlexMovieMediaData(seed).Generate(3);
        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            part.Id = 10 + index;
            part.UpdateInitProperty(nameof(part.VideoQuality), VideoQuality.FullHD);
            part.UpdateInitProperty(nameof(part.PlexApiMediaId), index == 0 ? 1L : 2L);
        }
        if (reverse)
            parts.Reverse();
        movie.MediaDataList.Clear();
        foreach (var part in parts)
            movie.MediaDataList.Add(part);

        // Act
        var selected = MovieDownloadParts.Select(movie, null);

        // Assert
        selected.Select(x => x.Id).Order().ShouldBe([11, 12]);
        selected.ShouldAllBe(x => x.PlexApiMediaId == 2L);
        selected.Select(x => x.PlexApiPartId).Distinct().Count().ShouldBe(2);
    }

    [Test]
    [Arguments(DownloadStatus.Queued)]
    [Arguments(DownloadStatus.Completed)]
    public async Task ShouldReturnSelectedMoviesWithExactSizes_WhenMatchingTaskHasStatus(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(23457, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
        });
        var dbContext = IDbContext;
        var movies = await dbContext
            .PlexMovies.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var targetMovie = movies[0];
        var queueSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = targetMovie.PlexServerId,
            PlexLibraryId = targetMovie.PlexLibraryId,
            MediaIds = [targetMovie.Id],
            Qualities = [],
        };
        var creator = Mock.Create<GenerateDownloadTaskMoviesCommandHandler>();
        var created = await creator.ExecuteAsync(
            new GenerateDownloadTaskMoviesCommand([queueSelection]),
            CancellationToken
        );
        created.IsSuccess.ShouldBeTrue();
        created.Errors.Count.ShouldBe(0);
        created.Value.Movies.ShouldBe(1);

        var queuedTask = await dbContext
            .DownloadTaskMovie.IncludeAll()
            .AsTracking()
            .SingleAsync(x => x.PlexApiRatingKey == targetMovie.PlexApiRatingKey, CancellationToken);
        queuedTask.Children.Count.ShouldBe(1);
        queuedTask.Children.Single().DownloadStatus.ShouldBe(DownloadStatus.Queued);
        queuedTask.Children.Single().DownloadStatus = status;
        queuedTask.Calculate();
        await dbContext.SaveChangesAsync(CancellationToken);

        var persistedTask = await dbContext
            .DownloadTaskMovie.IncludeAll()
            .SingleAsync(x => x.PlexApiRatingKey == targetMovie.PlexApiRatingKey, CancellationToken);
        persistedTask.DownloadStatus.ShouldBe(status);
        persistedTask.Children.Single().DownloadStatus.ShouldBe(status);

        var previewSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = targetMovie.PlexServerId,
            PlexLibraryId = targetMovie.PlexLibraryId,
            MediaIds = movies.Select(x => x.Id).ToList(),
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(
            new GetMovieDownloadPreviewCommand([previewSelection])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var expectedMovies = movies.OrderByNatural(x => x.Title).ToList();
        var previews = result.Value.ToList();
        previews
            .Select(x => (x.Id, x.Title, x.Size, x.ChildCount, x.MediaType))
            .ShouldBe(
                expectedMovies
                    .Select(x => (x.Id, x.Title, x.MediaDataList.Sum(y => y.Size), x.ChildCount, x.Type))
                    .ToList()
            );

        foreach (var movie in expectedMovies)
        {
            var preview = previews.Single(x => x.Id == movie.Id);
            preview
                .Qualities.OrderBy(x => x.DataId)
                .Select(x => (x.DataId, x.MediaId, x.VideoQuality, x.MediaDataType))
                .ShouldBe(
                    movie
                        .MediaDataList.OrderBy(x => x.Id)
                        .Select(x => (x.Id, movie.Id, x.VideoQuality, x.Type))
                        .ToList()
                );
        }
    }
}
