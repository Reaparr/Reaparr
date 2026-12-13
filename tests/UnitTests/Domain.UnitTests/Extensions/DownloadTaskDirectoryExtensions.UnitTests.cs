namespace Reaparr.Domain.UnitTests;

public class DownloadTaskDirectoryExtensionsUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(DownloadTaskType.Movie, "Movies", "Movie")]
    [Arguments(DownloadTaskType.MovieData, "Movies", "Movie")]
    [Arguments(DownloadTaskType.TvShow, "TvShows", "Show")]
    [Arguments(DownloadTaskType.Season, "TvShows", "Show/Season 01")]
    [Arguments(DownloadTaskType.Episode, "TvShows", "Show/Season 01")]
    [Arguments(DownloadTaskType.EpisodeData, "TvShows", "Show/Season 01")]
    [Arguments(DownloadTaskType.MusicArtist, "Music", "Artist")]
    [Arguments(DownloadTaskType.MusicAlbum, "Music", "Artist/Album")]
    [Arguments(DownloadTaskType.MusicTrack, "Music", "Artist/Album")]
    [Arguments(DownloadTaskType.MusicTrackData, "Music", "Artist/Album")]
    [Arguments(DownloadTaskType.PhotoFolder, "Photos", "Photos")]
    [Arguments(DownloadTaskType.PhotoAsset, "Photos", "Photos")]
    [Arguments(DownloadTaskType.OtherVideo, "OtherVideos", "Video")]
    [Arguments(DownloadTaskType.OtherVideoData, "OtherVideos", "Video")]
    public void ShouldResolveDownloadAndDestinationDirectories(
        DownloadTaskType type,
        string category,
        string relativeDirectory
    )
    {
        // Arrange
        var directory = CreateDirectory();

        // Act
        var destinationFile = directory.GetDestinationFilePath(type, "media.ext");

        // Assert
        directory.GetDownloadCategoryDirectory(type).ShouldBe(Path.Combine("/downloads", category));
        directory.GetDownloadDirectory(type).ShouldBe(Path.Combine("/downloads", category, relativeDirectory));
        directory.GetDestinationDirectory(type).ShouldBe(Path.Combine("/destination", relativeDirectory));
        destinationFile.ShouldBe(Path.Combine("/destination", relativeDirectory, "media.ext"));
    }

    [Test]
    public void ShouldReturnEmptyWhenDownloadRootIsMissing()
    {
        var directory = CreateDirectory();
        directory.DownloadRootPath = string.Empty;

        directory.GetDownloadCategoryDirectory(DownloadTaskType.Movie).ShouldBeEmpty();
        directory.GetDownloadDirectory(DownloadTaskType.Movie).ShouldBeEmpty();
    }

    [Test]
    public void ShouldReturnEmptyWhenDestinationRootIsMissing()
    {
        var directory = CreateDirectory();
        directory.DestinationRootPath = string.Empty;

        directory.GetDestinationDirectory(DownloadTaskType.Movie).ShouldBeEmpty();
    }

    [Test]
    public void ShouldRejectUnsupportedDownloadTaskType()
    {
        var directory = CreateDirectory();

        Should.Throw<ArgumentOutOfRangeException>(() => directory.GetDownloadDirectory((DownloadTaskType)999));
        Should.Throw<ArgumentOutOfRangeException>(() => directory.GetDestinationDirectory((DownloadTaskType)999));
    }

    private static DownloadTaskDirectory CreateDirectory() =>
        new()
        {
            DownloadRootPath = "/downloads",
            DestinationRootPath = "/destination",
            MovieFolder = "Movie",
            TvShowFolder = "Show",
            SeasonFolder = "Season 01",
            MusicArtistFolder = "Artist",
            MusicAlbumFolder = "Album",
            PhotoFolder = "Photos",
            OtherVideoFolder = "Video",
            KeepCompletedInDownloadFolder = false,
        };
}
