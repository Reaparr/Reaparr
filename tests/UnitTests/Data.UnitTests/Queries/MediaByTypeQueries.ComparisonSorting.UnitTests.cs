using FlexQuery.NET.Models;
using Reaparr.Application.Contracts;

namespace Reaparr.Data.UnitTests;

public abstract class ComparisonSortingTestBase<TCommand> : BaseCommandUnitTest<TCommand>
    where TCommand : class
{
    protected ComparisonSortingTestBase()
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<ICommand<Result>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());
    }

    protected void ConfigureComparisonProjection(
        PlexMediaType mediaType,
        int libraryId,
        IReadOnlyCollection<int> ids,
        IReadOnlyDictionary<int, PlexMediaComparisonState> states,
        int expectedInvocationCount = 4
    )
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == mediaType
                        && command.PlexLibraryId == libraryId
                        && command.Items.Count == ids.Count
                        && command.Items.Select(item => item.Id).ToHashSet().SetEquals(ids)
                        && command.Items.All(item => item.PlexLibraryId == libraryId)
                    ),
                    CancellationToken
                )
            )
            .Callback<ICommand<Result>, CancellationToken>(
                (command, _) =>
                {
                    foreach (var item in ((ApplyComparisonStateCommand)command).Items)
                        item.SetComparisonState(states[item.Id]);
                }
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(expectedInvocationCount));
    }
}

