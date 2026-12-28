namespace Reaparr.Application.UnitTests;

public class DownloadQueueGetNextDownloadTaskUnitTests : BaseUnitTest<DownloadQueue>
{
    [Test]
    public async Task ShouldHaveNextDownloadTask_WhenAllAreQueued()
    {
        // Arrange
        await SetupDatabase(69402, config => config.TvShowDownloadTasksCount = 5);
        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        var nextDownloadTaskId = downloadTasks[0].Children[0].Children[0].Children[0].Id;
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(nextDownloadTaskId);
    }

    [Test]
    public async Task ShouldHaveNextDownloadTask_WhenADownloadTaskHasBeenCompleted()
    {
        // Arrange
        await SetupDatabase(92673, config => config.TvShowDownloadTasksCount = 5);
        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Completed);
        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        var nextDownloadTaskId = downloadTasks[1].Children[0].Children[0].Children[0].Id;
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(nextDownloadTaskId);
    }

    [Test]
    public async Task ShouldHaveNextQueuedDownloadTaskInDownloadingTask_WhenAParentDownloadTaskIsAlreadyDownloading()
    {
        // Arrange
        await SetupDatabase(48899, config => config.TvShowDownloadTasksCount = 5);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Downloading);
        foreach (var child in downloadTasks[0].Children)
            child.SetDownloadStatus(DownloadStatus.Queued);
        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        var nextDownloadTaskId = downloadTasks[0].Children[0].Children[0].Children[0].Id;
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(nextDownloadTaskId);
    }

    [Test]
    public async Task ShouldHaveNoDownloadTask_WhenADownloadTaskIsAlreadyDownloading()
    {
        // Arrange
        await SetupDatabase(69598, config => config.TvShowDownloadTasksCount = 5);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        var resumable = downloadTasks[0].Children[0].Children[0].Children[0];
        var active = downloadTasks[1].Children[0].Children[0].Children[0];
        resumable.DownloadStatus = DownloadStatus.AutoPaused;
        active.DownloadStatus = DownloadStatus.Downloading;
        var before = (resumable.ToKey(), active.ToKey());

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out var retryAt);

        // Assert
        nextDownloadTask.IsFailed.ShouldBeTrue();
        nextDownloadTask.Errors.ShouldHaveSingleItem().Message.ShouldContain("already a downloadTask downloading");
        nextDownloadTask.ValueOrDefault.ShouldBeNull();
        retryAt.ShouldBeNull();
        (resumable.ToKey(), active.ToKey()).ShouldBe(before);
        (resumable.DownloadStatus, active.DownloadStatus).ShouldBe(
            (DownloadStatus.AutoPaused, DownloadStatus.Downloading)
        );
    }

    [Test]
    public async Task ShouldSelectQueuedLeaf_WhenOnlyParentIsServerUnreachable()
    {
        // Arrange
        await SetupDatabase(69598, config => config.TvShowDownloadTasksCount = 2);
        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        downloadTasks[1].DownloadStatus = DownloadStatus.ServerUnreachable;
        var expected = downloadTasks[0].Children[0].Children[0].Children[0].ToKey();
        var leaves = downloadTasks.Flatten(x => x.Children).Where(x => x.IsDownloadable).ToArray();
        leaves.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Queued);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out var retryAt);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Errors.ShouldBeEmpty();
        nextDownloadTask.Value.ShouldNotBeNull().ToKey().ShouldBe(expected);
        nextDownloadTask.Value.DownloadStatus.ShouldBe(DownloadStatus.Queued);
        retryAt.ShouldBeNull();
        downloadTasks[1].DownloadStatus.ShouldBe(DownloadStatus.ServerUnreachable);
        leaves.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Queued);
    }

    [Test]
    public async Task ShouldPrioritizeServerUnreachable_WhenQueuedAndServerUnreachableExist()
    {
        // Arrange
        await SetupDatabase(71452, config => config.MovieDownloadTasksCount = 3);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var queuedTask = downloadTasks[0].Children[0];
        queuedTask.SetDownloadStatus(DownloadStatus.Queued);

        var serverUnreachableTask = downloadTasks[1].Children[0];
        serverUnreachableTask.SetDownloadStatus(DownloadStatus.ServerUnreachable);

        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(serverUnreachableTask.Id);
    }

    [Test]
    public async Task ShouldSelectServerUnreachableTask_WhenQueuedTaskExists()
    {
        // Arrange
        await SetupDatabase(51422, config => config.MovieDownloadTasksCount = 2);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var serverUnreachableTask = downloadTasks[0].Children[0];
        serverUnreachableTask.SetDownloadStatus(DownloadStatus.ServerUnreachable);
        downloadTasks[0].SetDownloadStatus(DownloadStatus.ServerUnreachable);

        var queuedTask = downloadTasks[1].Children[0];
        queuedTask.SetDownloadStatus(DownloadStatus.Queued);
        downloadTasks[1].SetDownloadStatus(DownloadStatus.Queued);

        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(serverUnreachableTask.Id);
    }

    [Test]
    public async Task ShouldSelectServerUnreachableTask_WhenRetryMetadataAllows()
    {
        // Arrange
        await SetupDatabase(51423, config => config.MovieDownloadTasksCount = 2);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var serverUnreachableTask = downloadTasks[0].Children[0];
        serverUnreachableTask.SetDownloadStatus(DownloadStatus.ServerUnreachable);
        downloadTasks[0].SetDownloadStatus(DownloadStatus.ServerUnreachable);

        var queuedTask = downloadTasks[1].Children[0];
        queuedTask.SetDownloadStatus(DownloadStatus.Queued);
        downloadTasks[1].SetDownloadStatus(DownloadStatus.Queued);

        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(serverUnreachableTask.Id);
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.Stopped)]
    [Arguments(DownloadStatus.AuthError)]
    [Arguments(DownloadStatus.PlexPassRequired)]
    [Arguments(DownloadStatus.IntegrityError)]
    [Arguments(DownloadStatus.SourceUnavailable)]
    public async Task ShouldReturnNoTask_WhenAllTasksRequireManualStart(DownloadStatus status)
    {
        // Arrange
        await SetupDatabase(61827, config => config.MovieDownloadTasksCount = 2);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        downloadTasks.SetDownloadStatus(status);
        var files = downloadTasks.Select(x => x.Children.Single()).ToArray();
        files.Length.ShouldBe(2);
        files.ShouldAllBe(x => x.DownloadStatus == status);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out var retryAt);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Errors.ShouldBeEmpty();
        nextDownloadTask.Value.ShouldBeNull();
        retryAt.ShouldBeNull();
        files.ShouldAllBe(x => x.DownloadStatus == status);
    }

    [Test]
    public async Task ShouldReturnNoTask_WhenTasksAreMovingOrFinished()
    {
        // Arrange
        DownloadStatus[] statuses =
        [
            DownloadStatus.DownloadFinished,
            DownloadStatus.Moving,
            DownloadStatus.MovePaused,
            DownloadStatus.AutoMovePaused,
            DownloadStatus.MoveError,
            DownloadStatus.MoveFinished,
            DownloadStatus.Completed,
        ];
        await SetupDatabase(61612, config => config.MovieDownloadTasksCount = statuses.Length);
        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var files = downloadTasks.Select(x => x.Children.Single()).ToArray();
        for (var i = 0; i < statuses.Length; i++)
            files[i].DownloadStatus = statuses[i];
        downloadTasks.ShouldAllBe(x => x.DownloadStatus == DownloadStatus.Queued);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out var retryAt);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Errors.ShouldBeEmpty();
        nextDownloadTask.Value.ShouldBeNull();
        retryAt.ShouldBeNull();
        files.Select(x => x.DownloadStatus).ShouldBe(statuses);
    }

    [Test]
    public async Task ShouldHaveLastQueuedDownloadTask_WhenMovingQueuedAndDownloadFinished()
    {
        // Arrange
        await SetupDatabase(13297, config => config.MovieDownloadTasksCount = 5);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Moving);
        downloadTasks[1].SetDownloadStatus(DownloadStatus.DownloadFinished);
        downloadTasks[2].SetDownloadStatus(DownloadStatus.DownloadFinished);
        downloadTasks[3].SetDownloadStatus(DownloadStatus.DownloadFinished);
        downloadTasks[4].SetDownloadStatus(DownloadStatus.Queued);
        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        var nextDownloadTaskId = downloadTasks[4].Children[0].Id;
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(nextDownloadTaskId);
    }

    [Test]
    public async Task ShouldPrioritizeDownloadClientError_OverQueued()
    {
        // Arrange
        await SetupDatabase(81901, config => config.MovieDownloadTasksCount = 3);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var queuedTask = downloadTasks[0].Children[0];
        queuedTask.SetDownloadStatus(DownloadStatus.Queued);
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Queued);

        var downloadClientErrorTask = downloadTasks[1].Children[0];
        downloadClientErrorTask.SetDownloadStatus(DownloadStatus.DownloadClientError);
        downloadTasks[1].SetDownloadStatus(DownloadStatus.DownloadClientError);

        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(downloadClientErrorTask.Id);
    }

    [Test]
    public async Task ShouldPrioritizeError_OverQueued()
    {
        // Arrange
        await SetupDatabase(81902, config => config.MovieDownloadTasksCount = 3);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var queuedTask = downloadTasks[0].Children[0];
        queuedTask.SetDownloadStatus(DownloadStatus.Queued);
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Queued);

        var errorTask = downloadTasks[1].Children[0];
        errorTask.SetDownloadStatus(DownloadStatus.Error);
        downloadTasks[1].SetDownloadStatus(DownloadStatus.Error);

        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(errorTask.Id);
    }

    [Test]
    public async Task ShouldPrioritizeDownloadClientError_OverError()
    {
        // Arrange
        await SetupDatabase(81903, config => config.MovieDownloadTasksCount = 3);

        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );

        var errorTask = downloadTasks[0].Children[0];
        errorTask.SetDownloadStatus(DownloadStatus.Error);
        downloadTasks[0].SetDownloadStatus(DownloadStatus.Error);

        var downloadClientErrorTask = downloadTasks[1].Children[0];
        downloadClientErrorTask.SetDownloadStatus(DownloadStatus.DownloadClientError);
        downloadTasks[1].SetDownloadStatus(DownloadStatus.DownloadClientError);

        await IDbContext.SaveChangesAsync(CancellationToken);

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out _);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Value.ShouldNotBeNull().Id.ShouldBe(downloadClientErrorTask.Id);
    }

    [Test]
    [Arguments(2, DownloadStatus.StorageError)]
    [Arguments(3, DownloadStatus.Error)]
    [Arguments(4, DownloadStatus.DownloadClientError)]
    [Arguments(5, DownloadStatus.ServerUnreachable)]
    [Arguments(6, DownloadStatus.AutoPaused)]
    public async Task ShouldHonorFullPriorityChain_ServerUnreachableOverDownloadClientErrorOverErrorOverQueued(
        int count,
        DownloadStatus expectedStatus
    )
    {
        // Arrange
        DownloadStatus[] statuses =
        [
            DownloadStatus.Queued,
            DownloadStatus.StorageError,
            DownloadStatus.Error,
            DownloadStatus.DownloadClientError,
            DownloadStatus.ServerUnreachable,
            DownloadStatus.AutoPaused,
        ];
        await SetupDatabase(81904, config => config.MovieDownloadTasksCount = count);
        var downloadTasks = await IDbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        var files = downloadTasks.Select(x => x.Children.Single()).ToArray();
        for (var i = 0; i < count; i++)
            files[i].DownloadStatus = statuses[i];
        var expected = files.Single(x => x.DownloadStatus == expectedStatus).ToKey();

        // Act
        var nextDownloadTask = Sut.GetNextDownloadTask(downloadTasks, out var retryAt);

        // Assert
        nextDownloadTask.IsSuccess.ShouldBeTrue();
        nextDownloadTask.Errors.ShouldBeEmpty();
        nextDownloadTask.Value.ShouldNotBeNull().ToKey().ShouldBe(expected);
        nextDownloadTask.Value.DownloadStatus.ShouldBe(expectedStatus);
        retryAt.ShouldBeNull();
        files.Select(x => x.DownloadStatus).ShouldBe(statuses.Take(count));
    }
}
