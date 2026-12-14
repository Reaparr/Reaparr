using FlexQuery.NET.Models;
using SortDirection = Reaparr.Domain.SortDirection;

namespace Reaparr.Application.UnitTests;

public class GetTvShowMediaOverviewCommandUnitTests : BaseCommandUnitTest<GetMediaOverviewTvShowCommand>
{
    [Test]
    public async Task ShouldReturnBoundedOrderedTvShowPage_WithNestedQualitiesAndMetadata()
    {
        // Arrange
        await SetupDatabase(84101, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 3;
        });
        var dbContext = IDbContext;
        var tvShows = await dbContext
            .PlexTvShows.Include(x => x.Qualities)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraryId = tvShows[0].PlexLibraryId;
        const int expectedYear = 2007;
        await dbContext
            .PlexTvShows.Where(x => x.Id == tvShows[1].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Year, expectedYear), CancellationToken);
        await dbContext.MediaOverviewTvShowSnapshots.AddRangeAsync(
            tvShows.Select((show, index) => CreateSnapshot(show.Id, tvShows.Count - index - 1, libraryId)),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = CreateFilter(libraryId, page: 2, pageSize: 1, sort: "year:desc");
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.QueryHash.ShouldBe(filter.QueryHash);
        result.Value.Page.ShouldBe(2);
        result.Value.PageSize.ShouldBe(1);
        result.Value.TotalCount.ShouldBe(3);
        result.Value.Items.Count.ShouldBe(1);
        result.Value.Items[0].Id.ShouldBe(tvShows[1].Id);
        result.Value.Items[0].Type.ShouldBe(PlexMediaType.TvShow);
        result.Value.Items[0].SortIndex.ShouldBe(2);
        result.Value.Items[0].GrandChildCount.ShouldBe(tvShows[1].GrandChildCount);
        result.Value.Items[0].Year.ShouldBe(expectedYear);
        result
            .Value.Items[0]
            .Qualities.Select(x => x.VideoQuality)
            .ShouldBe(tvShows[1].Qualities.OrderBy(x => x.VideoQuality).Select(x => x.VideoQuality));
        result.Value.Qualities.ShouldBe(
            result.Value.Items[0].Qualities.Select(x => x.VideoQuality.ToId()).Distinct().OrderBy(x => x)
        );
    }

    [Test]
    [Arguments(true, 1)]
    [Arguments(true, 2)]
    [Arguments(false, 2)]
    [Arguments(true, 3)]
    public async Task ShouldCountAllShowsWithMatchingSubtitlesOnEveryEpisodeBeforePaging_WhenSubtitleFilterIsSet(
        bool allLibraries,
        int page
    )
    {
        // Arrange
        await SetupDatabase(84591, config =>
        {
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 3;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var dbContext = IDbContext;
        var shows = await dbContext.PlexTvShows.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = shows[0].PlexLibraryId;
        var parts = await dbContext
            .PlexTvShowEpisodeData.OrderBy(x => x.PlexTvShowEpisode!.TvShowId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        parts.Count.ShouldBe(6);
        dbContext.MediaOverviewTvShowSnapshots.AddRange(
            shows.Select((show, i) => CreateSnapshot(show.Id, i, libraryId))
        );
        var dutch = new StreamLanguage { LanguageCode = "und", LanguageTag = "nl" };
        dbContext.StreamLanguages.Add(dutch);
        await dbContext.SaveChangesAsync(CancellationToken);
        foreach (var part in parts)
            dbContext.PlexTvShowEpisodeDataStreams.Add(
                new PlexTvShowEpisodeDataStream
                {
                    MediaDataId = part.Id,
                    PlexApiStreamId = 1,
                    StreamType = part == parts[0] ? StreamType.Audio : StreamType.Subtitle,
                    LanguageId = dutch.Id,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedIds = shows.Skip(page).Take(1).Select(x => x.Id).ToList();
        var expectedScopeLibraryId = allLibraries ? (int?)null : libraryId;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.TvShow
                        && command.PlexLibraryId == expectedScopeLibraryId
                        && command.Items.Select(item => item.Id).SequenceEqual(expectedIds)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var filter = CreateFilter(allLibraries ? 0 : libraryId, page, 1) with { SubtitleLanguage = "nl" };

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Items.Select(x => x.Id).ShouldBe(expectedIds);
        (result.Value.TotalCount, result.Value.EpisodeCount, result.Value.SeasonCount).ShouldBe((2, 4, 2));
        result.Value.MediaSize.ShouldBe(shows[1].MediaSize + shows[2].MediaSize);
        result
            .Value.NavigationIndexes.First()
            .Label.ShouldBe(MediaNavigationIndexBuilder.GetTitleLabel(shows[1].SearchTitle));
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldExcludeZeroEpisodeShowsAndSplitQualityLanguageFiles_WhenFilteringTvShowsByQualityAndLanguage()
    {
        // Arrange
        await SetupDatabase(84593, config =>
        {
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 3;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var dbContext = IDbContext;
        var shows = await dbContext.PlexTvShows.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        shows.Count.ShouldBe(3);
        var libraryId = shows[0].PlexLibraryId;
        dbContext.MediaOverviewTvShowSnapshots.AddRange(
            shows.Select((show, i) => CreateSnapshot(show.Id, i, libraryId))
        );

        // Show 0 has zero episodes and must never match universal episode quantification.
        await dbContext.PlexTvShowEpisodes.Where(x => x.TvShowId == shows[0].Id).ExecuteDeleteAsync(CancellationToken);

        var remainingParts = await dbContext
            .PlexTvShowEpisodeData.OrderBy(x => x.PlexTvShowEpisode!.TvShowId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        remainingParts.Count.ShouldBe(4);
        await dbContext.PlexTvShowEpisodeData.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.VideoQuality, VideoQuality.FullHD),
            CancellationToken
        );

        // Show 1 episode 2 splits FullHD (Japanese) and HD (English) across separate files.
        var splitEpisodePart = remainingParts[1];
        var splitAlternate = FakeData.GetPlexTvShowEpisodeMediaData(new Seed(84594)).Generate();
        splitAlternate.PlexTvShowEpisodeId = splitEpisodePart.PlexTvShowEpisodeId;
        splitAlternate.PlexServerId = splitEpisodePart.PlexServerId;
        splitAlternate.PlexLibraryId = libraryId;
        dbContext.PlexTvShowEpisodeData.Add(splitAlternate);

        var engCode = new StreamLanguage { LanguageCode = "eng", LanguageTag = "en" };
        var engTagFallback = new StreamLanguage { LanguageCode = "und", LanguageTag = "en" };
        var japanese = new StreamLanguage { LanguageCode = "jpn", LanguageTag = "ja" };
        dbContext.StreamLanguages.AddRange(engCode, engTagFallback, japanese);
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext
            .PlexTvShowEpisodeData.Where(x => x.Id == splitAlternate.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.VideoQuality, VideoQuality.HD), CancellationToken);

        dbContext.PlexTvShowEpisodeDataStreams.AddRange(
            // Show 1: episode 1 matches FullHD+English, episode 2 has FullHD+Japanese and HD+English.
            new PlexTvShowEpisodeDataStream
            {
                MediaDataId = remainingParts[0].Id,
                PlexApiStreamId = 1,
                StreamType = StreamType.Audio,
                LanguageId = engCode.Id,
            },
            new PlexTvShowEpisodeDataStream
            {
                MediaDataId = splitEpisodePart.Id,
                PlexApiStreamId = 1,
                StreamType = StreamType.Audio,
                LanguageId = japanese.Id,
            },
            new PlexTvShowEpisodeDataStream
            {
                MediaDataId = splitAlternate.Id,
                PlexApiStreamId = 1,
                StreamType = StreamType.Audio,
                LanguageId = engCode.Id,
            },
            // Show 2: every episode has a single FullHD file with English (via code and tag fallback).
            new PlexTvShowEpisodeDataStream
            {
                MediaDataId = remainingParts[2].Id,
                PlexApiStreamId = 1,
                StreamType = StreamType.Audio,
                LanguageId = engCode.Id,
            },
            new PlexTvShowEpisodeDataStream
            {
                MediaDataId = remainingParts[3].Id,
                PlexApiStreamId = 1,
                StreamType = StreamType.Audio,
                LanguageId = engTagFallback.Id,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.TvShow
                        && command.PlexLibraryId == libraryId
                        && command.Items.Count == 1
                        && command.Items[0].Id == shows[2].Id
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var filter = CreateFilter(libraryId, page: 1, pageSize: 10) with
        {
            AudioLanguage = "eng",
            StreamQuality = VideoQuality.FullHD,
        };

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([shows[2].Id]);
        result.Value.SeasonCount.ShouldBe(shows[2].ChildCount);
        result.Value.EpisodeCount.ShouldBe(shows[2].GrandChildCount);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldBuildNavigationIndexesFromFullOrderedSnapshot_WhenFirstPageIsBounded()
    {
        // Arrange
        await SetupDatabase(84103, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 3;
        });
        var dbContext = IDbContext;
        var tvShows = await dbContext.PlexTvShows.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = tvShows[0].PlexLibraryId;
        await dbContext
            .PlexTvShows.Where(x => x.Id == tvShows[0].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "andor"), CancellationToken);
        await dbContext
            .PlexTvShows.Where(x => x.Id == tvShows[1].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "breaking bad"), CancellationToken);
        await dbContext
            .PlexTvShows.Where(x => x.Id == tvShows[2].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "arcane"), CancellationToken);
        await dbContext.MediaOverviewTvShowSnapshots.AddRangeAsync(
            tvShows.Select((show, index) => CreateSnapshot(show.Id, index, libraryId)),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = CreateFilter(libraryId, pageSize: 1, sort: "sortIndex:asc");
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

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
        await SetupDatabase(84105, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 3;
        });
        var dbContext = IDbContext;
        var tvShows = await dbContext.PlexTvShows.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = tvShows[0].PlexLibraryId;
        await dbContext.MediaOverviewTvShowSnapshots.AddRangeAsync(
            tvShows.Select((show, index) => CreateSnapshot(show.Id, index, libraryId)),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = CreateFilter(libraryId, page: 2, pageSize: 1, sort: "sortIndex:asc");
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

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
        await SetupDatabase(84104, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 3;
        });
        var dbContext = IDbContext;
        var tvShows = await dbContext.PlexTvShows.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var libraryId = tvShows[0].PlexLibraryId;
        await dbContext.MediaOverviewTvShowSnapshots.AddRangeAsync(
            tvShows.Select(
                (show, index) =>
                {
                    var snapshot = CreateSnapshot(show.Id, index, libraryId);
                    snapshot.QualityRank = tvShows.Count - index - 1;
                    return snapshot;
                }
            ),
            CancellationToken
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = CreateFilter(libraryId, pageSize: 1, sort: sort);
        Mock.SetupCommand<Result>(command => command is ApplyComparisonStateCommand)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var direction = sort.EndsWith(":desc", StringComparison.Ordinal) ? SortDirection.Desc : SortDirection.Asc;
        var qualitySort = sort.StartsWith("videoQuality:", StringComparison.Ordinal);
        int expectedFirstId;
        if (qualitySort)
            expectedFirstId = direction == SortDirection.Desc ? tvShows[0].Id : tvShows[^1].Id;
        else
            expectedFirstId = direction == SortDirection.Desc ? tvShows[^1].Id : tvShows[0].Id;
        result.Value.Items.Select(x => x.Id).ShouldBe([expectedFirstId]);
        result.Value.NavigationIndexes.ShouldNotBeEmpty();
        result.Value.NavigationIndexes[0].Index.ShouldBe(0);
        result.Value.NavigationIndexes.ShouldAllBe(x => x.Index >= 0 && x.Index < result.Value.TotalCount);
    }

    [Test]
    public async Task ShouldFallbackOnce_WhenSnapshotIsMissing()
    {
        // Arrange
        await SetupDatabase(84102, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
        });
        var libraryId = await IDbContext.PlexTvShows.Select(x => x.PlexLibraryId).SingleAsync(CancellationToken);
        var filter = CreateFilter(libraryId);
        var expected = new PagedMediaQueryResult
        {
            QueryHash = filter.QueryHash,
            Page = 1,
            PageSize = 25,
            TotalCount = 1,
        };
        Mock.SetupCommand<Result<PagedMediaQueryResult>>(command =>
                command is GetTvShowMediaByTypeCommand && ((GetTvShowMediaByTypeCommand)command).Filter == filter
            )
            .ReturnsAsync(Result.Ok(expected))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBeSameAs(expected);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldFallbackOnce_WhenComparisonFilterRequested()
    {
        // Arrange
        var filter = CreateFilter(0) with { ComparisonState = PlexMediaComparisonState.Missing };
        var expected = new PagedMediaQueryResult
        {
            QueryHash = filter.QueryHash,
            Page = 1,
            PageSize = 25,
        };
        Mock.SetupCommand<Result<PagedMediaQueryResult>>(command =>
                command is GetTvShowMediaByTypeCommand && ((GetTvShowMediaByTypeCommand)command).Filter == filter
            )
            .ReturnsAsync(Result.Ok(expected))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMediaOverviewTvShowCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeSameAs(expected);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IReaparrDbContextFactory>().Verify(x => x.CreateAsync(), Times.Never());
    }

    [Test]
    public async Task ShouldRejectMovieFilter_WithoutDatabaseAccess()
    {
        // Arrange
        var command = new GetMediaOverviewTvShowCommand(CreateFilter(0) with { MediaType = PlexMediaType.Movie });

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBeGreaterThan(0);
        Mock.Mock<IReaparrDbContextFactory>().Verify(x => x.CreateAsync(), Times.Never());
    }

    private static MediaQueryFilter CreateFilter(int libraryId, int page = 1, int pageSize = 25, string? sort = null) =>
        new()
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
        };

    private static MediaOverviewTvShowSnapshot CreateSnapshot(int tvShowId, int rank, int libraryId) =>
        new()
        {
            PlexTvShowId = tvShowId,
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