public class GetMovieMediaByTypeCommandComparisonSortingUnitTests
    : ComparisonSortingTestBase<GetMovieMediaByTypeCommand>
{
    [Test]
    public async Task ShouldSortComparisonStateBeforePaging_WithDeterministicTitleAndIdTies()
    {
        var fixture = await ArrangeMovieFixtureAsync();
        var tiedIds = new[] { fixture.Ids[1], fixture.Ids[3] };
        var tiedMovies = await IDbContext
            .PlexMovies.Where(x => tiedIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.SearchTitle,
                x.SortIndex,
            })
            .ToListAsync(CancellationToken);
        tiedMovies
            .Select(x => (x.Id, x.SearchTitle, x.SortIndex))
            .ShouldBe([(fixture.Ids[1], "alpha", 1), (fixture.Ids[3], "alpha", 1)]);
        ConfigureComparisonProjection(
            PlexMediaType.Movie,
            fixture.LibraryId,
            fixture.Ids,
            new Dictionary<int, PlexMediaComparisonState>
            {
                [fixture.Ids[0]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[1]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[2]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[3]] = PlexMediaComparisonState.Owned,
            }
        );

        var ascendingPage1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "comparisonState:asc,Title:asc")
        );
        var ascendingPage2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 2, "comparisonState:asc,Title:asc")
        );
        var descendingPage1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "comparisonState:desc,Title:asc")
        );
        var descendingPage2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 2, "comparisonState:desc,Title:asc")
        );

        foreach (var result in new[] { ascendingPage1, ascendingPage2, descendingPage1, descendingPage2 })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.TotalCount.ShouldBe(4);
            result.Value.MediaCount.ShouldBe(4);
            result
                .Value.Items.Select(x => x.SortIndex)
                .ShouldBe(result.Value.Page == 1 ? new[] { 1, 2 } : new[] { 3, 4 });
            (result.Value.MediaSize, result.Value.TotalMediaSize).ShouldBe((1000L, 1000L));
        }

        ascendingPage1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[3]]);
        ascendingPage2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[2], fixture.Ids[0]]);
        descendingPage1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[2], fixture.Ids[0]]);
        descendingPage2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[3]]);
        ascendingPage1.Value.Items.Select(x => x.ComparisonId).ShouldBe([1, 1]);
        descendingPage1.Value.Items.Select(x => x.ComparisonId).ShouldBe([3, 3]);
        ascendingPage1
            .Value.Items.Select(x => (x.Id, x.Title, x.SortIndex))
            .ShouldBe([(fixture.Ids[1], "The Alpha", 1), (fixture.Ids[3], "The Alpha", 2)]);
        ascendingPage1.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("A", 0), ("B", 2), ("Z", 3)]);
        descendingPage1
            .Value.NavigationIndexes.Select(x => (x.Label, x.Index))
            .ShouldBe([("B", 0), ("Z", 1), ("A", 2)]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments("comparisonState:asc")]
    [Arguments("comparisonState:asc,Title:asc")]
    public async Task ShouldUseNormalizedTitlesInsteadOfLibraryRanks_WhenComparisonStatesTieAcrossLibraries(string sort)
    {
        // Arrange
        await SetupDatabase(70243, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
            config.MovieCount = 1;
        });
        var db = IDbContext;
        var movies = await db
            .PlexMovies.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        movies.Select(x => x.PlexLibraryId).Distinct().Count().ShouldBe(2);
        var firstId = movies[0].Id;
        var secondId = movies[1].Id;
        await db.PlexMovies.ExecuteUpdateAsync(
            update =>
                update
                    .SetProperty(x => x.Title, x => x.Id == firstId ? "Bravo" : "The Alpha")
                    .SetProperty(x => x.SearchTitle, x => x.Id == firstId ? "bravo" : "alpha")
                    .SetProperty(x => x.SortIndex, 1),
            CancellationToken
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c => c.PlexLibraryId == null && c.Items.Count == 2),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(CreateCommand(0, 1, sort, pageSize: 1));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(2);
        result.Value.Items.Select(x => (x.Id, x.Title, x.SortIndex)).ShouldBe([(secondId, "The Alpha", 1)]);
        result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("A", 0), ("B", 1)]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldUseRawVideoQualityInNavigation_WhenSortingBeforeComparisonState()
    {
        // Arrange
        var fixture = await ArrangeMovieFixtureAsync();
        var dbContext = IDbContext;
        var qualityByMovieId = new Dictionary<int, VideoQuality>
        {
            [fixture.Ids[0]] = VideoQuality.FullHD,
            [fixture.Ids[1]] = VideoQuality.HD,
            [fixture.Ids[2]] = VideoQuality.FullHD,
            [fixture.Ids[3]] = VideoQuality.HD,
        };
        var mediaDataMovieIds = await dbContext
            .PlexMovieData.Where(x => fixture.Ids.Contains(x.PlexMovieId))
            .Select(x => x.PlexMovieId)
            .ToListAsync(CancellationToken);
        mediaDataMovieIds.OrderBy(x => x).ShouldBe(fixture.Ids.OrderBy(x => x));
        foreach (var (movieId, quality) in qualityByMovieId)
        {
            await dbContext
                .PlexMovieData.Where(x => x.PlexMovieId == movieId)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.VideoQuality, quality), CancellationToken);
        }
        ConfigureComparisonProjection(
            PlexMediaType.Movie,
            fixture.LibraryId,
            fixture.Ids,
            new Dictionary<int, PlexMediaComparisonState>
            {
                [fixture.Ids[0]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[1]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[2]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[3]] = PlexMediaComparisonState.Missing,
            },
            expectedInvocationCount: 1
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "videoQuality:asc,comparisonState:asc", pageSize: 4)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(4);
        result.Value.MediaCount.ShouldBe(4);
        result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("720", 0), ("1080", 2)]);
        result
            .Value.Items.Select(x => (x.Id, x.Qualities.Single().VideoQuality, x.ComparisonId))
            .ShouldBe([
                (fixture.Ids[1], VideoQuality.HD, PlexMediaComparisonState.Owned.ToComparisonId()),
                (fixture.Ids[3], VideoQuality.HD, PlexMediaComparisonState.Missing.ToComparisonId()),
                (fixture.Ids[2], VideoQuality.FullHD, PlexMediaComparisonState.Owned.ToComparisonId()),
                (fixture.Ids[0], VideoQuality.FullHD, PlexMediaComparisonState.Missing.ToComparisonId()),
            ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    private async Task<(int LibraryId, List<int> Ids)> ArrangeMovieFixtureAsync()
    {
        await SetupDatabase(70240, cfg =>
        {
            cfg.PlexServerCount = 1;
            cfg.PlexMovieLibraryCount = 1;
            cfg.MovieCount = 4;
        });

        var dbContext = IDbContext;
        var libraryId = await dbContext.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var movieIds = await dbContext.PlexMovies.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var titleData = new[]
        {
            (Title: "Zulu", SortIndex: 4),
            (Title: "Alpha", SortIndex: 1),
            (Title: "Bravo", SortIndex: 2),
            (Title: "Alpha", SortIndex: 1),
        };
        for (var index = 0; index < movieIds.Count; index++)
        {
            var data = titleData[index];
            var movieId = movieIds[index];
            var mediaSize = (index + 1) * 100L;
            await dbContext
                .PlexMovies.Where(x => x.Id == movieId)
                .ExecuteUpdateAsync(
                    x =>
                        x.SetProperty(y => y.Title, data.Title == "Alpha" ? "The Alpha" : data.Title)
                            .SetProperty(y => y.SearchTitle, data.Title.ToLowerInvariant())
                            .SetProperty(y => y.SortIndex, data.SortIndex)
                            .SetProperty(y => y.MediaSize, mediaSize),
                    CancellationToken
                );
        }

        return (libraryId, movieIds);
    }

    private GetMovieMediaByTypeCommand CreateCommand(int libraryId, int page, string sort, int pageSize = 2) =>
        new(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.Movie,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = page,
                    PageSize = pageSize,
                    Sort = sort,
                },
            }
        );
}

