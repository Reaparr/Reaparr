using FlexQuery.NET.Models;
using SortDirection = Reaparr.Domain.SortDirection;

namespace Reaparr.Application.UnitTests;

public class GetMovieMediaOverviewCommandUnitTests : BaseCommandUnitTest<GetMediaOverviewMovieCommand>
{
    [Test]
    public async Task ShouldReturnOrderedBoundedMoviePageFromSnapshotRows()
    {
        // Arrange
        await SetupDatabase(84001, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });
        var movieIds = await IDbContext.PlexMovies.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = await IDbContext
            .PlexMovies.Where(x => x.Id == movieIds[0])
            .Select(x => x.PlexLibraryId)
            .SingleAsync(CancellationToken);
        const int expectedYear = 1999;
        await IDbContext
            .PlexMovies.Where(x => x.Id == movieIds[1])
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Year, expectedYear), CancellationToken);
        var setupContext = IDbContext;
        await setupContext.MediaOverviewMovieSnapshots.AddRangeAsync(
            movieIds.Select((id, index) => CreateMovieSnapshot(id, movieIds.Count - index - 1, libraryId)),
            CancellationToken
        );
        await setupContext.SaveChangesAsync(CancellationToken);
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            new GetMediaOverviewMovieCommand(
                new MediaQueryFilter
                {
                    MediaType = PlexMediaType.Movie,
                    PlexLibraryId = libraryId,
                    FilterOfflineMedia = false,
                    FilterOwnedMedia = false,
                    Parameters = new FlexQueryParameters
                    {
                        Page = 2,
                        PageSize = 1,
                        Sort = "year:desc",
                    },
                }
            )
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Items.Count.ShouldBe(1);
        result.Value.TotalCount.ShouldBe(3);
        result.Value.Items[0].Id.ShouldBe(movieIds[1]);
        result.Value.Items[0].Year.ShouldBe(expectedYear);
        result.Value.Items[0].SortIndex.ShouldBe(2);
        result.Errors.Count.ShouldBe(0);
        result.Value.QueryHash.ShouldBe(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.Movie,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 2,
                    PageSize = 1,
                    Sort = "year:desc",
                },
            }.QueryHash
        );
        result.Value.Page.ShouldBe(2);
        result.Value.PageSize.ShouldBe(1);
        result.Value.Items[0].Type.ShouldBe(PlexMediaType.Movie);
        result
            .Value.Items[0]
            .Year.ShouldBe(
                await IDbContext
                    .PlexMovies.Where(x => x.Id == movieIds[1])
                    .Select(x => x.Year)
                    .SingleAsync(CancellationToken)
            );
        result.Value.Items[0].GrandChildCount.ShouldBe(0);
        result.Value.Items[0].Qualities.Select(x => x.VideoQuality).ShouldBeInOrder();
    }

    [Test]
    public async Task ShouldBuildNavigationIndexesFromFullOrderedSnapshot_WhenFirstPageIsBounded()
    {
        // Arrange
        await SetupDatabase(84003, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });
        var dbContext = IDbContext;
        var movies = await dbContext.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = movies[0].PlexLibraryId;
        await dbContext
            .PlexMovies.Where(x => x.Id == movies[0].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "alien"), CancellationToken);
        await dbContext
            .PlexMovies.Where(x => x.Id == movies[1].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "blade runner"), CancellationToken);
        await dbContext
            .PlexMovies.Where(x => x.Id == movies[2].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "arrival"), CancellationToken);
        await dbContext.MediaOverviewMovieSnapshots.AddRangeAsync(
            movies.Select((movie, index) => CreateMovieSnapshot(movie.Id, index, libraryId)),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters
            {
                Page = 1,
                PageSize = 1,
                Sort = "sortIndex:asc",
            },
        };

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Items.Count.ShouldBe(1);
        result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("A", 0), ("B", 1)]);
    }

    [Test]
    public async Task ShouldReturnNavigationIndexes_WhenRequestingLaterPage()
    {
        // Arrange
        await SetupDatabase(84005, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });
        var dbContext = IDbContext;
        var movies = await dbContext.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = movies[0].PlexLibraryId;
        await dbContext.MediaOverviewMovieSnapshots.AddRangeAsync(
            movies.Select((movie, index) => CreateMovieSnapshot(movie.Id, index, libraryId)),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters
            {
                Page = 2,
                PageSize = 1,
                Sort = "sortIndex:asc",
            },
        };

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Page.ShouldBe(2);
        result.Value.NavigationIndexes.ShouldNotBeEmpty();
        result.Value.NavigationIndexes[0].Index.ShouldBe(0);
    }

    [Test]
    [Arguments("sortIndex:asc")]
    [Arguments("sortIndex:desc")]
    [Arguments("year:asc")]
    [Arguments("year:desc")]
    [Arguments("addedAt:asc")]
    [Arguments("addedAt:desc")]
    [Arguments("updatedAt:asc")]
    [Arguments("updatedAt:desc")]
    [Arguments("duration:asc")]
    [Arguments("duration:desc")]
    [Arguments("mediaSize:asc")]
    [Arguments("mediaSize:desc")]
    [Arguments("videoQuality:asc")]
    [Arguments("videoQuality:desc")]
    public async Task ShouldReturnNavigationIndexes_ForEverySupportedSort(string sort)
    {
        // Arrange
        await SetupDatabase(84004, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });
        var dbContext = IDbContext;
        var movies = await dbContext.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = movies[0].PlexLibraryId;
        await dbContext.MediaOverviewMovieSnapshots.AddRangeAsync(
            movies.Select(
                (movie, index) =>
                {
                    var snapshot = CreateMovieSnapshot(movie.Id, index, libraryId);
                    snapshot.QualityRank = movies.Count - index - 1;
                    return snapshot;
                }
            ),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters
            {
                Page = 1,
                PageSize = 1,
                Sort = sort,
            },
        };
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var direction = sort.EndsWith(":desc", StringComparison.Ordinal) ? SortDirection.Desc : SortDirection.Asc;
        var qualitySort = sort.StartsWith("videoQuality:", StringComparison.Ordinal);
        int expectedFirstId;
        if (qualitySort)
            expectedFirstId = direction == SortDirection.Desc ? movies[0].Id : movies[^1].Id;
        else
            expectedFirstId = direction == SortDirection.Desc ? movies[^1].Id : movies[0].Id;
        result.Value.Items.Select(x => x.Id).ShouldBe([expectedFirstId]);
        result.Value.NavigationIndexes.ShouldNotBeEmpty();
        result.Value.NavigationIndexes[0].Index.ShouldBe(0);
        result.Value.NavigationIndexes.ShouldAllBe(x => x.Index >= 0 && x.Index < result.Value.TotalCount);
    }

    [Test]
    [Arguments("eng", null, 3, 0)]
    [Arguments(null, "nld", 4, 0)]
    [Arguments("eng", "nld", 2, 1)]
    public async Task ShouldMatchLanguagesOnOneFileBeforePaging_WhenLanguageFiltersAreSet(
        string? audio,
        string? subtitle,
        int expectedCount,
        int firstMovie
    )
    {
        // Arrange
        await SetupDatabase(84589, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 4;
        });
        var dbContext = IDbContext;
        var parts = await dbContext.PlexMovieData.OrderBy(x => x.PlexMovieId).ToListAsync(CancellationToken);
        parts.Count.ShouldBe(4);
        var libraryId = parts[0].PlexLibraryId;
        dbContext.MediaOverviewMovieSnapshots.AddRange(
            parts.Select((part, i) => CreateMovieSnapshot(part.PlexMovieId, i, libraryId))
        );
        var alternate = FakeData.GetPlexMovieMediaData(new Seed(84590)).Generate();
        alternate.PlexMovieId = parts[0].PlexMovieId;
        alternate.PlexServerId = parts[0].PlexServerId;
        alternate.PlexLibraryId = libraryId;
        dbContext.PlexMovieData.Add(alternate);
        var english = new StreamLanguage { LanguageCode = "eng", LanguageTag = "en" };
        var dutch = new StreamLanguage { LanguageCode = "nld", LanguageTag = "nl" };
        dbContext.StreamLanguages.AddRange(english, dutch);
        await dbContext.SaveChangesAsync(CancellationToken);

        foreach (var part in parts.Take(3))
            dbContext.PlexMovieDataStreams.Add(
                new PlexMovieDataStream
                {
                    MediaDataId = part.Id,
                    PlexApiStreamId = 1,
                    StreamType = StreamType.Audio,
                    LanguageId = english.Id,
                }
            );
        foreach (var part in parts.Skip(1).Append(alternate))
            dbContext.PlexMovieDataStreams.Add(
                new PlexMovieDataStream
                {
                    MediaDataId = part.Id,
                    PlexApiStreamId = 2,
                    StreamType = StreamType.Subtitle,
                    LanguageId = dutch.Id,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedMovieId = parts[firstMovie].PlexMovieId;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.Movie
                        && command.PlexLibraryId == libraryId
                        && command.Items.Count == 1
                        && command.Items[0].Id == expectedMovieId
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            AudioLanguage = audio,
            SubtitleLanguage = subtitle,
            Parameters = new FlexQueryParameters { Page = 1, PageSize = 1 },
        };

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(expectedCount);
        result.Value.Items.Select(x => x.Id).ShouldBe([expectedMovieId]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldMatchEquivalentLanguageCodesAndTags_WhenFilteringByCanonicalLanguage()
    {
        // Arrange
        await SetupDatabase(84592, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 4;
        });
        var dbContext = IDbContext;
        var parts = await dbContext.PlexMovieData.OrderBy(x => x.PlexMovieId).ToListAsync(CancellationToken);
        parts.Count.ShouldBe(4);
        var libraryId = parts[0].PlexLibraryId;
        dbContext.MediaOverviewMovieSnapshots.AddRange(
            parts.Select((part, i) => CreateMovieSnapshot(part.PlexMovieId, i, libraryId))
        );
        var languages = new[]
        {
            new StreamLanguage { LanguageCode = "nld", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "dut", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "und", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "eng", LanguageTag = "en" },
        };
        dbContext.StreamLanguages.AddRange(languages);
        await dbContext.SaveChangesAsync(CancellationToken);

        for (var i = 0; i < parts.Count; i++)
            dbContext.PlexMovieDataStreams.Add(
                new PlexMovieDataStream
                {
                    MediaDataId = parts[i].Id,
                    PlexApiStreamId = 1,
                    StreamType = StreamType.Audio,
                    LanguageId = languages[i].Id,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedMovieIds = parts.Take(3).Select(x => x.PlexMovieId).ToList();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.Movie
                        && command.PlexLibraryId == libraryId
                        && command.Items.Select(item => item.Id).SequenceEqual(expectedMovieIds)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            AudioLanguage = "nld",
            Parameters = new FlexQueryParameters { Page = 1, PageSize = 10 },
        };

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(3);
        result.Value.Items.Select(x => x.Id).ShouldBe(expectedMovieIds);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldFilterSnapshotRowsBeforePaging()
    {
        await SetupDatabase(84002, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
        });
        var movies = await IDbContext.PlexMovies.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = movies[0].PlexLibraryId;
        var setupContext = IDbContext;
        await setupContext.MediaOverviewMovieSnapshots.AddRangeAsync(
            movies.Select((movie, index) => CreateMovieSnapshot(movie.Id, index, libraryId)),
            CancellationToken
        );
        await setupContext.SaveChangesAsync(CancellationToken);
        var genre = new PlexGenreVideo
        {
            Name = "Drama",
            Key = "drama",
            Type = PlexGenreType.Drama,
        };
        await setupContext.PlexGenresVideo.AddAsync(genre, CancellationToken);
        await setupContext.SaveChangesAsync(CancellationToken);
        await setupContext.PlexMovieGenres.AddAsync(
            new PlexMovieGenres(genre.Id, libraryId, movies[0].Id),
            CancellationToken
        );
        await setupContext.SaveChangesAsync(CancellationToken);
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            new GetMediaOverviewMovieCommand(
                new MediaQueryFilter
                {
                    MediaType = PlexMediaType.Movie,
                    PlexLibraryId = libraryId,
                    FilterOfflineMedia = false,
                    FilterOwnedMedia = false,
                    Parameters = new FlexQueryParameters
                    {
                        Page = 1,
                        PageSize = 1,
                        Filter = $"Genres:any:Id:eq:{genre.Id}",
                    },
                }
            )
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([movies[0].Id]);
        result.Errors.Count.ShouldBe(0);
        result.Value.Page.ShouldBe(1);
        result.Value.PageSize.ShouldBe(1);
        result.Value.Items[0].Type.ShouldBe(PlexMediaType.Movie);
    }

    [Test]
    public async Task ShouldRejectPageSizeAboveHardMaximumBeforeDatabaseWork()
    {
        // Arrange
        var command = new GetMediaOverviewMovieCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.Movie,
                PlexLibraryId = 0,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters { Page = 1, PageSize = 101 },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextFactory>().Verify(x => x.CreateAsync(), Times.Never());
    }

    [Test]
    public async Task ShouldFallbackOnce_WhenComparisonFilterRequested()
    {
        // Arrange
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = 0,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            ComparisonState = PlexMediaComparisonState.Missing,
            Parameters = new FlexQueryParameters { Page = 1, PageSize = 25 },
        };
        var expected = new PagedMediaQueryResult
        {
            QueryHash = filter.QueryHash,
            Page = 1,
            PageSize = 25,
        };
        Mock.SetupCommand<Result<PagedMediaQueryResult>>(command =>
                command is GetMovieMediaByTypeCommand && ((GetMovieMediaByTypeCommand)command).Filter == filter
            )
            .ReturnsAsync(Result.Ok(expected))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBeSameAs(expected);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IReaparrDbContextFactory>().Verify(x => x.CreateAsync(), Times.Never());
    }

    [Test]
    public async Task ShouldPropagateTypedQueryFailure_WhenMovieSnapshotIsMissing()
    {
        // Arrange
        await SetupDatabase(84008, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var dbContext = IDbContext;
        var libraryId = await dbContext.PlexMovies.Select(x => x.PlexLibraryId).SingleAsync(CancellationToken);
        (await dbContext.MediaOverviewMovieSnapshots.CountAsync(CancellationToken)).ShouldBe(0);
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters { Page = 1, PageSize = 25 },
        };
        var expected = Result.Fail<PagedMediaQueryResult>("Canonical query failed");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.Is<GetMovieMediaByTypeCommand>(c => c.Filter == filter), CancellationToken))
            .ReturnsAsync(expected)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewMovieCommand(filter));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].ShouldBeSameAs(expected.Errors[0]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldRejectTvShowFilter_WithoutDatabaseAccess()
    {
        // Arrange
        var command = new GetMediaOverviewMovieCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.TvShow,
                PlexLibraryId = 0,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters { Page = 1, PageSize = 25 },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBeGreaterThan(0);
        Mock.Mock<IReaparrDbContextFactory>().Verify(x => x.CreateAsync(), Times.Never());
    }

    private static MediaOverviewMovieSnapshot CreateMovieSnapshot(int movieId, int rank, int libraryId) =>
        new()
        {
            PlexMovieId = movieId,
            PlexLibraryId = libraryId,
            TitleRank = rank,
            YearRank = rank,
            AddedAtRank = rank,
            UpdatedAtRank = rank,
            DurationRank = rank,
            MediaSizeRank = rank,
            QualityRank = rank,
        };
}
