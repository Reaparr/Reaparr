namespace Reaparr.Application.UnitTests;

public class GetMusicDownloadPreviewCommandUnitTests : BaseCommandUnitTest<GetMusicDownloadPreviewCommand>
{
    [Test]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    public async Task ShouldReturnTypedAncestorsAndSelectedDescendants_WhenMusicIsRequested(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(62801, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 2;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 2;
        });
        var artist = await IDbContext
            .PlexMusicArtists.Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
                    .ThenInclude(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        artist.Albums.Count.ShouldBe(2);
        artist.Albums.ShouldAllBe(x => x.Tracks.Count == 2);
        var album = artist.Albums.OrderBy(x => x.Id).First();
        var track = album.Tracks.OrderBy(x => x.Id).First();
        var expectedAlbums = artist.Albums.Where(x => type == PlexMediaType.MusicArtist || x.Id == album.Id).ToList();
        var expectedTracks = expectedAlbums
            .SelectMany(x => x.Tracks)
            .Where(x => type != PlexMediaType.MusicTrack || x.Id == track.Id)
            .ToList();
        var id = type switch
        {
            PlexMediaType.MusicArtist => artist.Id,
            PlexMediaType.MusicAlbum => album.Id,
            _ => track.Id,
        };
        var query = new GetMusicDownloadPreviewCommand([
            new DownloadMediaDTO
            {
                Type = type,
                SelectionKind = null,
                PlexServerId = artist.PlexServerId,
                PlexLibraryId = artist.PlexLibraryId,
                MediaIds = [id],
                Qualities = [],
            },
        ]);

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(query);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var previewArtist = result.Value.Single();
        (
            previewArtist.Id,
            previewArtist.Title,
            previewArtist.MediaType,
            previewArtist.ChildCount,
            previewArtist.Size
        ).ShouldBe(
            (
                artist.Id,
                artist.Title,
                PlexMediaType.MusicArtist,
                expectedAlbums.Count,
                expectedTracks.Sum(x => x.MediaSize)
            )
        );
        previewArtist.Children.Select(x => x.Id).Order().ShouldBe(expectedAlbums.Select(x => x.Id).Order());
        foreach (var expectedAlbum in expectedAlbums)
        {
            var tracks = expectedTracks.Where(x => x.PlexAlbumId == expectedAlbum.Id).OrderBy(x => x.Id).ToList();
            var shown = previewArtist.Children.Single(x => x.Id == expectedAlbum.Id);
            (shown.Title, shown.MediaType, shown.ArtistId, shown.ChildCount, shown.Size).ShouldBe(
                (expectedAlbum.Title, PlexMediaType.MusicAlbum, artist.Id, tracks.Count, tracks.Sum(x => x.MediaSize))
            );
            shown
                .Children.OrderBy(x => x.Id)
                .Select(x => (x.Id, x.Title, x.MediaType, x.ArtistId, x.AlbumId, x.Size, x.ChildCount))
                .ShouldBe(
                    tracks.Select(x =>
                        (x.Id, x.Title, PlexMediaType.MusicTrack, artist.Id, expectedAlbum.Id, x.MediaSize, 1)
                    )
                );
            shown
                .Children.OrderBy(x => x.Id)
                .Select(x => x.Qualities.Single())
                .Select(x => (x.MediaId, x.DataId, x.AudioQuality))
                .ShouldBe(
                    tracks.Select(x => (x.Id, x.MediaDataList.Single().Id, x.MediaDataList.Single().AudioQuality))
                );
        }
    }

