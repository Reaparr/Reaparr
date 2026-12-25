namespace Reaparr.Application.UnitTests;

public class ValidateFolderPathsCommandUnitTests : BaseCommandUnitTest<ValidateFolderPathsCommand>
{
    [Test]
    [Arguments(PlexMediaType.None)]
    [Arguments(PlexMediaType.Unknown)]
    public async Task ShouldReportEveryMissingFolder_WhenValidatingAllMedia(PlexMediaType mediaType)
    {
        // Arrange
        await SetupDatabase(59901);
        var dbContext = IDbContext;
        var folderPaths = await dbContext.FolderPaths.AsTracking().ToListAsync(CancellationToken);
        var download = folderPaths.Single(x => x.Id == FolderTypeDefaults.DefaultDownloadFolderId);
        var movie = folderPaths.Single(x => x.Id == PlexMediaType.Movie.ToDefaultDestinationFolderId());
        var tvShow = folderPaths.Single(x => x.Id == PlexMediaType.TvShow.ToDefaultDestinationFolderId());
        download.DirectoryPath = @"D:\Downloads";
        movie.DirectoryPath = "/mnt/plex/movies";
        tvShow.DirectoryPath = @"\\server\share\Series";
        await dbContext.SaveChangesAsync(CancellationToken);

        var missingPaths = new HashSet<string> { download.DirectoryPath, movie.DirectoryPath, tvShow.DirectoryPath };
        var paths = await dbContext.FolderPaths.Select(x => x.DirectoryPath).ToListAsync(CancellationToken);
        var directory = Mock.Mock<IDirectory>();
        foreach (var group in paths.GroupBy(path => path))
            directory
                .Setup(x => x.Exists(group.Key))
                .Returns(!missingPaths.Contains(group.Key))
                .Verifiable(Times.Exactly(group.Count()));

        // Act
        var result = await TestHandlerExecuteAsync(new ValidateFolderPathsCommand(mediaType));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(3);
        result
            .Errors.Select(error => error.Message)
            .ShouldBe(
                [
                    $"The {download.DisplayName} is not a valid or existing directory",
                    $"The {movie.DisplayName} is not a valid or existing directory",
                    $"The {tvShow.DisplayName} is not a valid or existing directory",
                ],
                ignoreOrder: true
            );
        directory.Verify();
        directory.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReportEveryMissingMovieDestinationWithoutCheckingOtherMedia()
    {
        // Arrange
        await SetupDatabase(59903);
        var db = IDbContext;
        var defaultMovie = await db.FolderPaths.SingleAsync(x => x.MediaType == PlexMediaType.Movie, CancellationToken);
        var nonTargetTvShow = await db.FolderPaths.SingleAsync(
            x => x.MediaType == PlexMediaType.TvShow,
            CancellationToken
        );
        var archive = new FolderPath(FolderType.MovieFolder, "Movie archive", "/archive/movies")
        {
            MediaType = PlexMediaType.Movie,
        };
        var available = new FolderPath(FolderType.MovieFolder, "Local movies", "/local/movies")
        {
            MediaType = PlexMediaType.Movie,
        };
        db.FolderPaths.AddRange(archive, available);
        await db.SaveChangesAsync(CancellationToken);
        var directory = Mock.Mock<IDirectory>();
        directory.Setup(x => x.Exists(defaultMovie.DirectoryPath)).Returns(false).Verifiable(Times.Once());
        directory.Setup(x => x.Exists(archive.DirectoryPath)).Returns(false).Verifiable(Times.Once());
        directory.Setup(x => x.Exists(available.DirectoryPath)).Returns(true).Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync(new ValidateFolderPathsCommand(PlexMediaType.Movie));

        // Assert
        (result.IsFailed, result.Errors.Count).ShouldBe((true, 2));
        result
            .Errors.Select(error => error.Message)
            .ShouldBe(
                [
                    $"The {defaultMovie.DisplayName} is not a valid or existing directory",
                    $"The {archive.DisplayName} is not a valid or existing directory",
                ],
                ignoreOrder: true
            );
        directory.Verify(x => x.Exists(nonTargetTvShow.DirectoryPath), Times.Never());
        directory.Verify();
        directory.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnSuccess_WhenNonTargetMediaFolderIsMissing()
    {
        // Arrange
        await SetupDatabase(59904);
        var db = IDbContext;
        var movie = await db.FolderPaths.SingleAsync(x => x.MediaType == PlexMediaType.Movie, CancellationToken);
        var nonTargetTvShow = await db.FolderPaths.SingleAsync(
            x => x.MediaType == PlexMediaType.TvShow,
            CancellationToken
        );
        var directory = Mock.Mock<IDirectory>();
        directory.Setup(x => x.Exists(movie.DirectoryPath)).Returns(true).Verifiable(Times.Once());
        directory.Setup(x => x.Exists(nonTargetTvShow.DirectoryPath)).Returns(false).Verifiable(Times.Never());

        // Act
        var result = await TestHandlerExecuteAsync(new ValidateFolderPathsCommand(PlexMediaType.Movie));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        directory.Verify();
        directory.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnSuccess_WhenSetupPathsExistAcrossSupportedPathStyles()
    {
        // Arrange
        await SetupDatabase(59902);
        var dbContext = IDbContext;
        var folderPaths = await dbContext.FolderPaths.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);

        var windowsDrivePath = @"D:\Downloads";
        var linuxMountPath = "/mnt/plex/g/Films";
        var uncPath = @"\\server\share\Series";

        folderPaths.Single(x => x.Id == FolderTypeDefaults.DefaultDownloadFolderId).DirectoryPath = windowsDrivePath;
        folderPaths.Single(x => x.Id == PlexMediaType.Movie.ToDefaultDestinationFolderId()).DirectoryPath =
            linuxMountPath;
        folderPaths.Single(x => x.Id == PlexMediaType.TvShow.ToDefaultDestinationFolderId()).DirectoryPath = uncPath;
        await dbContext.SaveChangesAsync(CancellationToken);

        Mock.Mock<IDirectory>()
            .Setup(x => x.Exists(It.IsAny<string>()))
            .Returns(true)
            .Verifiable(Times.Exactly(folderPaths.Count));

        // Act
        var result = await TestHandlerExecuteAsync(new ValidateFolderPathsCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<IDirectory>().Verify(x => x.Exists(windowsDrivePath), Times.Once);
        Mock.Mock<IDirectory>().Verify(x => x.Exists(linuxMountPath), Times.Once);
        Mock.Mock<IDirectory>().Verify(x => x.Exists(uncPath), Times.Once);
        Mock.Mock<IDirectory>().Verify();
    }
}
