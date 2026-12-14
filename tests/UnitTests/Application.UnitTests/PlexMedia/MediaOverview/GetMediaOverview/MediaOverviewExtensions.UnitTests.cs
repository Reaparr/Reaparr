using FlexQuery.NET;
using FlexQuery.NET.Models;
using FlexQuery.NET.Models.Paging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reaparr.Data;
using SortDirection = Reaparr.Domain.SortDirection;

namespace Reaparr.Application.UnitTests;

public class MediaOverviewExtensionsUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldDefaultToTitleAscending_WhenSortIsEmpty()
    {
        // Arrange
        var options = new QueryOptions();

        // Act
        var result = options.ResolveSort();

        result.ShouldNotBeNull();
        result.Value.ShouldBe(new Sort(SortType.Title, SortDirection.Asc));
    }

    [Test]
    [Arguments("sortIndex", SortType.Title)]
    [Arguments(" searchTitle ", SortType.Title)]
    [Arguments("title", SortType.Title)]
    public void ShouldResolveCanonicalAndInternalTitleNames_WhenOneSortIsRequested(string field, SortType expectedField)
    {
        // Arrange
        var options = new QueryOptions();
        options.Sort.Add(new SortNode { Field = field, Descending = true });

        // Act
        var result = options.ResolveSort();

        result.ShouldNotBeNull();
        result.Value.ShouldBe(new Sort(expectedField, SortDirection.Desc));
    }

    [Test]
    public void ShouldThrow_WhenSortFieldIsUnsupported()
    {
        // Arrange
        var options = new QueryOptions();
        options.Sort.Add(new SortNode { Field = "unsupported", Descending = false });

        // Act
        Action act = () => options.ResolveSort();

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>().ParamName.ShouldBe("value");
    }

    [Test]
    [Arguments("sortIndex:asc", SortType.Title, SortDirection.Asc)]
    [Arguments("addedAt:desc", SortType.AddedAt, SortDirection.Desc)]
    [Arguments("updatedAt:asc", SortType.UpdatedAt, SortDirection.Asc)]
    [Arguments("duration:desc", SortType.Duration, SortDirection.Desc)]
    [Arguments("mediaSize:asc", SortType.MediaSize, SortDirection.Asc)]
    public void ShouldResolveCanonicalWireSort_WhenParsedThroughSharedOptions(
        string value,
        SortType expectedField,
        SortDirection expectedDirection
    )
    {
        // Arrange
        var options = new FlexQueryParameters { Sort = value }.ToQueryOptions();

        // Act
        var result = options.ResolveSort();

        // Assert
        result.ShouldBe(new Sort(expectedField, expectedDirection));
    }

    [Test]
    public void ShouldReturnNull_WhenRecognizedSortTypeHasNoOverviewRank()
    {
        // Arrange
        var options = new QueryOptions();
        options.Sort.Add(new SortNode { Field = nameof(BasePlexMedia.ComparisonState), Descending = true });

        // Act
        var result = options.ResolveSort();

        // Assert
        result.ShouldBeNull();
    }

    [Test]
    public void ShouldReturnNull_WhenMultipleSortsAreRequested()
    {
        // Arrange
        var options = new QueryOptions();
        options.Sort.Add(new SortNode { Field = "sortIndex", Descending = false });
        options.Sort.Add(new SortNode { Field = "year", Descending = true });

        // Act
        var result = options.ResolveSort();

        // Assert
        result.ShouldBeNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSumOnlyScopedLibraryCounters_WhenCreatingFilteredTvPage(bool emptyScope)
    {
        // Arrange
        await SetupDatabase(84208, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 3;
            config.TvShowCount = 1;
        });
        var dbContext = IDbContext;
        var ids = await dbContext
            .PlexLibraries.Where(x => x.Type == PlexMediaType.TvShow)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        ids.Count.ShouldBe(3);
        await dbContext
            .PlexLibraries.Where(x => ids.Contains(x.Id))
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(y => y.MovieCount, 1)
                        .SetProperty(y => y.SeasonCount, 4)
                        .SetProperty(y => y.EpisodeCount, 8),
                CancellationToken
            );
        var reads = new List<string>();
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(dbContext.DatabaseName, SqliteOpenMode.Memory);
        options.LogTo(reads.Add, [RelationalEventId.CommandExecuted]);
        await using var reader = new ReaparrDbContext(
            options.Options,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            dbContext.DatabaseName
        );

        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.TvShow,
            PlexLibraryId = 0,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters { Page = 2, PageSize = 1 },
            ComparisonState = PlexMediaComparisonState.Owned,
        };
        var page = new List<PlexMediaSlimDTO>();
        if (!emptyScope)
        {
            var show = await dbContext.PlexTvShows.FirstAsync(x => x.PlexLibraryId == ids[0], CancellationToken);
            page.Add(show.ToSlimDTOMapper() with { ChildCount = 5, GrandChildCount = 11 });
        }

        // Act
        var result = await reader.CreatePageResultAsync(
            filter,
            new QueryOptions(),
            emptyScope ? [] : [ids[0], ids[1]],
            page,
            totalCount: emptyScope ? 0 : 9,
            mediaSize: 456,
            CancellationToken,
            matchingTvCounts: emptyScope ? (0, 0) : (7, 15)
        );

        // Assert
        result.TotalMovieCount.ShouldBe(emptyScope ? 0 : 2);
        result.TotalTvShowCount.ShouldBe(emptyScope ? 0 : 9);
        result.TotalSeasonCount.ShouldBe(emptyScope ? 0 : 8);
        result.TotalEpisodeCount.ShouldBe(emptyScope ? 0 : 16);
        result.SeasonCount.ShouldBe(emptyScope ? 0 : 7);
        result.EpisodeCount.ShouldBe(emptyScope ? 0 : 15);
        var statement = reads.ShouldHaveSingleItem();
        statement.ShouldContain("GROUP BY");
        statement.ShouldContain("SUM(");
    }
}
