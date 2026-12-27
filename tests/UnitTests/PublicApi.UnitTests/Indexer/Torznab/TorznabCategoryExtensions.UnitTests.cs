namespace Reaparr.PublicAPI.UnitTests;

public class TorznabCategoryExtensionsUnitTests
{
    [Test]
    [Arguments(VideoQuality.Unknown, ReleaseSource.None, TorznabCategoryId.TV)]
    [Arguments(VideoQuality.None, ReleaseSource.None, TorznabCategoryId.TV)]
    [Arguments(VideoQuality.QHD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_HD)]
    [Arguments(VideoQuality.SubSD_144p, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
    [Arguments(VideoQuality.SubSD_CIF, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
    [Arguments(VideoQuality.nHD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
    [Arguments(VideoQuality.HD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_HD)]
    [Arguments(VideoQuality.SD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
    [Arguments(VideoQuality.DVD, ReleaseSource.None, TorznabCategoryId.TV, TorznabCategoryId.TV_SD)]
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
    [Arguments(VideoQuality.Unknown, ReleaseSource.WebDl, TorznabCategoryId.Movies, TorznabCategoryId.Movies_WEBDL)]
    [Arguments(VideoQuality.None, ReleaseSource.None, TorznabCategoryId.Movies)]
    [Arguments(VideoQuality.QHD, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_HD)]
    [Arguments(VideoQuality.SubSD_144p, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_SD)]
    [Arguments(VideoQuality.SubSD_CIF, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_SD)]
    [Arguments(VideoQuality.nHD, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_SD)]
    [Arguments(VideoQuality.HD, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_HD)]
    [Arguments(VideoQuality.DVD, ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_SD)]
    [Arguments(VideoQuality.UHD_4K, ReleaseSource.DVD, TorznabCategoryId.Movies, TorznabCategoryId.Movies_SD)]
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

    [Test]
    [Arguments(
        ReleaseSource.BluRay,
        TorznabCategoryId.Movies,
        TorznabCategoryId.Movies_HD,
        TorznabCategoryId.Movies_BluRay
    )]
    [Arguments(
        ReleaseSource.BluRayRemux,
        TorznabCategoryId.Movies,
        TorznabCategoryId.Movies_HD,
        TorznabCategoryId.Movies_BluRay
    )]
    [Arguments(
        ReleaseSource.WebDl,
        TorznabCategoryId.Movies,
        TorznabCategoryId.Movies_HD,
        TorznabCategoryId.Movies_WEBDL
    )]
    [Arguments(
        ReleaseSource.WebRip,
        TorznabCategoryId.Movies,
        TorznabCategoryId.Movies_HD,
        TorznabCategoryId.Movies_WEBDL
    )]
    [Arguments(ReleaseSource.HDTV, TorznabCategoryId.Movies, TorznabCategoryId.Movies_HD)]
    [Arguments(ReleaseSource.None, TorznabCategoryId.Movies, TorznabCategoryId.Movies_HD)]
    public void ShouldMapMovieSourceToSourceCategory(ReleaseSource source, params TorznabCategoryId[] expected)
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Movie,
            VideoResolution = VideoQuality.FullHD,
            Source = source,
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe(expected);
    }

    [Test]
    public void ShouldAppendForeignCategory_WhenMovieHasForeignGenre()
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Movie,
            Source = ReleaseSource.None,
            GenreTypes = [PlexGenreType.Foreign],
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe([TorznabCategoryId.Movies, TorznabCategoryId.Movies_HD, TorznabCategoryId.Movies_Foreign]);
    }

    [Test]
    [Arguments(PlexGenreType.Foreign, TorznabCategoryId.TV_Foreign)]
    [Arguments(PlexGenreType.Sport, TorznabCategoryId.TV_Sport)]
    [Arguments(PlexGenreType.Anime, TorznabCategoryId.TV_Anime)]
    [Arguments(PlexGenreType.Documentary, TorznabCategoryId.TV_Documentary)]
    public void ShouldAppendGenreCategory_WhenEpisodeHasSpecialGenre(
        PlexGenreType genre,
        TorznabCategoryId expectedGenre
    )
    {
        // Arrange
        var projection = CreateProjection() with { MediaType = PlexMediaType.Episode, GenreTypes = [genre] };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe([TorznabCategoryId.TV, TorznabCategoryId.TV_HD, expectedGenre]);
    }

    [Test]
    public void ShouldKeepEpisodeGenres_WhenResolutionIsUnknown()
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Episode,
            VideoResolution = VideoQuality.Unknown,
            Source = ReleaseSource.None,
            GenreTypes = [PlexGenreType.Anime, PlexGenreType.Documentary],
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe([TorznabCategoryId.TV, TorznabCategoryId.TV_Anime, TorznabCategoryId.TV_Documentary]);
    }

    [Test]
    public void ShouldAppendAllMatchingCategories_WhenMovieHasMultipleModifiers()
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Movie,
            VideoResolution = VideoQuality.UHD_4K,
            Source = ReleaseSource.BluRayRemux,
            GenreTypes = [PlexGenreType.Foreign],
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe([
            TorznabCategoryId.Movies,
            TorznabCategoryId.Movies_UHD,
            TorznabCategoryId.Movies_Foreign,
            TorznabCategoryId.Movies_BluRay,
        ]);
    }

    [Test]
    public void ShouldAppendAllGenreCategories_WhenEpisodeHasMultipleSpecialGenres()
    {
        // Arrange
        var projection = CreateProjection() with
        {
            MediaType = PlexMediaType.Episode,
            GenreTypes = [PlexGenreType.Foreign, PlexGenreType.Sport, PlexGenreType.Anime, PlexGenreType.Documentary],
        };

        // Act
        var categories = projection.ToTorznabCategories();

        // Assert
        categories.ShouldBe([
            TorznabCategoryId.TV,
            TorznabCategoryId.TV_HD,
            TorznabCategoryId.TV_Foreign,
            TorznabCategoryId.TV_Sport,
            TorznabCategoryId.TV_Anime,
            TorznabCategoryId.TV_Documentary,
        ]);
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
