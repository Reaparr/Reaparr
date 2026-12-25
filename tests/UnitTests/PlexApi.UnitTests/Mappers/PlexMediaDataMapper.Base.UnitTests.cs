namespace Reaparr.PlexApi.UnitTests;

public class PlexMediaDataMapperBaseUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldDecideNameGenerationPerMoviePart_WhenDimensionsResembleAnEpisode()
    {
        // Arrange
        var source = FakeData
            .GetLibraryMediaItemDTO(new Seed(625804), config => config.IncludeMultiPartMovies = true)
            .Generate();
        var parts = source.Media.ShouldHaveSingleItem().Parts;
        parts.Count.ShouldBe(2);
        parts[0] = parts[0] with { File = @"D:\Archive\S01E02\Movie.1920x1080.mkv" };
        parts[1] = parts[1] with { File = "/movies/Movie.2024.WEB-DL.4320p.mkv" };

        // Act
        var movie = source.ToPlexMovie();

        // Assert
        movie
            .MediaDataList.Select(x => (x.PlexApiPartId, x.OriginalFilename, x.NeedsGeneratedName))
            .ShouldBe([
                (parts[0].Id, "Movie.1920x1080.mkv", true),
                (parts[1].Id, "Movie.2024.WEB-DL.4320p.mkv", false),
            ]);
    }

    [Test]
    [Arguments("flac", true, ReleaseSource.WebRip)]
    [Arguments("mkv", true, ReleaseSource.WebDl)]
    [Arguments("mp4", false, ReleaseSource.WebRip)]
    public void ShouldInferWebReleaseSource_FromContainerAndStreamingOptimization(
        string container,
        bool optimizedForStreaming,
        ReleaseSource expectedSource
    )
    {
        // Arrange
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(625802), mediaType: PlexMediaType.Movie).Generate();
        var media = source.Media.ShouldHaveSingleItem();
        source.Media[0] = media with { Container = container, OptimizedForStreaming = optimizedForStreaming };

        // Act
        var movie = source.ToPlexMovie();

        // Assert
        movie.MediaDataList.ShouldHaveSingleItem().Source.ShouldBe(expectedSource);
    }

    [Test]
    [Arguments("vob", "aac", "", ReleaseSource.DVD)]
    [Arguments("m2ts", "truehd", "", ReleaseSource.BluRayRemux)]
    [Arguments("m2ts", "aac", "", ReleaseSource.BluRay)]
    [Arguments("ts", "aac", "", ReleaseSource.HDTV)]
    public void ShouldRetainReleaseSourceHints_ForDiscOrBroadcastContainers(
        string container,
        string audioCodec,
        string audioProfile,
        ReleaseSource expectedSource
    )
    {
        // Arrange
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(625803), mediaType: PlexMediaType.Movie).Generate();
        var media = source.Media.ShouldHaveSingleItem();
        source.Media[0] = media with { Container = container, AudioCodec = audioCodec, AudioProfile = audioProfile };

        // Act
        var movie = source.ToPlexMovie();

        // Assert
        movie.MediaDataList.ShouldHaveSingleItem().Source.ShouldBe(expectedSource);
    }
}
