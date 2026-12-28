namespace Reaparr.Application.UnitTests;

public class ClearCompletedDownloadTasksByDownloadTaskKeyCommandMediaTypesUnitTests
    : BaseCommandUnitTest<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>
{
    [Test]
    [Arguments(DownloadTaskType.Movie)]
    [Arguments(DownloadTaskType.TvShow)]
    [Arguments(DownloadTaskType.MusicArtist)]
    [Arguments(DownloadTaskType.PhotoFolder)]
    [Arguments(DownloadTaskType.OtherVideo)]
    public async Task ShouldRemoveOnlyCompletedTypedRootAndReturnExactCount_WhenClearingMixedStates(
        DownloadTaskType type
    )
    {
        // Arrange
        await SetupDatabase(88410, config =>
        {
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 2;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 2;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 2;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 2;
            config.PhotoImageDownloadTasksCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoDownloadTasksCount = 2;
            config.OtherVideoFileDownloadTasksCount = 1;
        });
        var dbContext = IDbContext;
        var before = await dbContext.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        before.Count.ShouldBe(10);
        var roots = before.Where(x => x.DownloadTaskType == type).OrderBy(x => x.Id).ToArray();
        roots.Length.ShouldBe(2);
        var completedKey = roots[0].ToKey();
        foreach (var node in new[] { roots[0] }.Flatten(x => x.Children))
            await dbContext.SetDownloadStatus(node.ToKey(), DownloadStatus.Completed);
        (await dbContext.GetDownloadTaskAsync(completedKey, CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Completed
        );
        (await dbContext.GetDownloadTaskAsync(roots[1].ToKey(), CancellationToken))!.DownloadStatus.ShouldBe(
            DownloadStatus.Queued
        );
        var requestedKeys = before.Select(x => x.ToKey()).ToList();
        var expected = before
            .Where(x => x.Id != completedKey.Id)
            .Flatten(x => x.Children)
            .Select(x => x.ToKey())
            .OrderBy(x => x.Id)
            .ToArray();
        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { completedKey })),
                    It.IsAny<IReadOnlyCollection<DownloadTaskKey>>(),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(requestedKeys)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(1);
        using var after = IDbContext;
        (await after.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken))
            .Flatten(x => x.Children)
            .Select(x => x.ToKey())
            .OrderBy(x => x.Id)
            .ShouldBe(expected);
        var repeat = await TestHandlerExecuteAsync<int>(
            new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(requestedKeys)
        );
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Errors.ShouldBeEmpty();
        repeat.Value.ShouldBe(0);
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepActiveFilesUnderStaleCompletedParents(bool byServer)
    {
        await SetupDatabase(88411, config =>
        {
            config.MovieDownloadTasksCount = 1;
            config.IncludeMultiPartMovies = true;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistDownloadTasksCount = 1;
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 2;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoDownloadTasksCount = 1;
            config.OtherVideoFileDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var roots = await db.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        roots.Count.ShouldBe(4);
        var completed = new List<DownloadTaskKey>();
        var retained = new List<DownloadTaskKey>();
        foreach (var root in roots)
        {
            var nodes = new[] { root }.Flatten(x => x.Children).ToList();
            var files = nodes.Where(x => x.IsDownloadable).OrderBy(x => x.Id).ToArray();
            files.Length.ShouldBe(2);
            foreach (var node in nodes)
            {
                var status = node.Id == files[1].Id ? DownloadStatus.Moving : DownloadStatus.Completed;
                (await db.SetDownloadStatus(node.ToKey(), status)).ShouldBe(1);
                if (node.Id == files[0].Id)
                    completed.Add(node.ToKey());
                else
                    retained.Add(node.ToKey());
            }
        }
        var serverId = roots.Select(x => x.PlexServerId).Distinct().Single();
        var dispatcher = Mock.Mock<IDownloadTaskUpdateDispatcher>();
        if (!byServer)
            dispatcher
                .Setup(x =>
                    x.OnTasksDeletedAsync(
                        It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                            keys.OrderBy(k => k.Id).SequenceEqual(completed.OrderBy(k => k.Id))
                        ),
                        It.IsAny<IReadOnlyCollection<DownloadTaskKey>>(),
                        CancellationToken
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());

        var result = byServer
            ? await new ClearCompletedDownloadTasksByServerIdCommandHandler(db).ExecuteAsync(
                new ClearCompletedDownloadTasksByServerIdCommand(serverId),
                CancellationToken
            )
            : await TestHandlerExecuteAsync<int>(
                new ClearCompletedDownloadTasksByDownloadTaskKeyCommand(roots.Select(x => x.ToKey()).ToList())
            );

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBe(byServer ? 4 : 0);
        using var after = IDbContext;
        var survivors = await after.GetAllDownloadTasksByServerAsync(cancellationToken: CancellationToken);
        survivors
            .Flatten(x => x.Children)
            .Select(x => x.ToKey())
            .OrderBy(x => x.Id)
            .ShouldBe(retained.OrderBy(x => x.Id));
        foreach (var root in survivors)
            (await after.GetDownloadStatusAsync(root.GetDownloadableChildTaskKeys().Single())).ShouldBe(
                DownloadStatus.Moving
            );
        dispatcher.Verify();
        dispatcher.VerifyNoOtherCalls();
    }
}
