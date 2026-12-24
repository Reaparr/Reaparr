namespace Reaparr.Data.UnitTests;

public class DownloadTaskExtensionsCalculateUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldUpdateDownloadProgressAcrossAllLayers_WhenCallingCalculateOnRootDownloadTask()
    {
        // Arrange
        await SetupDatabase(72869, config =>
        {
            config.TvShowDownloadTasksCount = 5;
            config.TvShowSeasonDownloadTasksCount = 5;
            config.TvShowEpisodeDownloadTasksCount = 5;
        });

        var downloadTasks = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);

        foreach (var downloadTaskTvShow in downloadTasks)
        foreach (var downloadTaskTvShowSeason in downloadTaskTvShow.Children)
        foreach (var downloadTaskTvShowEpisode in downloadTaskTvShowSeason.Children)
        foreach (var downloadTaskTvShowEpisodeFile in downloadTaskTvShowEpisode.Children)
        {
            downloadTaskTvShowEpisodeFile.DownloadSpeed = 20;
            downloadTaskTvShowEpisodeFile.FileTransferSpeed = 100;
            downloadTaskTvShowEpisodeFile.DataReceived = 5000;
            downloadTaskTvShowEpisodeFile.DataTotal = 10000;
            downloadTaskTvShowEpisodeFile.Percentage = 50;
        }

        // Act
        foreach (var downloadTaskTvShow in downloadTasks)
            downloadTaskTvShow.Calculate();

        // Assert
        downloadTasks.ShouldAllBe(x => x.DownloadSpeed == 20);
        downloadTasks.ShouldAllBe(x => x.FileTransferSpeed == 100);
        downloadTasks.ShouldAllBe(x => x.DataReceived == 125000);
        downloadTasks.ShouldAllBe(x => x.DataTotal == 250000);
        downloadTasks.ShouldAllBe(x => x.Percentage == 50);

        downloadTasks.SelectMany(x => x.Children).ShouldAllBe(x => x.DownloadSpeed == 20);
        downloadTasks.SelectMany(x => x.Children).ShouldAllBe(x => x.FileTransferSpeed == 100);
        downloadTasks.SelectMany(x => x.Children).ShouldAllBe(x => x.DataReceived == 25000);
        downloadTasks.SelectMany(x => x.Children).ShouldAllBe(x => x.DataTotal == 50000);
        downloadTasks.SelectMany(x => x.Children).ShouldAllBe(x => x.Percentage == 50);

        downloadTasks.SelectMany(x => x.Children).SelectMany(x => x.Children).ShouldAllBe(x => x.DownloadSpeed == 20);
        downloadTasks
            .SelectMany(x => x.Children)
            .SelectMany(x => x.Children)
            .ShouldAllBe(x => x.FileTransferSpeed == 100);
        downloadTasks.SelectMany(x => x.Children).SelectMany(x => x.Children).ShouldAllBe(x => x.DataReceived == 5000);
        downloadTasks.SelectMany(x => x.Children).SelectMany(x => x.Children).ShouldAllBe(x => x.DataTotal == 10000);
        downloadTasks.SelectMany(x => x.Children).SelectMany(x => x.Children).ShouldAllBe(x => x.Percentage == 50);
    }

    [Test]
    public async Task ShouldWeightNestedMusicProgressByBytes_WhenCalculatingArtistProgress()
    {
        // Arrange
        await SetupDatabase(72873, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 1;
            config.MusicAlbumDownloadTasksCount = 2;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var artist = await dbContext.DownloadTaskMusicArtists.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        var files = artist.Children.SelectMany(album => album.Children).SelectMany(track => track.Children).ToArray();
        files[0].DownloadStatus = DownloadStatus.Completed;
        files[1].DownloadStatus = DownloadStatus.SourceUnavailable;
        files[0].DataTotal = 395_291_861;
        files[0].DataReceived = 395_291_861;
        files[1].DataTotal = 20_001_556;
        files[1].DataReceived = 0;
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var progress = artist.ToGeneric();
        var snapshot = await dbContext.GetDownloadSnapshotByServerAsync(artist.PlexServerId, CancellationToken);

        // Assert
        progress.DataReceived.ShouldBe(395_291_861);
        progress.DataTotal.ShouldBe(415_293_417);
        progress.Percentage.ShouldBe(95.18m);
        progress.DownloadStatus.ShouldBe(DownloadStatus.SourceUnavailable);
        progress.Children.Select(x => x.Percentage).Order().ShouldBe([0m, 100m]);
        var row = snapshot.Single().Downloads.Single(x => x.Id == artist.Id);
        (row.DataReceived, row.DataTotal, row.Percentage).ShouldBe((395_291_861L, 415_293_417L, 95.18m));
        row.Status.ShouldBe(DownloadStatus.SourceUnavailable);
    }

    [Test]
    public async Task ShouldAggregateMultipartMovieProgress_WhenAllPartsAreMoving()
    {
        // Arrange
        await SetupDatabase(72880, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });

        var dbContext = IDbContext;
        var movie = await dbContext.DownloadTaskMovie.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        var parts = movie.Children.OrderBy(x => x.Id).ToArray();
        parts.Length.ShouldBe(2);

        parts[0].DownloadStatus = DownloadStatus.Moving;
        parts[0].DataTotal = 100;
        parts[0].DataReceived = 100;
        parts[0].FileDataTransferred = 25;
        parts[0].FileTransferSpeed = 10;

        parts[1].DownloadStatus = DownloadStatus.Moving;
        parts[1].DataTotal = 300;
        parts[1].DataReceived = 300;
        parts[1].FileDataTransferred = 75;
        parts[1].FileTransferSpeed = 25;
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var snapshot = await dbContext.GetDownloadSnapshotByServerAsync(movie.PlexServerId, CancellationToken);

        // Assert
        var root = snapshot.Single().Downloads.Single();
        root.Status.ShouldBe(DownloadStatus.Moving);
        root.DataTotal.ShouldBe(400);
        root.Percentage.ShouldBe(25m);
        (root.Id, root.DataReceived, root.DownloadSpeed, root.TimeRemaining).ShouldBe((movie.Id, 400L, 25L, 12));
        root.Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.DownloadSpeed, x.TimeRemaining))
            .ShouldBe(new[] { (parts[0].Id, 10L, 7), (parts[1].Id, 25L, 9) });
        snapshot.Single().DownloadableTasksCount.ShouldBe(2);
    }

    [Test]
    public async Task ShouldAggregateMixedStatusAndTotals_WhenMultipartPartsDiffer()
    {
        // Arrange
        await SetupDatabase(72881, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
        });

        var dbContext = IDbContext;
        var movie = await dbContext.DownloadTaskMovie.AsTracking().IncludeAll().SingleAsync(CancellationToken);
        var parts = movie.Children.OrderBy(x => x.Id).ToArray();
        parts.Length.ShouldBe(2);

        parts[0].DownloadStatus = DownloadStatus.DownloadFinished;
        parts[0].FileTransferSpeed = 99;
        parts[0].DownloadSpeed = 0;
        parts[0].DataTotal = 100;
        parts[0].DataReceived = 100;

        parts[1].DownloadStatus = DownloadStatus.Downloading;
        parts[1].DataTotal = 300;
        parts[1].DataReceived = 60;
        parts[1].DownloadSpeed = 30;
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var snapshot = await dbContext.GetDownloadSnapshotByServerAsync(movie.PlexServerId, CancellationToken);

        // Assert
        var root = snapshot.Single().Downloads.Single();
        root.Status.ShouldBe(DownloadStatus.Downloading);
        root.DataReceived.ShouldBe(160);
        root.DataTotal.ShouldBe(400);
        root.Percentage.ShouldBe(40m);
        root.DownloadSpeed.ShouldBe(30);
        (root.Id, root.TimeRemaining, snapshot.Single().DownloadableTasksCount).ShouldBe((movie.Id, 8, 2));
        root.Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Status))
            .ShouldBe(
                new[] { (parts[0].Id, DownloadStatus.DownloadFinished), (parts[1].Id, DownloadStatus.Downloading) }
            );
    }

    [Test]
    public async Task ShouldKeepDisabledServerPhotosInSnapshot_WhenServerAndLibraryAreDisabled()
    {
        // Arrange
        await SetupDatabase(72876, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.AsTracking().SingleAsync(CancellationToken);
        var library = await dbContext.PlexLibraries.AsTracking().SingleAsync(CancellationToken);
        server.IsEnabled = false;
        library.IsEnabled = false;
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var snapshot = await dbContext.GetDownloadSnapshotByServerAsync(server.Id, CancellationToken);

        // Assert
        var folder = snapshot.Single().Downloads.Single();
        folder.MediaType.ShouldBe(PlexMediaType.PhotoAlbum);
        folder.Children.Single().MediaType.ShouldBe(PlexMediaType.PhotoImage);

        server.DeletionState = PlexServerDeletionState.Pending;
        await dbContext.SaveChangesAsync(CancellationToken);
        (await dbContext.GetDownloadSnapshotByServerAsync(server.Id, CancellationToken)).ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldCalculateRootTimeRemaining_FromTotalReceivedAndTotalSize()
    {
        // Arrange
        await SetupDatabase(72870, config =>
        {
            config.TvShowDownloadTasksCount = 5;
            config.TvShowSeasonDownloadTasksCount = 5;
            config.TvShowEpisodeDownloadTasksCount = 5;
        });

        var downloadTask = await IDbContext.DownloadTaskTvShow.IncludeAll().FirstAsync(CancellationToken);
        var files = downloadTask.Children.SelectMany(x => x.Children).SelectMany(x => x.Children).ToList();
        files.ForEach(x => x.DataTotal = 10_000);
        files.Take(5).ToList().ForEach(x => x.DataReceived = 10_000);
        files[5].DataReceived = 5_000;
        files[5].DownloadSpeed = 20;
        files[5].TimeRemaining = 250;

        // Act
        var result = downloadTask.ToGeneric();
        result.Calculate();

        // Assert
        result.DataReceived.ShouldBe(55_000);
        result.DataTotal.ShouldBe(250_000);
        result.DownloadSpeed.ShouldBe(20);
        result.TimeRemaining.ShouldBe(9_750);
    }

    [Test]
    public async Task ShouldCalculateMovingRootTimeRemaining_FromFileTransferProgress()
    {
        // Arrange
        await SetupDatabase(72871, config => config.MovieDownloadTasksCount = 1);

        var downloadTask = await IDbContext.DownloadTaskMovie.IncludeAll().FirstAsync(CancellationToken);
        var downloadFile = downloadTask.Children.Single();
        downloadFile.DownloadStatus = DownloadStatus.Moving;
        downloadFile.DataTotal = 1_000;
        downloadFile.DataReceived = 1_000;
        downloadFile.DownloadSpeed = 0;
        downloadFile.FileDataTransferred = 500;
        downloadFile.FileTransferSpeed = 50;

        // Act
        var result = downloadTask.ToGeneric();
        result.Calculate();

        // Assert
        result.DownloadStatus.ShouldBe(DownloadStatus.Moving);
        result.Percentage.ShouldBe(50m);
        result.TimeRemaining.ShouldBe(10);
    }

    [Test]
    [Arguments(1_000L, 3d, 333)]
    [Arguments(4_294_967_295L, 2d, int.MaxValue)]
    [Arguments(4_294_967_296L, 2d, 0)]
    [Arguments(1_000L, 0d, 0)]
    [Arguments(1_000L, double.NaN, 0)]
    [Arguments(0L, 2d, 0)]
    [Arguments(-1L, 1d, 0)]
    public void ShouldReturnRepresentableEtaOrZero(long bytesRemaining, double speed, int expectedSeconds)
    {
        // Act
        var seconds = DataFormat.GetTimeRemaining(bytesRemaining, speed);

        // Assert
        seconds.ShouldBe(expectedSeconds);
    }

    [Test]
    public async Task ShouldKeepDownloadAndItsProgress_WhenMovingEtaExceedsInt32()
    {
        // Arrange
        await SetupDatabase(72872, config => config.MovieDownloadTasksCount = 1);
        var movie = await IDbContext.DownloadTaskMovie.IncludeAll().SingleAsync(CancellationToken);
        var file = movie.Children.Single();
        file.DownloadStatus = DownloadStatus.Moving;
        file.DataTotal = 5_000_000_000;
        file.DataReceived = 5_000_000_000;
        file.FileDataTransferred = 1_000_000_000;
        file.FileTransferSpeed = 1;

        // Act
        var result = movie.ToGeneric();
        result.Calculate();

        // Assert
        result.DownloadStatus.ShouldBe(DownloadStatus.Moving);
        result.DataTotal.ShouldBe(5_000_000_000);
        result.FileDataTransferred.ShouldBe(1_000_000_000);
        result.TimeRemaining.ShouldBe(0);
    }
}
