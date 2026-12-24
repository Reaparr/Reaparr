namespace Reaparr.PublicAPI.UnitTests;

public class TorznabCategoryExtensionsUnitTests
{
    [Test]
    [Arguments(VideoQuality.SD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
    [Arguments(VideoQuality.FullHD, ReleaseSource.DVD, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
    [Arguments(VideoQuality.UHD_4K, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_UHD)]
    [Arguments(VideoQuality.UHD_8K, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_UHD)]
    [Arguments(VideoQuality.FullHD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_HD)]
    public void ShouldMapEpisodeResolutionToTvCategories(
        VideoQuality resolution,
        ReleaseSource source,
        params TorznabCategoryId[] expected
    )
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Episode,
            VideoResolution = resolution,
            Source = source,
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe(expected);
    }

    [Test]
    [Arguments(VideoQuality.DVD, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_SD)]
    [Arguments(VideoQuality.UHD_8K, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_UHD)]
    [Arguments(VideoQuality.FullHD, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_HD)]
    public void ShouldMapMovieResolutionToMovieCategories(
        VideoQuality resolution,
        ReleaseSource source,
        params TorznabCategoryId[] expected
    )
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Movie,
            VideoResolution = resolution,
            Source = source,
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe(expected);
    }

    [Test]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.Season)]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.PhotoImage)]
    public void ShouldReturnNoCategories_WhenMediaTypeIsNeitherMovieNorEpisode(PlexMediaType mediaType)
    {
        // Arrange
        var projection = CreateProjection() with { MediaType = mediaType };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBeEmpty();
    }

    private static TorznabFeedItemProjection CreateProjection() =>
        new()
        {
            MediaType = PlexMediaType.Movie,
            MediaId = 1,
            GenreOwnerId = 1,
            DataId = 2,
            PlexServerId = 3,
            PlexServerMachineIdentifier = "333f1d4d82d020fa33821f80578c574f155cf14a",
            PlexLibraryId = 4,
            PlexApiRatingKey = 5,
            PlexApiMediaId = 6,
            PlexApiPartId = 7,
            Title = "Movie.2026.1080p",
            AddedAt = new DateTime(2026, 9, 12, 9, 0, 0, DateTimeKind.Utc),
            Size = 1024,
            Quality = VideoQuality.FullHD,
            VideoResolution = VideoQuality.FullHD,
            Source = ReleaseSource.WebDl,
            VideoCodec = "h264",
            AudioCodec = "aac",
            SeasonNumber = 0,
            EpisodeNumber = 0,
            TvdbId = 0,
            TmdbId = 0,
            ImdbId = string.Empty,
            GenreTypes = [],
        };
}
