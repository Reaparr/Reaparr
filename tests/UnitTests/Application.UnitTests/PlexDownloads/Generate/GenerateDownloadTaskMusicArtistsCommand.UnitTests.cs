using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class GenerateDownloadTaskMusicArtistsCommandUnitTests
    : BaseCommandUnitTest<GenerateDownloadTaskMusicArtistsCommand>
{
    [Test]
    [Arguments(1)]
    [Arguments(8)]
    public async Task ShouldCheckExistingArtistsOnceAndForwardAllAlbums_WhenGeneratingAGroup(int count)
    {
        // Arrange
        await SetupDatabase(62624, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = count;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        using var db = IDbContext;
        var artists = await db
            .PlexMusicArtists.Include(x => x.Albums)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var existing = artists[0].MapToDownloadTask(null);
        db.DownloadTaskMusicArtists.Add(existing);
        await db.SaveChangesAsync(CancellationToken);
        var reads = new List<string>();
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(db.DatabaseName, SqliteOpenMode.Memory);
        options
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .LogTo(reads.Add, [RelationalEventId.CommandExecuted]);
        var databaseName = db.DatabaseName;
        SetupDependencies(builder =>
            builder
                .Register(c => new ReaparrDbContext(
                    options.Options,
                    c.Resolve<ILogger>(),
                    c.Resolve<IPathProvider>(),
                    c.Resolve<IAppRuntimeInfo>(),
                    databaseName
                ))
                .As<IReaparrDbContext>()
                .SingleInstance()
        );
        GenerateDownloadTaskMusicAlbumsCommand? forwarded = null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMusicAlbumsCommand>(), CancellationToken))
            .Callback<ICommand<Result<DownloadTaskCreationReport>>, CancellationToken>(
                (cmd, _) => forwarded = (GenerateDownloadTaskMusicAlbumsCommand)cmd
            )
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()));
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicArtist,
            PlexLibraryId = artists[0].PlexLibraryId,
            PlexServerId = artists[0].PlexServerId,
            MediaIds = artists.Select(x => x.Id).ToList(),
            SelectionKind = null,
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicArtistsCommand([selection])
        );

        // Assert
        reads.Count(sql => sql.Contains("FROM \"DownloadTaskMusicArtists\"", StringComparison.Ordinal)).ShouldBe(1);
        result.Value.MusicArtists.ShouldBe(count - 1);
        var roots = await db.DownloadTaskMusicArtists.OrderBy(x => x.PlexApiRatingKey).ToListAsync(CancellationToken);
        roots.Select(x => x.PlexApiRatingKey).ShouldBe(artists.Select(x => x.PlexApiRatingKey).Order());
        roots.Single(x => x.PlexApiRatingKey == existing.PlexApiRatingKey).Id.ShouldBe(existing.Id);
        result.Value.RootTaskIds.Order().ShouldBe(roots.Select(x => x.Id).Order());
        forwarded
            .ShouldNotBeNull()
            .Request.DownloadMedias.SelectMany(x => x.MediaIds)
            .Order()
            .ShouldBe(artists.SelectMany(x => x.Albums).Select(x => x.Id).Order());
    }

    [Test]
    public async Task ShouldCreateArtistAndForwardAlbumsWithDescendantChoices_WhenArtistIsSelected()
    {
        // Arrange
        await SetupDatabase(62601, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var artist = await IDbContext
            .PlexMusicArtists.Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
            .SingleAsync(CancellationToken);
        var album = artist.Albums.Single();
        var track = album.Tracks.Single();
        var inherited = new PlexMediaQualityDTO
        {
            MediaId = track.Id,
            DataId = 101,
            MediaDataType = PlexMediaType.MusicTrack,
            VideoQuality = VideoQuality.Unknown,
        };
        var direct = inherited with { DataId = 202 };
        GenerateDownloadTaskMusicAlbumsCommand? forwarded = null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskMusicAlbumsCommand>(), It.IsAny<CancellationToken>()))
            .Callback<ICommand<Result<DownloadTaskCreationReport>>, CancellationToken>(
                (value, _) => forwarded = (GenerateDownloadTaskMusicAlbumsCommand)value
            )
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport { MusicAlbums = 1, MusicTracks = 1 }))
            .Verifiable(Times.Once());
        var request = new CreateDownloadTasksRequest(
            [
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicArtist,
                    SelectionKind = null,
                    PlexServerId = artist.PlexServerId,
                    PlexLibraryId = artist.PlexLibraryId,
                    MediaIds = [artist.Id],
                    Qualities = [inherited],
                    KeepCompletedInDownloadFolder = true,
                },
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicTrack,
                    SelectionKind = null,
                    PlexServerId = track.PlexServerId,
                    PlexLibraryId = track.PlexLibraryId,
                    MediaIds = [track.Id],
                    Qualities = [direct],
                },
            ],
            destinationFolderPathId: 7,
            customDestinationFolderPath: "/music"
        );

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicArtistsCommand(request)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.MusicArtists.ShouldBe(1);
        result.Value.MusicAlbums.ShouldBe(1);
        result.Value.MusicTracks.ShouldBe(1);
        result.Value.Total.ShouldBe(3);
        var task = await IDbContext.DownloadTaskMusicArtists.SingleAsync(CancellationToken);
        result.Value.RootTaskIds.ShouldBe([task.Id]);
        (task.PlexApiRatingKey, task.PlexServerId, task.PlexLibraryId).ShouldBe(
            (artist.PlexApiRatingKey, artist.PlexServerId, artist.PlexLibraryId)
        );
        forwarded.ShouldNotBeNull();
        forwarded.Request.DestinationFolderPathId.ShouldBe(7);
        forwarded.Request.CustomDestinationFolderPath.ShouldBe("/music");
        forwarded.Request.DownloadMedias.Single(x => x.Type == PlexMediaType.MusicAlbum).MediaIds.ShouldBe([album.Id]);
        forwarded.Request.DownloadMedias.Single(x => x.Type == PlexMediaType.MusicTrack).Qualities.ShouldBe([direct]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveDirectTrackPlacement_WhenArtistForwardingUsesRealAlbumAndTrackHandlers(bool partial)
    {
        // Arrange
        await SetupDatabase(62621, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var artist = await dbContext
            .PlexMusicArtists.Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
            .SingleAsync(CancellationToken);
        var album = artist.Albums.Single();
        var tracks = await dbContext
            .PlexMusicTracks.Include(x => x.MediaDataList)
            .Where(x => x.PlexAlbumId == album.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var target = tracks[0];
        var sibling = tracks[1];
        var artistSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicArtist,
            SelectionKind = null,
            PlexServerId = artist.PlexServerId,
            PlexLibraryId = artist.PlexLibraryId,
            MediaIds = [artist.Id],
            Qualities = [],
            KeepCompletedInDownloadFolder = true,
        };
        var targetSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = target.PlexServerId,
            PlexLibraryId = target.PlexLibraryId,
            MediaIds = [target.Id],
            Qualities = [],
            KeepCompletedInDownloadFolder = false,
        };
        var siblingSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicTrack,
            SelectionKind = null,
            PlexServerId = sibling.PlexServerId,
            PlexLibraryId = sibling.PlexLibraryId,
            MediaIds = [sibling.Id],
            Qualities = [],
            KeepCompletedInDownloadFolder = true,
        };
        var request = new CreateDownloadTasksRequest(
            partial ? [artistSelection] : [artistSelection, targetSelection, siblingSelection],
            destinationFolderPathId: 7,
            customDestinationFolderPath: "/artist"
        );
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(It.IsAny<ICommand<Result<DownloadTaskCreationReport>>>(), CancellationToken))
            .Returns(
                async (ICommand<Result<DownloadTaskCreationReport>> command, CancellationToken ct) =>
                {
                    using var handlerContext = IDbContext;
                    return await (
                        command switch
                        {
                            GenerateDownloadTaskMusicAlbumsCommand albumsCommand =>
                                new GenerateDownloadTaskMusicAlbumsCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext,
                                    executor.Object
                                ).ExecuteAsync(albumsCommand, ct),
                            GenerateDownloadTaskMusicTracksCommand tracksCommand =>
                                new GenerateDownloadTaskMusicTracksCommandHandler(
                                    Serilog.Log.Logger,
                                    handlerContext
                                ).ExecuteAsync(tracksCommand, ct),
                            _ => throw new InvalidOperationException($"Unexpected generator {command.GetType().Name}"),
                        }
                    );
                }
            )
            .Verifiable(Times.Exactly(partial ? 4 : 3));
        if (partial)
        {
            var initial = await executor.Object.Send(
                new GenerateDownloadTaskMusicTracksCommand([targetSelection]),
                CancellationToken
            );
            initial.IsSuccess.ShouldBeTrue();
            initial.Errors.ShouldBeEmpty();
            initial.Value.Total.ShouldBe(1);
        }
        var before = await dbContext.DownloadTaskTrackFileLogs.SingleOrDefaultAsync(CancellationToken);
        (before is not null).ShouldBe(partial);

        // Act
        var first = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicArtistsCommand(request)
        );
        var repeated = await executor.Object.Send(
            new GenerateDownloadTaskMusicTracksCommand(
                new CreateDownloadTasksRequest(
                    [targetSelection, siblingSelection],
                    destinationFolderPathId: 7,
                    customDestinationFolderPath: "/artist"
                )
            ),
            CancellationToken
        );

        // Assert
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        first.Value.MusicArtists.ShouldBe(partial ? 0 : 1);
        first.Value.MusicAlbums.ShouldBe(partial ? 0 : 1);
        first.Value.MusicTracks.ShouldBe(partial ? 1 : 2);
        first.Value.Total.ShouldBe(partial ? 1 : 4);
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.Count.ShouldBe(0);
        repeated.Value.ShouldBe(new DownloadTaskCreationReport());

        var artistTask = await dbContext.DownloadTaskMusicArtists.SingleAsync(CancellationToken);
        (artistTask.PlexApiRatingKey, artistTask.PlexServerId, artistTask.PlexLibraryId).ShouldBe(
            (artist.PlexApiRatingKey, artist.PlexServerId, artist.PlexLibraryId)
        );
        first.Value.RootTaskIds.ShouldBe([artistTask.Id]);
        var albumTask = await dbContext.DownloadTaskMusicAlbums.SingleAsync(CancellationToken);
        albumTask.ParentId.ShouldBe(artistTask.Id);

        var files = await dbContext
            .DownloadTaskMusicTrackFiles.Include(x => x.Parent)
            .OrderBy(x => x.PlexApiRatingKey)
            .ThenBy(x => x.PlexApiPartId)
            .ToListAsync(CancellationToken);
        files
            .Select(x =>
                (
                    x.Parent!.PlexApiRatingKey,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.DirectoryMeta.KeepCompletedInDownloadFolder
                )
            )
            .ShouldBe(
                new[]
                {
                    (
                        target.PlexApiRatingKey,
                        target.MediaDataList.Single().PlexApiMediaId,
                        target.MediaDataList.Single().PlexApiPartId,
                        false
                    ),
                    (
                        sibling.PlexApiRatingKey,
                        sibling.MediaDataList.Single().PlexApiMediaId,
                        sibling.MediaDataList.Single().PlexApiPartId,
                        true
                    ),
                }
                    .OrderBy(x => x.Item1)
                    .ThenBy(x => x.Item3)
            );
        files.Select(x => x.ParentId).Distinct().Count().ShouldBe(2);
        files.ShouldAllBe(x => x.Parent!.ParentId == albumTask.Id);
        var logs = await dbContext
            .DownloadTaskTrackFileLogs.OrderBy(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.Select(x =>
                (x.DownloadTaskFileId, x.DownloadTaskTrackId, x.DownloadTaskAlbumId, x.DownloadTaskArtistId, x.Status)
            )
            .ShouldBe(
                files
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.ParentId, albumTask.Id, artistTask.Id, DownloadStatus.Queued))
            );
        if (before is not null)
        {
            var original = files.Single(x => x.PlexApiRatingKey == target.PlexApiRatingKey);
            (original.Id, original.ParentId, albumTask.Id, artistTask.Id).ShouldBe(
                (
                    before.DownloadTaskFileId,
                    before.DownloadTaskTrackId,
                    before.DownloadTaskAlbumId,
                    before.DownloadTaskArtistId
                )
            );
            logs.Single(x => x.DownloadTaskFileId == original.Id).CreatedAt.ShouldBe(before.CreatedAt);
        }
        executor.Verify();
    }

    [Test]
    public async Task ShouldReportRootTaskId_WhenExistingArtistHasNoAlbums()
    {
        await SetupDatabase(62603, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 0;
        });
        var dbContext = IDbContext;
        var artist = await dbContext.PlexMusicArtists.SingleAsync(CancellationToken);
        var existingTask = artist.MapToDownloadTask(null);
        dbContext.DownloadTaskMusicArtists.Add(existingTask);
        await dbContext.SaveChangesAsync(CancellationToken);
        var result = await Mock.Create<GenerateDownloadTaskMusicArtistsCommandHandler>()
            .ExecuteAsync(
                new GenerateDownloadTaskMusicArtistsCommand(
                    new CreateDownloadTasksRequest([
                        new DownloadMediaDTO
                        {
                            Type = PlexMediaType.MusicArtist,
                            SelectionKind = null,
                            PlexServerId = artist.PlexServerId,
                            PlexLibraryId = artist.PlexLibraryId,
                            MediaIds = [artist.Id],
                            Qualities = [],
                        },
                    ])
                ),
                CancellationToken
            );
        result.IsSuccess.ShouldBeTrue();
        result.Value.MusicArtists.ShouldBe(0);
        result.Value.Total.ShouldBe(0);
        result.Value.RootTaskIds.ShouldBe([existingTask.Id]);
        (await IDbContext.DownloadTaskMusicArtists.CountAsync(CancellationToken)).ShouldBe(1);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GenerateDownloadTaskMusicAlbumsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldRejectArtistFromAnotherLibraryWithoutDispatching_WhenOwnershipMismatches()
    {
        // Arrange
        await SetupDatabase(62602, config =>
        {
            config.PlexMusicLibraryCount = 2;
            config.MusicArtistCount = 1;
        });
        var artists = await IDbContext.PlexMusicArtists.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicArtist,
            SelectionKind = null,
            PlexServerId = artists[0].PlexServerId,
            PlexLibraryId = artists[1].PlexLibraryId,
            MediaIds = [artists[0].Id],
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskMusicArtistsCommand(new CreateDownloadTasksRequest([selection]))
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        (await IDbContext.DownloadTaskMusicArtists.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GenerateDownloadTaskMusicAlbumsCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
