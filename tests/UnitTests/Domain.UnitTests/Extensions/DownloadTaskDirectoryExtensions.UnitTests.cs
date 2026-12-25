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
    [Arguments(@"\\server")]
    [Arguments(@"\\server\")]
    [Arguments("//server")]
    [Arguments("C:relative")]
    [Arguments("C:")]
    public void ShouldNotTurnInvalidRootIntoShare_WhenAppendingCategory(string root)
    {
        var directory = CreateDirectory() with { DownloadRootPath = root };
        directory.GetDownloadCategoryDirectory(DownloadTaskType.MovieData).ShouldBeEmpty();
        directory.GetDownloadDirectory(DownloadTaskType.MovieData).ShouldBeEmpty();
    }

    [Test]
    public void ShouldKeepShare_WhenRootIsComplete()
    {
        var directory = CreateDirectory() with { DownloadRootPath = @"\\server\share" };
        directory
            .GetDownloadDirectory(DownloadTaskType.MovieData)
            .ShouldBe(Path.Combine(@"\\server\share", "Movies", "Movie"));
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

    [Test]
    public void ShouldMatchStrippedDownloadFilePathAndDestinationFilePath_WhenFileNameIsBetween247And255Characters()
    {
        // Arrange
        var directory = CreateDirectory();
        directory.DestinationRootPath = Path.Combine(directory.DownloadRootPath, "Music");
        var fileName = new string('a', 245) + ".flac";
        fileName.Length.ShouldBe(250);
        var downloadDirectory = directory.GetDownloadDirectory(DownloadTaskType.MusicTrackData);
        var downloadFilePath = Path.Combine(
            downloadDirectory,
            fileName.AddReaparrTempSuffixToFileName(downloadDirectory)
        );

        // Act
        var destinationFilePath = directory.GetDestinationFilePath(DownloadTaskType.MusicTrackData, fileName);

        // Assert
        downloadFilePath.RemoveReapTempSuffix().ShouldBe(destinationFilePath);
        Path.GetFileName(destinationFilePath).Length.ShouldBeLessThanOrEqualTo(246);
    }

    [Test]
    public void ShouldClampFullPathWithinWindowsMaxPath_WhenDirectoryIsWindowsPathAndFileNameIsLong()
    {
        // Arrange
        var windowsDir = @"D:\Reaparr\Downloads\Music\DJ Khaled, E-Class\DJ Khaled & E-class Present From The 305";
        var longFileName =
            "Flo Rida, DJ Khaled, E-Class, Ball Greezy, Rick Ross, Bred, Redd Eyezz, Billy Blue, Pitbull, BRISCO, Ace Hood - DJ Khaled & E-class Present From The 305 - 18 - Yayo (feat. Flo Rida, Billy Blue, Ball Greezy, Rick Ross, Redd Eyezz, Bred, Pitbull & Ace_.flac";

        // Act
        var clampedTempName = longFileName.AddReaparrTempSuffixToFileName(windowsDir);
        var clampedPlainName = longFileName.ClampDownloadFileName(windowsDir);
        var fullTempPath = $"{windowsDir}\\{clampedTempName}";
        var fullPlainPath = $"{windowsDir}\\{clampedPlainName}";

        // Assert
        fullTempPath.Length.ShouldBeLessThanOrEqualTo(FilePathExtensions.WindowsMaxPathLength);
        fullTempPath.RemoveReapTempSuffix().ShouldBe(fullPlainPath);
        clampedPlainName.ShouldEndWith(".flac");
        clampedTempName.ShouldEndWith(".flac.reaptemp");
    }

    [Test]
    [Arguments(220, 29)]
    [Arguments(240, 9)]
    [Arguments(241, 8)]
    public void ShouldUseRemainingWindowsBudget_WhenLessThan32CharactersFit(int directoryLength, int budget)
    {
        // Arrange
        var directory = @"D:\" + new string('d', directoryLength - 3);
        var fileName = new string('x', 120) + ".mkv";

        // Act
        var temporary = fileName.AddReaparrTempSuffixToFileName(directory);

        // Assert
        temporary.RemoveReapTempSuffix().Length.ShouldBe(budget);
        ($"{directory}\\{temporary}").Length.ShouldBe(259);
        temporary.ShouldBe(fileName.AddReaparrTempSuffixToFileName(directory + @"\"));
        temporary.ShouldNotBe(("another-" + fileName).AddReaparrTempSuffixToFileName(directory));
        if (budget == 29)
            temporary.ShouldEndWith(".mkv.reaptemp");
    }

    [Test]
    public void ShouldRejectOnlyNamesThatCannotFit_WhenWindowsBudgetIsSmallerThanTheHash()
    {
        // Arrange
        var directory = @"D:\" + new string('d', 239);

        // Act & Assert
        "a.mkv".AddReaparrTempSuffixToFileName(directory).ShouldBe("a.mkv.reaptemp");
        Should.Throw<PathTooLongException>(() => "long-name.mkv".AddReaparrTempSuffixToFileName(directory));
        Should.Throw<PathTooLongException>(() => "a".AddReaparrTempSuffixToFileName(directory + "1234567"));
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
