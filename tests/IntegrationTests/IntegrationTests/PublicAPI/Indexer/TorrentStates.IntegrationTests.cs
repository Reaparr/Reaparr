using System.Net.Http.Headers;
using System.Text.Json;
using Reaparr.FileSystem.Contracts;

namespace Reaparr.IntegrationTests;

public class TorrentStatesIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(IntegrationType.Radarr, true)]
    [Arguments(IntegrationType.Radarr, false)]
    [Arguments(IntegrationType.Sonarr, true)]
    [Arguments(IntegrationType.Sonarr, false)]
    public async Task ShouldHonorDeleteFiles_WhenTheMovePublishesDuringTorrentRemoval(
        IntegrationType type,
        bool deleteFiles
    )
    {
        // Arrange
        var movie = type == IntegrationType.Radarr;
        var moves = new Mock<IMoveDownloadFileScheduler>();
        using var container = await CreateContainer(new Seed(8688), config =>
        {
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.MovieDownloadTasksCount = movie ? 2 : 0;
                x.TvShowDownloadTasksCount = movie ? 0 : 2;
                x.TvShowSeasonDownloadTasksCount = movie ? 0 : 1;
                x.TvShowEpisodeDownloadTasksCount = movie ? 0 : 1;
                x.RadarrIntegrationCount = movie ? 1 : 0;
                x.SonarrIntegrationCount = movie ? 0 : 1;
            };
            config.OverrideServices = builder =>
                builder.RegisterInstance(moves.Object).As<IMoveDownloadFileScheduler>();
        });
        using var db = container.DbContext;
        var owner = movie
            ? await db.RadarrIntegrations.Select(x => new { x.Id, x.QBittorrentApiKey }).SingleAsync(CancellationToken)
            : await db.SonarrIntegrations.Select(x => new { x.Id, x.QBittorrentApiKey }).SingleAsync(CancellationToken);
        await db.PlexServers.ExecuteUpdateAsync(
            x => x.SetProperty(s => s.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        DownloadTaskFileBase[] files = movie
            ? await db.DownloadTaskMovieFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken)
            : await db.DownloadTaskTvShowEpisodeFile.AsTracking().OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        files.Length.ShouldBe(2);
        var target = files[0];
        var sibling = files[1];
        var fs = container.Resolve<IFileSystem>();
        foreach (var file in files)
        {
            file.RadarrIntegrationId = movie ? owner.Id : null;
            file.SonarrIntegrationId = movie ? null : owner.Id;
            file.DownloadStatus = file == target ? DownloadStatus.Moving : DownloadStatus.Paused;
            file.DataTotal = file.DataReceived = 4;
            file.FileName = file == target ? "release.mkv" : "sibling.mkv";
            db.Entry(file)
                .CurrentValues.SetValues(
                    new
                    {
                        HashId = file == target ? new string('a', 40) : new string('b', 40),
                        DirectoryMeta = file.DirectoryMeta with
                        {
                            DownloadRootPath = container.PathProvider.DefaultDownloadsDestinationFolder,
                            MovieFolder = "Film",
                            TvShowFolder = "Series",
                            SeasonFolder = "Season 1",
                            KeepCompletedInDownloadFolder = true,
                        },
                    }
                );
        }
        await db.SaveChangesAsync(CancellationToken);
        sibling.DownloadDirectory.ShouldBe(target.DownloadDirectory);
        fs.Directory.CreateDirectory(target.DownloadDirectory);
        byte[] bytes = [1, 3, 5, 7];
        byte[] untouched = [2, 4, 6, 8];
        await fs.File.WriteAllBytesAsync(target.DownloadFilePath, bytes, CancellationToken);
        await fs.File.WriteAllBytesAsync(sibling.DownloadFilePath, untouched, CancellationToken);
        var published = target.DownloadFilePath.RemoveReapTempSuffix();
        fs.File.Exists(published).ShouldBeFalse();
        var key = target.ToKey();
        var contextFactory = container.Resolve<IReaparrDbContextFactory>();
        moves.Setup(x => x.IsDownloadFileMoving(key, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        moves
            .Setup(x => x.StopMoveDownloadFileJob(key, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                fs.File.Move(target.DownloadFilePath, published);
                using var writer = await contextFactory.CreateAsync();
                (await writer.SetDownloadStatus(key, DownloadStatus.MoveFinished, DownloadStatus.Moving)).ShouldBe(1);
                return Result.Ok();
            });
        using var client = container.GetApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owner.QBittorrentApiKey);
        using var request = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["hashes"] = target.HashId!,
                ["deleteFiles"] = deleteFiles ? "true" : "false",
            }
        );

        // Act
        using var response = await client.PostAsync(
            $"/api/public/integrations/{owner.Id}/download-client/api/v2/torrents/delete",
            request,
            CancellationToken
        );

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Ok.");
        moves.Verify(x => x.StopMoveDownloadFileJob(key, It.IsAny<CancellationToken>()), Times.Once());
        moves.Verify(x => x.StopMoveDownloadFileJob(sibling.ToKey(), It.IsAny<CancellationToken>()), Times.Never());
        fs.File.Exists(target.DownloadFilePath).ShouldBeFalse();
        if (deleteFiles)
            fs.File.Exists(published).ShouldBeFalse();
        else
            (await fs.File.ReadAllBytesAsync(published, CancellationToken)).ShouldBe(bytes);
        (await fs.File.ReadAllBytesAsync(sibling.DownloadFilePath, CancellationToken)).ShouldBe(untouched);
        using var after = container.DbContext;
        DownloadTaskFileBase remaining = movie
            ? await after.DownloadTaskMovieFile.SingleAsync(CancellationToken)
            : await after.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        (
            remaining.ToKey(),
            remaining.ToParentKey(),
            remaining.HashId,
            remaining.DownloadStatus,
            remaining.DataReceived
        ).ShouldBe((sibling.ToKey(), sibling.ToParentKey(), sibling.HashId, DownloadStatus.Paused, 4L));
    }

    [Test]
    [Arguments(IntegrationType.Radarr, false)]
    [Arguments(IntegrationType.Radarr, true)]
    [Arguments(IntegrationType.Sonarr, false)]
    [Arguments(IntegrationType.Sonarr, true)]
    public async Task ShouldReturnExactWireStatesForOwnedFilesAndPreserveForeignTasks(
        IntegrationType type,
        bool shorten
    )
    {
        // Arrange
        (DownloadStatus Status, string WireState)[] states =
        [
            (DownloadStatus.AuthError, "error"),
            (DownloadStatus.StorageError, "error"),
            (DownloadStatus.SourceUnavailable, "error"),
            (DownloadStatus.DownloadClientError, "error"),
            (DownloadStatus.IntegrityError, "error"),
            (DownloadStatus.Restarting, "queuedDL"),
            (DownloadStatus.Downloading, "downloading"),
            (DownloadStatus.Queued, "queuedDL"),
            (DownloadStatus.Moving, "moving"),
            (DownloadStatus.Paused, "pausedDL"),
            (DownloadStatus.Completed, "pausedUP"),
            (DownloadStatus.Unknown, "stalledDL"),
        ];
        var isMovie = type == IntegrationType.Radarr;
        using var container = await CreateContainer(new Seed(8638), config =>
        {
            config.DatabaseOptions = database =>
            {
                database.PlexServerCount = 1;
                database.MovieDownloadTasksCount = isMovie ? states.Length + 1 : 0;
                database.TvShowDownloadTasksCount = isMovie ? 0 : states.Length + 1;
                database.TvShowSeasonDownloadTasksCount = isMovie ? 0 : 1;
                database.TvShowEpisodeDownloadTasksCount = isMovie ? 0 : 1;
                database.RadarrIntegrationCount = isMovie ? 2 : 0;
                database.SonarrIntegrationCount = isMovie ? 0 : 2;
            };
        });
        var dbContext = container.DbContext;
        var ownerIds = isMovie
            ? await dbContext.RadarrIntegrations.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)
            : await dbContext.SonarrIntegrations.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        ownerIds.Count.ShouldBe(2);
        var integrationId = ownerIds[0];
        var apiKey = isMovie
            ? await dbContext
                .RadarrIntegrations.Where(x => x.Id == integrationId)
                .Select(x => x.QBittorrentApiKey)
                .SingleAsync(CancellationToken)
            : await dbContext
                .SonarrIntegrations.Where(x => x.Id == integrationId)
                .Select(x => x.QBittorrentApiKey)
                .SingleAsync(CancellationToken);
        var category = isMovie
            ? await dbContext
                .RadarrIntegrations.Where(x => x.Id == integrationId)
                .Select(x => x.Category)
                .SingleAsync(CancellationToken)
            : await dbContext
                .SonarrIntegrations.Where(x => x.Id == integrationId)
                .Select(x => x.Category)
                .SingleAsync(CancellationToken);
        var files = new List<DownloadTaskFileBase>();
        if (isMovie)
        {
            var roots = await dbContext
                .DownloadTaskMovie.AsTracking()
                .Include(x => x.Children)
                .OrderBy(x => x.Id)
                .ToListAsync(CancellationToken);
            foreach (var root in roots)
            {
                var owner = files.Count == states.Length ? ownerIds[1] : integrationId;
                root.RadarrIntegrationId = owner;
                var file = root.Children.Single();
                file.RadarrIntegrationId = owner;
                files.Add(file);
            }
        }
        else
        {
            var roots = await dbContext
                .DownloadTaskTvShow.AsTracking()
                .IncludeAll()
                .OrderBy(x => x.Id)
                .ToListAsync(CancellationToken);
            foreach (var root in roots)
            {
                var owner = files.Count == states.Length ? ownerIds[1] : integrationId;
                var season = root.Children.Single();
                var episode = season.Children.Single();
                var file = episode.Children.Single();
                foreach (var node in new DownloadTaskBase[] { root, season, episode, file })
                    node.SonarrIntegrationId = owner;
                files.Add(file);
            }
        }
        files.Count.ShouldBe(states.Length + 1);
        for (var index = 0; index < files.Count; index++)
        {
            dbContext.Entry(files[index]).CurrentValues.SetValues(new { HashId = $"{index + 1:x40}" });
            files[index].DownloadStatus = index < states.Length ? states[index].Status : DownloadStatus.StorageError;
        }
        var completed = files.Single(x =>
            x.DownloadStatus == DownloadStatus.Completed
            && (x.RadarrIntegrationId ?? x.SonarrIntegrationId) == integrationId
        );
        completed.DirectoryMeta.KeepCompletedInDownloadFolder = true;
        completed.FileName = shorten ? new string(isMovie ? 'x' : '界', isMovie ? 250 : 100) + ".mkv" : "release.mkv";
        byte[] content = [1, 3, 5, 7];
        completed.DataTotal = completed.DataReceived = content.Length;
        completed.DownloadStatus = DownloadStatus.DownloadFinished;
        dbContext.Entry(completed).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.PlexServers.ExecuteUpdateAsync(
            update =>
                update.SetProperty(server => server.IsEnabled, true).SetProperty(server => server.OwnedOverride, false),
            CancellationToken
        );
        var fs = container.Resolve<IFileSystem>();
        Path.GetFullPath(completed.DownloadFilePath)
            .ShouldStartWith(container.TestFileSystemRootPath + Path.DirectorySeparatorChar);
        fs.Directory.CreateDirectory(completed.DownloadDirectory);
        await fs.File.WriteAllBytesAsync(completed.DownloadFilePath, content, CancellationToken);
        var start = await container.MoveDownloadFileScheduler.StartMoveDownloadFileJob(
            completed.ToKey(),
            CancellationToken
        );
        start.IsSuccess.ShouldBeTrue();
        await container.BackgroundJobScheduler.AwaitScheduler(CancellationToken);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (
                container.MockDownloadHubService.DownloadPatchList.TryTake(out var patch, 100, CancellationToken)
                && patch.Upserts.Any(x => x.Id == completed.Id && x.Status == DownloadStatus.Completed)
            )
                break;
        }
        await dbContext.Entry(completed).ReloadAsync(CancellationToken);
        completed.DownloadStatus.ShouldBe(DownloadStatus.Completed);
        var before = files
            .OrderBy(file => file.Id)
            .Select(file =>
                (
                    file.Id,
                    ParentId: file.ToParentKey()!.Id,
                    file.HashId,
                    file.DownloadStatus,
                    file.SonarrIntegrationId,
                    file.RadarrIntegrationId
                )
            )
            .ToArray();
        using var client = container.GetApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        // Act
        using var response = await client.GetAsync(
            $"/api/public/integrations/{integrationId}/download-client/api/v2/torrents/info?hashes=all",
            CancellationToken
        );

        // Assert — inspect actual qBittorrent JSON names/values, not an internal mapper call.
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        var returned = document
            .RootElement.EnumerateArray()
            .Select(item =>
                (
                    Hash: item.GetProperty("hash").GetString(),
                    State: item.GetProperty("state").GetString(),
                    Category: item.GetProperty("category").GetString(),
                    RatioLimit: item.GetProperty("ratio_limit").GetSingle()
                )
            )
            .OrderBy(item => item.Hash)
            .ToArray();
        returned.ShouldBe(
            states
                .Select(
                    (state, index) =>
                        (
                            Hash: files[index].HashId,
                            State: (string?)state.WireState,
                            Category: (string?)category,
                            RatioLimit: state.Status == DownloadStatus.Completed ? 0f : -2f
                        )
                )
                .OrderBy(item => item.Hash)
                .ToArray()
        );
        var retained = completed.DownloadFilePath.RemoveReapTempSuffix();
        (Path.GetFileName(retained) != completed.FileName).ShouldBe(shorten);
        (await fs.File.ReadAllBytesAsync(retained, CancellationToken)).ShouldBe(content);
        fs.File.Exists(completed.DownloadFilePath).ShouldBeFalse();
        var info = document
            .RootElement.EnumerateArray()
            .Single(x => x.GetProperty("hash").GetString() == completed.HashId);
        info.GetProperty("name").GetString().ShouldBe(completed.FileName);
        info.GetProperty("save_path").GetString().ShouldBe(completed.DownloadDirectory);
        info.GetProperty("content_path").GetString().ShouldBe(retained);
        var listing = await client.GetStringAsync(
            $"/api/public/integrations/{integrationId}/download-client/api/v2/torrents/files?hash={completed.HashId}",
            CancellationToken
        );
        using var entries = JsonDocument.Parse(listing);
        entries
            .RootElement.EnumerateArray()
            .Single()
            .GetProperty("name")
            .GetString()
            .ShouldBe(Path.GetRelativePath(completed.DirectoryMeta.DownloadRootPath, retained).Replace('\\', '/'));
        using var afterContext = container.DbContext;
        IEnumerable<DownloadTaskFileBase> afterFiles = isMovie
            ? await afterContext.DownloadTaskMovieFile.OrderBy(file => file.Id).ToListAsync(CancellationToken)
            : await afterContext.DownloadTaskTvShowEpisodeFile.OrderBy(file => file.Id).ToListAsync(CancellationToken);
        afterFiles
            .Select(file =>
                (
                    file.Id,
                    ParentId: file.ToParentKey()!.Id,
                    file.HashId,
                    file.DownloadStatus,
                    file.SonarrIntegrationId,
                    file.RadarrIntegrationId
                )
            )
            .ShouldBe(before);
    }
}