public class GetTvShowMediaByTypeCommandComparisonSortingUnitTests
    : ComparisonSortingTestBase<GetTvShowMediaByTypeCommand>
{
    [Test]
    public async Task ShouldSortTvShowComparisonStateBeforePaging_AndPreserveSecondarySortPrecedence()
    {
        var fixture = await ArrangeTvShowFixtureAsync();
        ConfigureComparisonProjection(
            PlexMediaType.TvShow,
            fixture.LibraryId,
            fixture.Ids,
            new Dictionary<int, PlexMediaComparisonState>
            {
                [fixture.Ids[0]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[1]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[2]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[3]] = PlexMediaComparisonState.Owned,
            }
        );

        var ascendingPage1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "comparisonState:asc,Year:desc,Title:asc")
        );
        var ascendingPage2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 2, "comparisonState:asc,Year:desc,Title:asc")
        );
        var descendingPage1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "comparisonState:desc,Year:desc,Title:asc")
        );
        var descendingPage2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 2, "comparisonState:desc,Year:desc,Title:asc")
        );

        foreach (var result in new[] { ascendingPage1, ascendingPage2, descendingPage1, descendingPage2 })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.TotalCount.ShouldBe(4);
            result.Value.MediaCount.ShouldBe(4);
            result
                .Value.Items.Select(x => x.SortIndex)
                .ShouldBe(result.Value.Page == 1 ? new[] { 1, 2 } : new[] { 3, 4 });
            (result.Value.MediaSize, result.Value.TotalMediaSize).ShouldBe((1000L, 1000L));
        }

        ascendingPage1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[3]]);
        ascendingPage2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[0], fixture.Ids[2]]);
        descendingPage1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[0], fixture.Ids[2]]);
        descendingPage2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[3]]);
        ascendingPage1
            .Value.NavigationIndexes.Select(x => (x.Label, x.Index))
            .ShouldBe([("A", 0), ("C", 1), ("Z", 2), ("B", 3)]);
        descendingPage1
            .Value.NavigationIndexes.Select(x => (x.Label, x.Index))
            .ShouldBe([("Z", 0), ("B", 1), ("A", 2), ("C", 3)]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldUseRawVideoQualityInNavigation_WhenSortingTvShowsBeforeComparisonState()
    {
        // Arrange
        var fixture = await ArrangeTvShowFixtureAsync();
        var dbContext = IDbContext;
        (await dbContext.PlexTvShowMediaQualities.CountAsync(CancellationToken)).ShouldBe(0);
        dbContext.PlexTvShowMediaQualities.AddRange(
            new PlexTvShowMediaQuality
            {
                PlexLibraryId = fixture.LibraryId,
                PlexTvShowId = fixture.Ids[0],
                VideoQuality = VideoQuality.FullHD,
            },
            new PlexTvShowMediaQuality
            {
                PlexLibraryId = fixture.LibraryId,
                PlexTvShowId = fixture.Ids[1],
                VideoQuality = VideoQuality.HD,
            },
            new PlexTvShowMediaQuality
            {
                PlexLibraryId = fixture.LibraryId,
                PlexTvShowId = fixture.Ids[2],
                VideoQuality = VideoQuality.FullHD,
            },
            new PlexTvShowMediaQuality
            {
                PlexLibraryId = fixture.LibraryId,
                PlexTvShowId = fixture.Ids[3],
                VideoQuality = VideoQuality.HD,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        ConfigureComparisonProjection(
            PlexMediaType.TvShow,
            fixture.LibraryId,
            fixture.Ids,
            new Dictionary<int, PlexMediaComparisonState>
            {
                [fixture.Ids[0]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[1]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[2]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[3]] = PlexMediaComparisonState.Missing,
            },
            expectedInvocationCount: 1
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "videoQuality:asc,comparisonState:asc", pageSize: 4)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(4);
        result.Value.MediaCount.ShouldBe(4);
        result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("720", 0), ("1080", 2)]);
        result
            .Value.Items.Select(x => (x.Id, x.Qualities.Single().VideoQuality, x.ComparisonId))
            .ShouldBe([
                (fixture.Ids[1], VideoQuality.HD, PlexMediaComparisonState.Owned.ToComparisonId()),
                (fixture.Ids[3], VideoQuality.HD, PlexMediaComparisonState.Missing.ToComparisonId()),
                (fixture.Ids[2], VideoQuality.FullHD, PlexMediaComparisonState.Owned.ToComparisonId()),
                (fixture.Ids[0], VideoQuality.FullHD, PlexMediaComparisonState.Missing.ToComparisonId()),
            ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    private async Task<(int LibraryId, List<int> Ids)> ArrangeTvShowFixtureAsync()
    {
        await SetupDatabase(70241, cfg =>
        {
            cfg.PlexServerCount = 1;
            cfg.PlexTvShowLibraryCount = 1;
            cfg.TvShowCount = 4;
        });

        var dbContext = IDbContext;
        var libraryId = await dbContext.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var tvShowIds = await dbContext.PlexTvShows.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var titleData = new[]
        {
            (Title: "Zulu", SortIndex: 4, Year: 2020),
            (Title: "Alpha", SortIndex: 1, Year: 2021),
            (Title: "Bravo", SortIndex: 2, Year: 2010),
            (Title: "Charlie", SortIndex: 3, Year: 2010),
        };
        for (var index = 0; index < tvShowIds.Count; index++)
        {
            var data = titleData[index];
            var tvShowId = tvShowIds[index];
            var mediaSize = (index + 1) * 100L;
            await dbContext
                .PlexTvShows.Where(x => x.Id == tvShowId)
                .ExecuteUpdateAsync(
                    x =>
                        x.SetProperty(y => y.Title, data.Title)
                            .SetProperty(y => y.SearchTitle, data.Title.ToLowerInvariant())
                            .SetProperty(y => y.SortIndex, data.SortIndex)
                            .SetProperty(y => y.Year, data.Year)
                            .SetProperty(y => y.MediaSize, mediaSize),
                    CancellationToken
                );
        }

        return (libraryId, tvShowIds);
    }

    private GetTvShowMediaByTypeCommand CreateCommand(int libraryId, int page, string sort, int pageSize = 2) =>
        new(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.TvShow,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = page,
                    PageSize = pageSize,
                    Sort = sort,
                },
            }
        );
}

public class GetMusicArtistMediaByTypeCommandComparisonSortingUnitTests
    : ComparisonSortingTestBase<GetMusicArtistMediaByTypeCommand>
{
    [Test]
    public async Task ShouldSortMusicComparisonStateBeforePaging_WithDistinctStatesAndStableTies()
    {
        var fixture = await ArrangeMusicArtistFixtureAsync();
        ConfigureComparisonProjection(
            PlexMediaType.MusicArtist,
            fixture.LibraryId,
            fixture.Ids,
            new Dictionary<int, PlexMediaComparisonState>
            {
                [fixture.Ids[0]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[1]] = PlexMediaComparisonState.Owned,
                [fixture.Ids[2]] = PlexMediaComparisonState.Missing,
                [fixture.Ids[3]] = PlexMediaComparisonState.Owned,
            }
        );

        var ascendingPage1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "comparisonState:asc,Title:asc")
        );
        var ascendingPage2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 2, "comparisonState:asc,Title:asc")
        );
        var descendingPage1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 1, "comparisonState:desc,Title:asc")
        );
        var descendingPage2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateCommand(fixture.LibraryId, 2, "comparisonState:desc,Title:asc")
        );

        foreach (var result in new[] { ascendingPage1, ascendingPage2, descendingPage1, descendingPage2 })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.TotalCount.ShouldBe(4);
            result.Value.MediaCount.ShouldBe(4);
            result
                .Value.Items.Select(x => x.SortIndex)
                .ShouldBe(result.Value.Page == 1 ? new[] { 1, 2 } : new[] { 3, 4 });
            (result.Value.MediaSize, result.Value.TotalMediaSize).ShouldBe((1000L, 1000L));
        }

        ascendingPage1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[3]]);
        ascendingPage2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[2], fixture.Ids[0]]);
        descendingPage1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[2], fixture.Ids[0]]);
        descendingPage2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[3]]);
        ascendingPage1.Value.Items.Select(x => x.ComparisonId).ShouldBe([1, 1]);
        descendingPage1.Value.Items.Select(x => x.ComparisonId).ShouldBe([3, 3]);
        ascendingPage1
            .Value.NavigationIndexes.Select(x => (x.Label, x.Index))
            .ShouldBe([("A", 0), ("C", 1), ("B", 2), ("Z", 3)]);
        descendingPage1
            .Value.NavigationIndexes.Select(x => (x.Label, x.Index))
            .ShouldBe([("B", 0), ("Z", 1), ("A", 2), ("C", 3)]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldSortMusicAudioQualityBeforeComparisonStateAndPaging_WhenBothSortsAreRequested()
    {
        // Arrange
        var fixture = await ArrangeMusicAudioQualityFixtureAsync();
        ConfigureMusicAudioQualityComparison(fixture);
        const string sort = "audioQuality:desc,comparisonState:asc,Title:asc";

        // Act
        var page1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(CreateCommand(fixture.LibraryId, 1, sort));
        var page2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(CreateCommand(fixture.LibraryId, 2, sort));

        // Assert
        foreach (var result in new[] { page1, page2 })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.TotalCount.ShouldBe(4);
            result.Value.MediaCount.ShouldBe(4);
            result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("7", 0), ("3", 2)]);
            result.Value.Qualities.ShouldBeEmpty();
        }
        page1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[1], fixture.Ids[0]]);
        page2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Ids[3], fixture.Ids[2]]);
        page1
            .Value.Items.Select(x => x.ComparisonId)
            .ShouldBe([
                PlexMediaComparisonState.Owned.ToComparisonId(),
                PlexMediaComparisonState.Missing.ToComparisonId(),
            ]);
        page2
            .Value.Items.Select(x => x.ComparisonId)
            .ShouldBe([
                PlexMediaComparisonState.Owned.ToComparisonId(),
                PlexMediaComparisonState.Missing.ToComparisonId(),
            ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    private async Task<(int LibraryId, List<int> Ids)> ArrangeMusicArtistFixtureAsync()
    {
        await SetupDatabase(87502, cfg =>
        {
            cfg.PlexMusicLibraryCount = 1;
            cfg.MusicArtistCount = 4;
            cfg.MusicAlbumCount = 0;
        });

        var dbContext = IDbContext;
        var libraryId = await dbContext.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var artists = await dbContext.PlexMusicArtists.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var titleData = new[]
        {
            (Title: "Zulu", SortIndex: 4),
            (Title: "Alpha", SortIndex: 1),
            (Title: "Bravo", SortIndex: 2),
            (Title: "Charlie", SortIndex: 3),
        };
        for (var index = 0; index < artists.Count; index++)
        {
            var data = titleData[index];
            artists[index].Title = data.Title;
            artists[index].MediaSize = (index + 1) * 100L;
            dbContext.Entry(artists[index]).Property(nameof(BasePlexMedia.SearchTitle)).CurrentValue =
                data.Title.ToLowerInvariant();
            dbContext.Entry(artists[index]).Property(nameof(BasePlexMedia.SortIndex)).CurrentValue = data.SortIndex;
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        var ids = artists.Select(x => x.Id).ToList();
        dbContext.ClearChangeTracker();
        return (libraryId, ids);
    }

    private async Task<(int LibraryId, List<int> Ids)> ArrangeMusicAudioQualityFixtureAsync()
    {
        var fixture = await ArrangeMusicArtistFixtureAsync();
        var dbContext = IDbContext;
        var qualities = new[]
        {
            (ArtistId: fixture.Ids[0], Quality: AudioQuality.MP3_320KbpsPlus),
            (ArtistId: fixture.Ids[1], Quality: AudioQuality.MP3_320KbpsPlus),
            (ArtistId: fixture.Ids[2], Quality: AudioQuality.MP3_128Kbps),
            (ArtistId: fixture.Ids[3], Quality: AudioQuality.MP3_128Kbps),
        };
        dbContext.PlexMusicArtistMediaQualities.AddRange(
            qualities.Select(quality => new PlexMusicArtistMediaQuality
            {
                PlexLibraryId = fixture.LibraryId,
                PlexMusicArtistId = quality.ArtistId,
                AudioQuality = quality.Quality,
            })
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();
        return fixture;
    }

    private void ConfigureMusicAudioQualityComparison((int LibraryId, List<int> Ids) fixture)
    {
        var states = new Dictionary<int, PlexMediaComparisonState>
        {
            [fixture.Ids[0]] = PlexMediaComparisonState.Missing,
            [fixture.Ids[1]] = PlexMediaComparisonState.Owned,
            [fixture.Ids[2]] = PlexMediaComparisonState.Missing,
            [fixture.Ids[3]] = PlexMediaComparisonState.Owned,
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.MusicArtist
                        && command.PlexLibraryId == fixture.LibraryId
                        && command.Items.Count == fixture.Ids.Count
                    ),
                    CancellationToken
                )
            )
            .Callback<ICommand<Result>, CancellationToken>(
                (command, _) =>
                {
                    foreach (var item in ((ApplyComparisonStateCommand)command).Items)
                        item.SetComparisonState(states[item.Id]);
                }
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));
    }

    private GetMusicArtistMediaByTypeCommand CreateCommand(int libraryId, int page, string sort) =>
        new(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = page,
                    PageSize = 2,
                    Sort = sort,
                },
            }
        );
}
