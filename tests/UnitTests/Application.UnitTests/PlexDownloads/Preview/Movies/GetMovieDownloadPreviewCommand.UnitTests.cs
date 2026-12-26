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
    public async Task ShouldRejectMissingLibraryBeforePreviewOrPersistence(bool includeValidSelectionFirst)
    {
        // Arrange
        await SetupDatabase(62571, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var dbContext = IDbContext;
        var movie = await dbContext.PlexMovies.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var part = movie.MediaDataList.Single();
        (await dbContext.PlexLibraries.AnyAsync(x => x.Id == int.MaxValue, CancellationToken)).ShouldBeFalse();
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Movie,
            SelectionKind = null,
            PlexServerId = movie.PlexServerId,
            PlexLibraryId = int.MaxValue,
            MediaIds = [movie.Id],
            Qualities = [],
        };

        List<DownloadMediaDTO> selections = includeValidSelectionFirst
            ? [selection with { PlexLibraryId = movie.PlexLibraryId }, selection]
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
        (await dbContext.DownloadTaskMovie.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskMovieFile.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.DownloadTaskMovieFileLogs.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.PlexMovieData.SingleAsync(CancellationToken)).Id.ShouldBe(part.Id);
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
            config.MovieCount = 1;
            config.IncludeMultiPartMovies = true;
        });
        var db = IDbContext;
        var movie = await db.PlexMovies.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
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
        var preview = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(
            new GetMovieDownloadPreviewCommand([selection])
        );
        var created = await Mock.Create<GenerateDownloadTaskMoviesCommandHandler>()
            .ExecuteAsync(new GenerateDownloadTaskMoviesCommand([selection]), CancellationToken);

        // Assert
        created.IsSuccess.ShouldBeTrue();
        created.Errors.ShouldBeEmpty();
        created.Value.Total.ShouldBe(1);
        preview.IsSuccess.ShouldBeTrue();
        preview.Errors.ShouldBeEmpty();
        var expected = explicitVersion ? original : [alternative];
        var files = await db.DownloadTaskMovieFile.OrderBy(x => x.PlexApiPartId).ToListAsync(CancellationToken);
        var rootId = created.Value.RootTaskIds.Single();
        files
            .Select(x => (x.ParentId, x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal))
            .ShouldBe(
                expected.OrderBy(x => x.PlexApiPartId).Select(x => (rootId, x.PlexApiMediaId, x.PlexApiPartId, x.Size))
            );
        var shown = preview.Value.Single();
        shown.Size.ShouldBe(files.Sum(x => x.DataTotal));
        shown.Qualities.Select(x => x.DataId).Order().ShouldBe(expected.Select(x => x.Id).Order());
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
