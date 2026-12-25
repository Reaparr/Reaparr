using FlexQuery.NET.Models;
using Reaparr.Application.Contracts;

namespace Reaparr.Data.UnitTests;

public class GetOtherVideoMediaByTypeCommandUnitTests : BaseCommandUnitTest<GetOtherVideoMediaByTypeCommand>
{
    [Test]
    [Arguments(PlexMediaComparisonState.Missing)]
    [Arguments(PlexMediaComparisonState.PartialAndHigherQuality)]
    public void ShouldRejectComparisonFilterOnce_WhenBrowsingOtherVideos(PlexMediaComparisonState state)
    {
        // Arrange
        var command = new GetOtherVideoMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.OtherVideos,
                PlexLibraryId = 1,
                ComparisonState = state,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters(),
            }
        );

        // Act
        var result = new GetOtherVideoMediaByTypeCommandValidator().Validate(command);

        // Assert
        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Filter.ComparisonState");
    }

    [Test]
    [Arguments(false, "Actors")]
    [Arguments(true, "Actors")]
    [Arguments(false, "Countries")]
    [Arguments(true, "Countries")]
    [Arguments(false, "Genres")]
    [Arguments(true, "Genres")]
    public async Task ShouldReturnExactScopedOtherVideoPage_WhenFilteringAndSortingCanonicalMedia(
        bool sortByQuality,
        string metadataField
    )
    {
        // Arrange
        await SetupDatabase(73101, cfg =>
        {
            cfg.PlexServerCount = 1;
            cfg.PlexOtherVideoLibraryCount = 2;
            cfg.OtherVideoCount = 6;
        });

        var dbContext = IDbContext;
        var libraryIds = await dbContext
            .PlexLibraries.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        libraryIds.Count.ShouldBe(2);
        var targetLibraryId = libraryIds[0];
        var controlLibraryId = libraryIds[1];
        var videos = await dbContext.PlexOtherVideos.AsTracking().ToListAsync(CancellationToken);
        var targetVideos = videos.Where(x => x.PlexLibraryId == targetLibraryId).OrderBy(x => x.Id).ToList();
        var controlVideos = videos.Where(x => x.PlexLibraryId == controlLibraryId).OrderBy(x => x.Id).ToList();
        targetVideos.Count.ShouldBe(6);
        controlVideos.Count.ShouldBe(6);
        var metadataSeed = new Seed(73102);
        var actor = FakeData.GetPlexActors(metadataSeed).Generate();
        var country = FakeData.GetPlexCountries(metadataSeed).Generate();
        var genre = FakeData.GetPlexGenresVideo(metadataSeed).Generate();
        dbContext.PlexActors.Add(actor);
        dbContext.PlexCountries.Add(country);
        dbContext.PlexGenresVideo.Add(genre);
        int[] years = [1999, 2000, 2000, 2001, 2001, 2002];
        foreach (var libraryVideos in new[] { targetVideos, controlVideos })
        {
            for (var i = 0; i < libraryVideos.Count; i++)
            {
                var video = libraryVideos[i];
                video.Year = years[i];
                video.Duration = (i + 1) * 100;
                video.MediaSize = (i + 1) * 100L;
                video.Title = $"{video.PlexLibraryId}-root-{i}";
                video.HasThumb = i % 2 == 0;
                video.VideoQuality = VideoQuality.FullHD;
                if (i > 0)
                {
                    video.Actors.Add(actor);
                    video.Countries.Add(country);
                    video.Genres.Add(genre);
                }
            }
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();

        var expectedVideos = new[] { targetVideos[4], targetVideos[3] };
        var qualityRows = await dbContext
            .PlexOtherVideoData.Where(x =>
                x.PlexLibraryId == targetLibraryId
                && (x.PlexOtherVideoId == expectedVideos[0].Id || x.PlexOtherVideoId == expectedVideos[1].Id)
            )
            .OrderBy(x => x.PlexOtherVideoId)
            .ThenBy(x => x.Id)
            .Select(x => new
            {
                x.PlexOtherVideoId,
                x.Id,
                Quality = x.VideoQuality,
                x.Type,
            })
            .ToListAsync(CancellationToken);
        qualityRows.Count.ShouldBe(2);
        var metadataId = metadataField switch
        {
            "Actors" => actor.Id,
            "Countries" => country.Id,
            _ => genre.Id,
        };

        var command = new GetOtherVideoMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.OtherVideos,
                PlexLibraryId = targetLibraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 2,
                    PageSize = 2,
                    Filter = $"{metadataField}:any:Id:eq:{metadataId}",
                    Sort = sortByQuality ? "videoQuality:desc,Year:asc,Duration:desc" : "Year:asc,Duration:desc",
                },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var response = result.Value;
        response.QueryHash.ShouldBe(command.Filter.QueryHash);
        response.Page.ShouldBe(2);
        response.PageSize.ShouldBe(2);
        response.TotalCount.ShouldBe(5);
        response.MediaCount.ShouldBe(5);
        response.MediaSize.ShouldBe(2000);
        response.TotalMediaSize.ShouldBe(2000);
        response.MovieCount.ShouldBe(0);
        response.TvShowCount.ShouldBe(0);
        response.SeasonCount.ShouldBe(0);
        response.EpisodeCount.ShouldBe(0);
        response.TotalMovieCount.ShouldBe(0);
        response.TotalTvShowCount.ShouldBe(0);
        response.TotalSeasonCount.ShouldBe(0);
        response.TotalEpisodeCount.ShouldBe(0);
        response.Items.Select(x => x.Id).ShouldBe(expectedVideos.Select(x => x.Id));
        response.Items.Select(x => x.SortIndex).ShouldBe([3, 4]);
        response
            .Items.Select(x => new
            {
                x.Id,
                x.Title,
                x.Year,
                x.Duration,
                x.MediaSize,
                x.PlexApiRatingKey,
                x.PlexApiMetaDataKey,
                x.AddedAt,
                x.UpdatedAt,
                x.PlexLibraryId,
                x.PlexServerId,
                x.Type,
                x.HasThumb,
            })
            .ShouldBe(
                expectedVideos.Select(x => new
                {
                    x.Id,
                    x.Title,
                    x.Year,
                    x.Duration,
                    x.MediaSize,
                    x.PlexApiRatingKey,
                    x.PlexApiMetaDataKey,
                    x.AddedAt,
                    x.UpdatedAt,
                    x.PlexLibraryId,
                    x.PlexServerId,
                    Type = PlexMediaType.OtherVideos,
                    x.HasThumb,
                })
            );
        response.Items.Select(x => x.ChildCount).ShouldBe([0, 0]);
        response.Items.Select(x => x.GrandChildCount).ShouldBe([0, 0]);
        response.Items.Select(x => x.ComparisonId).ShouldBe([0, 0]);
        if (sortByQuality)
        {
            response
                .NavigationIndexes.Select(x => new { x.Label, x.Index })
                .ShouldBe([new { Label = "1080", Index = 0 }]);
        }
        else
        {
            response
                .NavigationIndexes.Select(x => new { x.Label, x.Index })
                .ShouldBe([
                    new { Label = "2000", Index = 0 },
                    new { Label = "2001", Index = 2 },
                    new { Label = "2002", Index = 4 },
                ]);
        }
        response
            .Items.SelectMany(x => x.Qualities)
            .OrderBy(x => x.MediaId)
            .ThenBy(x => x.DataId)
            .Select(x => new
            {
                x.MediaId,
                x.DataId,
                Quality = x.VideoQuality,
                x.MediaDataType,
            })
            .ShouldBe(
                qualityRows.Select(x => new
                {
                    MediaId = x.PlexOtherVideoId,
                    DataId = x.Id,
                    x.Quality,
                    MediaDataType = x.Type,
                })
            );
        response.Qualities.ShouldBe(new[] { VideoQuality.FullHD.ToId() });
        response.Roles.ShouldBe([actor.Id]);
        response.Countries.ShouldBe([country.Id]);
        response.Genres.ShouldBe([genre.Id]);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldReturnEmpty_WhenRequestedPageIsBeyondAvailableRange()
    {
        // Arrange
        await SetupDatabase(73103, cfg =>
        {
            cfg.PlexServerCount = 1;
            cfg.PlexOtherVideoLibraryCount = 1;
            cfg.OtherVideoCount = 3;
        });
        var db = IDbContext;
        var ids = await db.PlexOtherVideos.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        ids.Count.ShouldBe(3);
        string[] titles = ["Zulu", "The Alpha", "Alpine"];
        for (var index = 0; index < ids.Count; index++)
        {
            var id = ids[index];
            var title = titles[index];
            var size = (index + 1) * 100L;
            await db
                .PlexOtherVideos.Where(x => x.Id == id)
                .ExecuteUpdateAsync(
                    update =>
                        update
                            .SetProperty(x => x.Title, title)
                            .SetProperty(x => x.SearchTitle, title.ToSearchTitle())
                            .SetProperty(x => x.MediaSize, size),
                    CancellationToken
                );
        }

        var command = new GetOtherVideoMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.OtherVideos,
                PlexLibraryId = 0,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters { Page = 2, PageSize = 3 },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var response = result.Value;
        response.Items.ShouldBeEmpty();
        (response.Page, response.PageSize, response.TotalCount, response.MediaCount).ShouldBe((2, 3, 3, 3));
        (response.MediaSize, response.TotalMediaSize).ShouldBe((600L, 600L));
        response.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("A", 0), ("Z", 2)]);
        response.Roles.ShouldBeEmpty();
        response.Countries.ShouldBeEmpty();
        response.Genres.ShouldBeEmpty();
        response.Qualities.ShouldBeEmpty();
        response.MovieCount.ShouldBe(0);
        response.TvShowCount.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
