using FlexQuery.NET.Models;
using Reaparr.Application.Contracts;

namespace Reaparr.Data.UnitTests;

public class GetMovieMediaByTypeCommandQualityFiltersUnitTests : BaseCommandUnitTest<GetMovieMediaByTypeCommand>
{
    [Test]
    public async Task ShouldMatchRegionalAudioAndSubtitleOnlyByRecognizedLanguageTag_WhenLanguageCodeIsPresent()
    {
        // Arrange
        await SetupDatabase(70590, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });
        var dbContext = IDbContext;
        var movies = await dbContext.PlexMovieData.OrderBy(x => x.PlexMovieId).ToListAsync(CancellationToken);
        movies.Count.ShouldBe(3);
        var regionalLanguage = new StreamLanguage { LanguageCode = "por", LanguageTag = "pt-br" };
        var baseLanguage = new StreamLanguage { LanguageCode = "por", LanguageTag = "pt" };
        var tagOnlyLanguage = new StreamLanguage { LanguageCode = "", LanguageTag = "pt-br" };
        var regionalSpanish = new StreamLanguage { LanguageCode = "spa", LanguageTag = "es-419" };
        var baseSpanish = new StreamLanguage { LanguageCode = "spa", LanguageTag = "es" };
        var tagOnlySpanish = new StreamLanguage { LanguageCode = "", LanguageTag = "es-419" };
        dbContext.StreamLanguages.AddRange(
            regionalLanguage,
            baseLanguage,
            tagOnlyLanguage,
            regionalSpanish,
            baseSpanish,
            tagOnlySpanish
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.PlexMovieDataStreams.AddRange(
            new PlexMovieDataStream
            {
                MediaDataId = movies[0].Id,
                PlexApiStreamId = 1,
                LanguageId = regionalLanguage.Id,
                StreamType = StreamType.Audio,
            },
            new PlexMovieDataStream
            {
                MediaDataId = movies[0].Id,
                PlexApiStreamId = 4,
                LanguageId = regionalSpanish.Id,
                StreamType = StreamType.Subtitle,
            },
            new PlexMovieDataStream
            {
                MediaDataId = movies[1].Id,
                PlexApiStreamId = 2,
                LanguageId = tagOnlyLanguage.Id,
                StreamType = StreamType.Audio,
            },
            new PlexMovieDataStream
            {
                MediaDataId = movies[1].Id,
                PlexApiStreamId = 5,
                LanguageId = tagOnlySpanish.Id,
                StreamType = StreamType.Subtitle,
            },
            new PlexMovieDataStream
            {
                MediaDataId = movies[2].Id,
                PlexApiStreamId = 3,
                LanguageId = baseLanguage.Id,
                StreamType = StreamType.Audio,
            },
            new PlexMovieDataStream
            {
                MediaDataId = movies[2].Id,
                PlexApiStreamId = 6,
                LanguageId = baseSpanish.Id,
                StreamType = StreamType.Subtitle,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = movies[0].PlexLibraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            AudioLanguage = "pt-br",
            SubtitleLanguage = "es-419",
            Parameters = new FlexQueryParameters(),
        };

        // Act
        var matchingMovies = await dbContext
            .PlexMovies.WhereStreamLanguagesMatch(dbContext, filter)
            .OrderBy(movie => movie.Id)
            .Select(movie => movie.Id)
            .ToListAsync(CancellationToken);
        var baseLanguageMovies = await dbContext
            .PlexMovies.WhereStreamLanguagesMatch(
                dbContext,
                filter with
                {
                    AudioLanguage = "por",
                    SubtitleLanguage = null,
                }
            )
            .OrderBy(movie => movie.Id)
            .Select(movie => movie.Id)
            .ToListAsync(CancellationToken);

        // Assert
        matchingMovies.ShouldBe([movies[0].PlexMovieId, movies[1].PlexMovieId]);
        baseLanguageMovies.ShouldBe([movies[2].PlexMovieId]);
    }

    [Test]
    public async Task ShouldExcludeMoviesWithoutKnownSubtitles_WhenQueryingWithoutSnapshots()
    {
        // Arrange
        await SetupDatabase(70589, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
        });
        var dbContext = IDbContext;
        var parts = await dbContext.PlexMovieData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        parts.Count.ShouldBe(2);
        var dutch = new StreamLanguage { LanguageCode = "nld", LanguageTag = "nl" };
        dbContext.StreamLanguages.Add(dutch);
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.PlexMovieDataStreams.Add(
            new PlexMovieDataStream
            {
                MediaDataId = parts[0].Id,
                PlexApiStreamId = 1,
                LanguageId = dutch.Id,
                StreamType = StreamType.Audio,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new GetMovieMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.Movie,
                PlexLibraryId = parts[0].PlexLibraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                SubtitleLanguage = "nld",
                Parameters = new FlexQueryParameters { Page = 1, PageSize = 10 },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(0);
        result.Value.Items.ShouldBeEmpty();
        result.Value.NavigationIndexes.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldSelectOnlyMatchingVideoQuality_WhenFilteringTheRootQualityCollection()
    {
        await SetupDatabase(70351, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
        });
        var dbContext = IDbContext;
        var roots = await dbContext
            .PlexMovies.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        var selectedId = roots[0].Id;
        var libraryId = roots[0].PlexLibraryId;
        await dbContext.PlexMovieData.ExecuteUpdateAsync(
            update =>
                update.SetProperty(
                    x => x.VideoQuality,
                    x => x.PlexMovieId == selectedId ? VideoQuality.FullHD : VideoQuality.HD
                ),
            CancellationToken
        );
        var command = new GetMovieMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.Movie,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 1,
                    PageSize = 10,
                    Filter = "MediaDataList:any:VideoQuality:eq:FullHD",
                },
            }
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(state =>
                        state.MediaType == PlexMediaType.Movie
                        && state.PlexLibraryId == libraryId
                        && state.Items.Count == 1
                        && state.Items[0].Id == selectedId
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([selectedId]);
        result.Value.Qualities.ShouldBe([7]);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}

public class GetTvShowMediaByTypeCommandQualityFiltersUnitTests : BaseCommandUnitTest<GetTvShowMediaByTypeCommand>
{
    [Test]
    public async Task ShouldSelectOnlyMatchingVideoQuality_WhenFilteringTheRootQualityCollection()
    {
        await SetupDatabase(70351, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 2;
        });
        var dbContext = IDbContext;
        var roots = await dbContext
            .PlexTvShows.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        var selectedId = roots[0].Id;
        var libraryId = roots[0].PlexLibraryId;
        await dbContext.PlexTvShowMediaQualities.ExecuteDeleteAsync(CancellationToken);
        dbContext.PlexTvShowMediaQualities.AddRange(
            new PlexTvShowMediaQuality
            {
                PlexTvShowId = selectedId,
                PlexLibraryId = libraryId,
                VideoQuality = VideoQuality.FullHD,
            },
            new PlexTvShowMediaQuality
            {
                PlexTvShowId = roots[1].Id,
                PlexLibraryId = libraryId,
                VideoQuality = VideoQuality.HD,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new GetTvShowMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.TvShow,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 1,
                    PageSize = 10,
                    Filter = "Qualities:any:VideoQuality:eq:FullHD",
                },
            }
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(state =>
                        state.MediaType == PlexMediaType.TvShow
                        && state.PlexLibraryId == libraryId
                        && state.Items.Count == 1
                        && state.Items[0].Id == selectedId
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([selectedId]);
        result.Value.Qualities.ShouldBe([7]);
        Mock.Mock<ICommandExecutor>().Verify();
    }
}

public class GetOtherVideoMediaByTypeCommandQualityFiltersUnitTests
    : BaseCommandUnitTest<GetOtherVideoMediaByTypeCommand>
{
    [Test]
    public async Task ShouldSelectOnlyMatchingVideoQuality_WhenFilteringTheRootQualityCollection()
    {
        await SetupDatabase(70351, config =>
        {
            config.PlexServerCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        var dbContext = IDbContext;
        var roots = await dbContext
            .PlexOtherVideos.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        var selectedId = roots[0].Id;
        var libraryId = roots[0].PlexLibraryId;
        await dbContext.PlexOtherVideoData.ExecuteUpdateAsync(
            update =>
                update.SetProperty(
                    x => x.VideoQuality,
                    x => x.PlexOtherVideoId == selectedId ? VideoQuality.FullHD : VideoQuality.HD
                ),
            CancellationToken
        );
        var command = new GetOtherVideoMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.OtherVideos,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 1,
                    PageSize = 10,
                    Filter = "MediaDataList:any:VideoQuality:eq:FullHD",
                },
            }
        );

        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([selectedId]);
        result.Value.Qualities.ShouldBe([7]);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
