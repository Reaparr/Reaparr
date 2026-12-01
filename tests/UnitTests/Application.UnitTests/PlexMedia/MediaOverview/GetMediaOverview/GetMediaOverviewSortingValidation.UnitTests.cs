using FlexQuery.NET.Models;

namespace Reaparr.Application.UnitTests;

public class GetMediaOverviewSortingValidationUnitTests
{
    /// <summary>
    /// Ensures direct overview commands reject audio ordering for families that do not expose audio-sort capability.
    /// </summary>
    /// <remarks>
    /// Direct command callers must receive a validation failure rather than silently using a snapshot's title rank.
    /// Checking the precise invalid property distinguishes sort rejection from unrelated media-family validation.
    /// </remarks>
    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.OtherVideos)]
    public void ShouldRejectAudioQuality_WhenValidatingANonMusicOverviewCommand(PlexMediaType mediaType)
    {
        // Arrange
        var filter = new MediaQueryFilter
        {
            MediaType = mediaType,
            PlexLibraryId = 1,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters { Sort = "audioQuality:desc" },
        };

        // Act
        var result = mediaType switch
        {
            PlexMediaType.Movie => new GetMediaOverviewMovieCommandValidator().Validate(
                new GetMediaOverviewMovieCommand(filter)
            ),
            PlexMediaType.TvShow => new GetMediaOverviewTvShowCommandValidator().Validate(
                new GetMediaOverviewTvShowCommand(filter)
            ),
            PlexMediaType.PhotoAlbum => new GetMediaOverviewPhotoCommandValidator().Validate(
                new GetMediaOverviewPhotoCommand(filter)
            ),
            PlexMediaType.OtherVideos => new GetMediaOverviewOtherVideoCommandValidator().Validate(
                new GetMediaOverviewOtherVideoCommand(filter)
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(mediaType), mediaType, null),
        };

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.Select(error => error.PropertyName).ShouldBe(["Filter.Parameters.Sort"]);
    }

    [Test]
    [Arguments(21_474_837, true)]
    [Arguments(21_474_838, false)]
    public void ShouldValidatePageOffsetAtEveryOverviewEntryPoint(int page, bool valid)
    {
        // Arrange
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = 1,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            Parameters = new FlexQueryParameters { Page = page },
        };

        // Act
        var results = new[]
        {
            new GetMediaOverviewCommandValidator().Validate(new GetMediaOverviewCommand(filter)),
            new GetMediaOverviewMovieCommandValidator().Validate(new GetMediaOverviewMovieCommand(filter)),
            new GetMediaOverviewTvShowCommandValidator().Validate(
                new GetMediaOverviewTvShowCommand(filter with { MediaType = PlexMediaType.TvShow })
            ),
            new GetMediaOverviewMusicCommandValidator().Validate(
                new GetMediaOverviewMusicCommand(filter with { MediaType = PlexMediaType.MusicArtist })
            ),
            new GetMediaOverviewPhotoCommandValidator().Validate(
                new GetMediaOverviewPhotoCommand(filter with { MediaType = PlexMediaType.PhotoAlbum })
            ),
            new GetMediaOverviewOtherVideoCommandValidator().Validate(
                new GetMediaOverviewOtherVideoCommand(filter with { MediaType = PlexMediaType.OtherVideos })
            ),
        };

        // Assert
        foreach (var result in results)
        {
            result.IsValid.ShouldBe(valid);
            result.Errors.Select(x => x.PropertyName).ShouldBe(valid ? [] : ["Filter.Parameters.Page"]);
        }
    }
}