    [Test]
    [Arguments("automatic")]
    [Arguments("stale")]
    [Arguments("explicit")]
    [Arguments("album")]
    [Arguments("incomparable")]
    public async Task ShouldPreviewOnlyTheQueuedOriginal_WhenTrackVersionsCompete(string selection)
    {
        // Arrange
        await SetupDatabase(62821, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        using var db = IDbContext;
        var track = await db.PlexMusicTracks.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var original = track.MediaDataList.Single();
        var alternate = FakeData
            .GetPlexMusicTrackMediaData(new Seed(62822))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexTrackId, _ => track.Id)
            .RuleFor(x => x.PlexServerId, _ => track.PlexServerId)
            .RuleFor(x => x.PlexLibraryId, _ => track.PlexLibraryId)
            .RuleFor(x => x.PlexApiRatingKey, _ => track.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => original.PlexApiMediaId + 1)
            .RuleFor(x => x.AudioBitDepth, _ => 24)
            .RuleFor(x => x.AudioSampleRateHz, _ => 96_000)
            .RuleFor(x => x.AudioChannels, _ => selection == "incomparable" ? 6 : 2)
            .RuleFor(x => x.AudioChannelLayout, _ => selection == "incomparable" ? "5.1" : "stereo")
            .RuleFor(x => x.AudioQuality, _ => AudioQuality.FLAC_24Bit_96kHz)
            .RuleFor(x => x.Size, _ => 3000L)
            .Generate();
        var secondPart = FakeData
            .GetPlexMusicTrackMediaData(new Seed(62823))
            .RuleFor(x => x.Id, _ => 0)
            .RuleFor(x => x.PlexTrackId, _ => track.Id)
            .RuleFor(x => x.PlexServerId, _ => track.PlexServerId)
            .RuleFor(x => x.PlexLibraryId, _ => track.PlexLibraryId)
            .RuleFor(x => x.PlexApiRatingKey, _ => track.PlexApiRatingKey)
            .RuleFor(x => x.PlexApiMediaId, _ => original.PlexApiMediaId)
            .RuleFor(x => x.PlexApiPartId, _ => original.PlexApiPartId + 1)
            .RuleFor(x => x.PartIndex, _ => 1)
            .RuleFor(x => x.Size, _ => 1100L)
            .Generate();
        db.PlexMusicTrackData.AddRange(alternate, secondPart);
        await db.SaveChangesAsync(CancellationToken);
        (await db.PlexMusicTrackData.Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(
            [original.Id, alternate.Id, secondPart.Id],
            ignoreOrder: true
        );
        var selector = new PlexMediaQualityDTO
        {
            MediaId = track.Id,
            DataId = selection == "stale" ? int.MaxValue : secondPart.Id,
            MediaDataType = PlexMediaType.MusicTrack,
            VideoQuality = VideoQuality.None,
        };
        var album = new DownloadMediaDTO
        {
            Type = PlexMediaType.MusicAlbum,
            SelectionKind = null,
            PlexServerId = track.PlexServerId,
            PlexLibraryId = track.PlexLibraryId,
            MediaIds = [track.PlexAlbumId],
            Qualities = selection == "album" ? [selector] : [],
        };
        var direct = album with
        {
            Type = PlexMediaType.MusicTrack,
            MediaIds = [track.Id],
            Qualities = selection is "stale" or "explicit" ? [selector, selector with { DataId = original.Id }] : [],
        };
        var command = new GetMusicDownloadPreviewCommand(selection == "album" ? [album] : [direct, album]);
        var multipart = selection is "explicit" or "incomparable";
        var size = multipart ? original.Size + secondPart.Size : alternate.Size;
        var selected = selection switch
        {
            "explicit" => secondPart,
            "incomparable" => original,
            _ => alternate,
        };
        var quality = selection == "incomparable" ? AudioQuality.Unknown : selected.AudioQuality;

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var preview = result.Value.ToList();
        var artist = preview.Single();
        var shownAlbum = artist.Children.Single();
        var shownTrack = shownAlbum.Children.Single();
        (artist.ChildCount, shownAlbum.ChildCount, shownTrack.ChildCount).ShouldBe((1, 1, multipart ? 2 : 1));
        (preview.ToDTO().TotalSize, artist.Size, shownAlbum.Size, shownTrack.Size).ShouldBe((size, size, size, size));
        (shownAlbum.Id, shownTrack.Id).ShouldBe((track.PlexAlbumId, track.Id));
        var shown = shownTrack.Qualities.Single();
        (shown.MediaId, shown.DataId, shown.AudioQuality, shown.VideoQuality, shown.MediaDataType).ShouldBe(
            (track.Id, selected.Id, quality, VideoQuality.None, PlexMediaType.MusicTrack)
        );
        (await db.DownloadTaskMusicArtists.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldOmitEmptyMusicBranches_WhenTracksHaveNoParts(bool keepOneTrack)
    {
        // Arrange
        await SetupDatabase(62824, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 2;
        });
        using var db = IDbContext;
        var artist = await db.PlexMusicArtists.SingleAsync(CancellationToken);
        var tracks = await db.PlexMusicTracks.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        tracks.Count.ShouldBe(4);
        var retained = tracks[0];
        var removed = await db
            .PlexMusicTrackData.Where(x => !keepOneTrack || x.PlexTrackId != retained.Id)
            .ExecuteDeleteAsync(CancellationToken);
        removed.ShouldBe(keepOneTrack ? 3 : 4);
        var request = new GetMusicDownloadPreviewCommand([
            new DownloadMediaDTO
            {
                Type = PlexMediaType.MusicArtist,
                SelectionKind = null,
                PlexServerId = artist.PlexServerId,
                PlexLibraryId = artist.PlexLibraryId,
                MediaIds = [artist.Id],
                Qualities = [],
            },
        ]);

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(request);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        if (!keepOneTrack)
        {
            result.Value.ShouldBeEmpty();
            return;
        }
        var root = result.Value.Single();
        var album = root.Children.Single();
        var track = album.Children.Single();
        (root.Id, album.Id, track.Id).ShouldBe((artist.Id, retained.PlexAlbumId, retained.Id));
        (root.ChildCount, album.ChildCount, track.ChildCount).ShouldBe((1, 1, 1));
        (root.Size, album.Size, track.Size).ShouldBe((retained.MediaSize, retained.MediaSize, retained.MediaSize));
    }

    [Test]
    [Arguments(DownloadStatus.Queued, PlexMediaType.MusicArtist)]
    [Arguments(DownloadStatus.Completed, PlexMediaType.MusicArtist)]
    [Arguments(DownloadStatus.Queued, PlexMediaType.MusicAlbum)]
    [Arguments(DownloadStatus.Completed, PlexMediaType.MusicAlbum)]
    [Arguments(DownloadStatus.Queued, PlexMediaType.MusicTrack)]
    [Arguments(DownloadStatus.Completed, PlexMediaType.MusicTrack)]
    public async Task ShouldPreviewSelectedMusic_WhenMatchingDownloadTaskAlreadyExists(
        DownloadStatus status,
        PlexMediaType selectionType
    )
    {
        // Arrange
        await SetupDatabase(62813, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var artist = await dbContext
            .PlexMusicArtists.Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
                    .ThenInclude(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var album = artist.Albums.Single();
        var track = album.Tracks.Single();
        var selectedId = selectionType switch
        {
            PlexMediaType.MusicArtist => artist.Id,
            PlexMediaType.MusicAlbum => album.Id,
            _ => track.Id,
        };
        var selection = new DownloadMediaDTO
        {
            Type = selectionType,
            SelectionKind = null,
            PlexServerId = track.PlexServerId,
            PlexLibraryId = track.PlexLibraryId,
            MediaIds = [selectedId],
            Qualities = [],
        };
        var creator = Mock.Create<GenerateDownloadTaskMusicTracksCommandHandler>();
        var created = await creator.ExecuteAsync(
            new GenerateDownloadTaskMusicTracksCommand([
                new DownloadMediaDTO
                {
                    Type = PlexMediaType.MusicTrack,
                    SelectionKind = null,
                    PlexServerId = track.PlexServerId,
                    PlexLibraryId = track.PlexLibraryId,
                    MediaIds = [track.Id],
                    Qualities = [],
                },
            ]),
            CancellationToken
        );
        created.IsSuccess.ShouldBeTrue();
        created.Errors.Count.ShouldBe(0);
        var artistTask = await dbContext
            .DownloadTaskMusicArtists.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .SingleAsync(CancellationToken);
        created.Value.ShouldBe(
            new DownloadTaskCreationReport { MusicTracks = 1 } with
            {
                RootTaskIds = created.Value.RootTaskIds,
            }
        );
        created.Value.RootTaskIds.ShouldBe([artistTask.Id]);
        var albumTask = artistTask.Children.Single();
        var trackTask = albumTask.Children.Single();
        var fileTask = trackTask.Children.Single();
        var data = track.MediaDataList.Single();
        artistTask.PlexApiRatingKey.ShouldBe(artist.PlexApiRatingKey);
        albumTask.PlexApiRatingKey.ShouldBe(album.PlexApiRatingKey);
        trackTask.PlexApiRatingKey.ShouldBe(track.PlexApiRatingKey);
        fileTask.PlexApiMediaId.ShouldBe(data.PlexApiMediaId);
        artistTask.DownloadStatus = status;
        albumTask.DownloadStatus = status;
        trackTask.DownloadStatus = status;
        fileTask.DownloadStatus = status;
        await dbContext.SaveChangesAsync(CancellationToken);
        (
            await dbContext.DownloadTaskMusicArtists.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)
        ).ShouldBe(status);
        (await dbContext.DownloadTaskMusicAlbums.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)).ShouldBe(
            status
        );
        (await dbContext.DownloadTaskMusicTracks.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)).ShouldBe(
            status
        );
        (
            await dbContext.DownloadTaskMusicTrackFiles.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)
        ).ShouldBe(status);
        var expectedSize = track.MediaDataList.Sum(x => x.Size);
        var expectedPartCount = track.MediaDataList.Count;

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(
            new GetMusicDownloadPreviewCommand([selection])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var artistPreview = result.Value.Single();
        artistPreview.Id.ShouldBe(artist.Id);
        artistPreview.Title.ShouldBe(artist.Title);
        artistPreview.MediaType.ShouldBe(PlexMediaType.MusicArtist);
        artistPreview.ChildCount.ShouldBe(1);
        artistPreview.Size.ShouldBe(expectedSize);
        artistPreview
            .Children.Select(x => (x.Id, x.Title, x.MediaType, x.ChildCount, x.Size))
            .ShouldBe([(album.Id, album.Title, PlexMediaType.MusicAlbum, 1, expectedSize)]);
        var albumPreview = artistPreview.Children.Single();
        albumPreview
            .Children.Select(x => (x.Id, x.Title, x.MediaType, x.ChildCount, x.Size))
            .ShouldBe([(track.Id, track.Title, PlexMediaType.MusicTrack, expectedPartCount, expectedSize)]);
        var trackPreview = albumPreview.Children.Single();
        trackPreview
            .Qualities.Select(x => (x.MediaId, x.DataId, x.MediaDataType, x.VideoQuality, x.AudioQuality))
            .ShouldBe([(track.Id, data.Id, PlexMediaType.MusicTrack, VideoQuality.None, data.AudioQuality)]);
    }
}
