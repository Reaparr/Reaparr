using EFCore.BulkExtensions;

namespace Reaparr.Application;

public record SyncPlexMusicCommand(InsertMediaMetaDataCommandResponse LibraryMetadata, bool ForceMediaRefresh = false)
    : ICommand<Result<CrudMusicReport>>;

public class SyncPlexMusicCommandValidator : AbstractValidator<SyncPlexMusicCommand>
{
    public SyncPlexMusicCommandValidator()
    {
        RuleFor(x => x.LibraryMetadata).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibrary).NotNull();
        RuleFor(x => x.LibraryMetadata.PlexLibraryId).GreaterThan(0);
        RuleFor(x => x.LibraryMetadata.PlexLibrary.PlexServerId).GreaterThan(0);
        RuleForEach(x => x.LibraryMetadata.PlexLibrary.Music)
            .ChildRules(artist =>
            {
                artist.RuleFor(x => x.PlexApiRatingKey).GreaterThan(0);
                artist
                    .RuleForEach(x => x.Albums)
                    .ChildRules(album =>
                    {
                        album.RuleFor(x => x.PlexApiRatingKey).GreaterThan(0);
                        album
                            .RuleForEach(x => x.Tracks)
                            .ChildRules(track => track.RuleFor(x => x.PlexApiRatingKey).GreaterThan(0));
                    });
            });
    }
}

public class SyncPlexMusicCommandHandler : ICommandHandler<SyncPlexMusicCommand, Result<CrudMusicReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;

    public SyncPlexMusicCommandHandler(ILogger log, IReaparrDbContext dbContext)
    {
        _log = log.ForContext<SyncPlexMusicCommandHandler>();
        _dbContext = dbContext;
    }

    public async Task<Result<CrudMusicReport>> ExecuteAsync(SyncPlexMusicCommand command, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(SyncPlexMusicCommand)).LogWarning();

        var library = command.LibraryMetadata.PlexLibrary;
        var incomingArtists = library.Music.ToList();
        var incomingArtistKeys = new HashSet<int>(incomingArtists.Count);
        incomingArtists.RemoveAll(artist => !incomingArtistKeys.Add(artist.PlexApiRatingKey));
        var incomingAlbumKeys = new HashSet<int>();
        var incomingTracks = new Dictionary<int, PlexMusicTrack>();
        foreach (var artist in incomingArtists)
        {
            artist.Albums = artist.Albums.Where(album => incomingAlbumKeys.Add(album.PlexApiRatingKey)).ToList();
            foreach (var album in artist.Albums)
                album.Tracks = album
                    .Tracks.Where(track => incomingTracks.TryAdd(track.PlexApiRatingKey, track))
                    .ToList();
        }

        var artists = new List<PlexMusicArtist>();
        var albums = new List<PlexMusicAlbum>();
        var tracks = new List<PlexMusicTrack>();
        var retainedArtistKeys = new HashSet<int>();
        var retainedAlbumKeys = new HashSet<int>();
        var retainedTrackKeys = new HashSet<int>();
        void RetainArtist(PlexMusicArtist artist)
        {
            if (retainedArtistKeys.Add(artist.PlexApiRatingKey))
                artists.Add(artist);
        }
        void RetainAlbum(PlexMusicAlbum album)
        {
            if (retainedAlbumKeys.Add(album.PlexApiRatingKey))
                albums.Add(album);
        }
        void RetainTrack(PlexMusicTrack track)
        {
            if (retainedTrackKeys.Add(track.PlexApiRatingKey))
                tracks.Add(track);
        }
        var bulkConfig = new BulkConfig { BatchSize = 500 };
        var report = new CrudMusicReport();
        var result = await Result.Try(async Task<Result> () =>
        {
            var ctx = _dbContext;
            List<PlexMusicArtist> currentArtists;
            List<PlexMusicAlbum> currentAlbums;
            List<PlexMusicTrack> currentTracks;

            if (command.ForceMediaRefresh)
            {
                var currentCounts = await ctx
                    .PlexMusicArtists.AsNoTracking()
                    .Where(x => x.PlexLibraryId == library.Id)
                    .Select(x => new
                    {
                        AlbumCount = x.Albums.Count,
                        TrackCount = x.Albums.SelectMany(album => album.Tracks).Count(),
                    })
                    .ToListAsync(ct);
                report.DeletedArtists = currentCounts.Count;
                report.DeletedAlbums = currentCounts.Sum(x => x.AlbumCount);
                report.DeletedTracks = currentCounts.Sum(x => x.TrackCount);
                currentArtists = [];
                currentAlbums = [];
                currentTracks = [];
            }
            else
            {
                currentArtists = await ctx
                    .PlexMusicArtists.AsTracking()
                    .Where(x => x.PlexLibraryId == library.Id)
                    .Include(x => x.Albums)
                        .ThenInclude(x => x.Tracks)
                            .ThenInclude(x => x.MediaDataList)
                    .ToListAsync(ct);
                currentAlbums = currentArtists.SelectMany(x => x.Albums).ToList();
                currentTracks = currentAlbums.SelectMany(x => x.Tracks).ToList();
            }

            var artistByKey = currentArtists.ToDictionary(x => x.PlexApiRatingKey);
            var albumByKey = currentAlbums.ToDictionary(x => x.PlexApiRatingKey);
            var trackByKey = currentTracks.ToDictionary(x => x.PlexApiRatingKey);
            var refreshedArtists = new List<(PlexMusicArtist Incoming, PlexMusicArtist Stored)>();
            var refreshedAlbums = new List<(PlexMusicAlbum Incoming, PlexMusicAlbum Stored)>();
            var createdTracks = new List<(PlexMusicTrack Incoming, PlexMusicTrack Stored)>();
            var refreshedMediaData = new List<PlexMusicTrackMediaData>();
            var repairedAudio = new List<PlexMusicTrackMediaData>();
            var qualityAlbums = new HashSet<PlexMusicAlbum>();
            var qualityArtists = new HashSet<PlexMusicArtist>();
            var createdMediaData = new List<(PlexMusicTrackMediaData Incoming, PlexMusicTrackMediaData Stored)>();

            void RetainExistingTrack(PlexMusicTrack track)
            {
                RetainTrack(track);
                if (
                    !incomingTracks.TryGetValue(track.PlexApiRatingKey, out var incoming)
                    || incoming.ParentKey != track.ParentKey
                )
                    return;

                var album = track.PlexAlbum!;
                if (track.UpdatedAt != incoming.UpdatedAt || HasReplacedAudioFile(track, incoming))
                {
                    if (track.UpdatedAt != incoming.UpdatedAt)
                    {
                        incoming.Id = track.Id;
                        incoming.PlexAlbumId = album.Id;
                        incoming.PlexLibraryId = library.Id;
                        incoming.PlexServerId = library.PlexServerId;
                        ctx.Entry(track).CurrentValues.SetValues(incoming);
                    }
                    ReconcileTrackMedia(
                        ctx,
                        incoming,
                        track,
                        library.Id,
                        library.PlexServerId,
                        refreshedMediaData,
                        createdMediaData
                    );
                }
                else if (!RepairTrackAudio(ctx, track, incoming, repairedAudio))
                    return;

                report.UpdatedTracks++;
                qualityAlbums.Add(album);
                qualityArtists.Add(album.PlexArtist!);
            }

            foreach (var incomingArtist in incomingArtists)
            {
                artistByKey.TryGetValue(incomingArtist.PlexApiRatingKey, out var artist);
                if (artist is not null)
                    incomingArtist.Id = artist.Id;
                if (artist is not null && incomingArtist.UpdatedAt == artist.UpdatedAt)
                {
                    RetainArtist(artist);
                    foreach (var storedAlbum in artist.Albums)
                        RetainAlbum(storedAlbum);
                    foreach (var storedTrack in artist.Albums.SelectMany(x => x.Tracks))
                        RetainExistingTrack(storedTrack);
                    continue;
                }

                incomingArtist.PlexLibraryId = library.Id;
                incomingArtist.PlexServerId = library.PlexServerId;
                if (artist is null)
                {
                    artist = (PlexMusicArtist)ctx.Entry(incomingArtist).CurrentValues.ToObject();
                    ctx.Entry(artist).State = EntityState.Added;
                    report.CreatedArtists++;
                }
                else
                {
                    ctx.Entry(artist).CurrentValues.SetValues(incomingArtist);
                    report.UpdatedArtists++;
                }

                RetainArtist(artist);
                refreshedArtists.Add((incomingArtist, artist));
                foreach (var incomingAlbum in incomingArtist.Albums)
                {
                    albumByKey.TryGetValue(incomingAlbum.PlexApiRatingKey, out var album);
                    if (album is not null)
                        incomingAlbum.Id = album.Id;
                    if (album is not null && incomingAlbum.UpdatedAt == album.UpdatedAt)
                    {
                        RetainAlbum(album);
                        foreach (var storedTrack in album.Tracks)
                            RetainExistingTrack(storedTrack);
                        continue;
                    }

                    incomingAlbum.PlexArtist = incomingArtist;
                    incomingAlbum.PlexArtistId = artist.Id;
                    incomingAlbum.ParentKey = artist.PlexApiRatingKey;
                    incomingAlbum.PlexLibraryId = library.Id;
                    incomingAlbum.PlexServerId = library.PlexServerId;
                    if (album is null)
                    {
                        album = (PlexMusicAlbum)ctx.Entry(incomingAlbum).CurrentValues.ToObject();
                        album.PlexArtist = artist;
                        ctx.Entry(album).State = EntityState.Added;
                        report.CreatedAlbums++;
                    }
                    else
                    {
                        ctx.Entry(album).CurrentValues.SetValues(incomingAlbum);
                        album.PlexArtist = artist;
                        report.UpdatedAlbums++;
                    }

                    RetainAlbum(album);
                    refreshedAlbums.Add((incomingAlbum, album));
                    foreach (var incomingTrack in incomingAlbum.Tracks)
                    {
                        trackByKey.TryGetValue(incomingTrack.PlexApiRatingKey, out var track);
                        if (track is not null)
                            incomingTrack.Id = track.Id;
                        if (track is not null && incomingTrack.UpdatedAt == track.UpdatedAt)
                        {
                            RetainExistingTrack(track);
                            continue;
                        }

                        incomingTrack.PlexAlbum = incomingAlbum;
                        incomingTrack.PlexAlbumId = album.Id;
                        incomingTrack.ParentKey = album.PlexApiRatingKey;
                        incomingTrack.PlexLibraryId = library.Id;
                        incomingTrack.PlexServerId = library.PlexServerId;
                        if (track is null)
                        {
                            track = (PlexMusicTrack)ctx.Entry(incomingTrack).CurrentValues.ToObject();
                            track.PlexAlbum = album;
                            ctx.Entry(track).State = EntityState.Added;
                            createdTracks.Add((incomingTrack, track));
                            report.CreatedTracks++;
                        }
                        else
                        {
                            ctx.Entry(track).CurrentValues.SetValues(incomingTrack);
                            track.PlexAlbum = album;
                            report.UpdatedTracks++;
                        }

                        ReconcileTrackMedia(
                            ctx,
                            incomingTrack,
                            track,
                            library.Id,
                            library.PlexServerId,
                            refreshedMediaData,
                            createdMediaData
                        );
                        RetainTrack(track);
                    }
                }
            }

            // Resolve moves before severing required relationships, using each retained child's actual owner.
            var albumsByArtist = albums.GroupBy(x => x.PlexArtist!).ToDictionary(x => x.Key, x => x.ToList());
            var tracksByAlbum = tracks.GroupBy(x => x.PlexAlbum!).ToDictionary(x => x.Key, x => x.ToList());
            foreach (var (_, stored) in refreshedAlbums)
            {
                stored.Tracks = tracksByAlbum.GetValueOrDefault(stored) ?? [];
                qualityAlbums.Add(stored);
            }
            foreach (var stored in qualityAlbums)
            {
                stored.ChildCount = stored.Tracks.Count;
                stored.Duration = stored.Tracks.Sum(x => x.Duration);
                stored.MediaSize = stored.Tracks.Sum(x => x.MediaSize);
            }
            foreach (var (_, stored) in refreshedArtists)
            {
                stored.Albums = albumsByArtist.GetValueOrDefault(stored) ?? [];
                qualityArtists.Add(stored);
            }
            foreach (var stored in qualityArtists)
            {
                stored.ChildCount = stored.Albums.Count;
                stored.Duration = stored.Albums.Sum(x => x.Duration);
                stored.MediaSize = stored.Albums.Sum(x => x.MediaSize);
            }

            var artistKeys = artists.Select(x => x.PlexApiRatingKey).ToHashSet();
            var albumKeys = albums.Select(x => x.PlexApiRatingKey).ToHashSet();
            var trackKeys = tracks.Select(x => x.PlexApiRatingKey).ToHashSet();
            var deletedTracks = currentTracks.Where(x => !trackKeys.Contains(x.PlexApiRatingKey)).ToList();
            var deletedAlbums = currentAlbums.Where(x => !albumKeys.Contains(x.PlexApiRatingKey)).ToList();
            var deletedArtists = currentArtists.Where(x => !artistKeys.Contains(x.PlexApiRatingKey)).ToList();
            ctx.PlexMusicTracks.RemoveRange(deletedTracks);
            ctx.PlexMusicAlbums.RemoveRange(deletedAlbums);
            ctx.PlexMusicArtists.RemoveRange(deletedArtists);
            report.DeletedTracks += deletedTracks.Count;
            report.DeletedAlbums += deletedAlbums.Count;
            report.DeletedArtists += deletedArtists.Count;
            report.UnchangedArtists = artists.Count - report.CreatedArtists - report.UpdatedArtists;
            report.UnchangedAlbums = albums.Count - report.CreatedAlbums - report.UpdatedAlbums;
            report.UnchangedTracks = tracks.Count - report.CreatedTracks - report.UpdatedTracks;
            return await ctx.ExecuteTransactionOnceAsync(PersistMusicAsync, ct);

            async Task PersistMusicAsync(IReaparrDbContext context, CancellationToken token)
            {
                if (command.ForceMediaRefresh)
                    await context.PlexMusicArtists.Where(x => x.PlexLibraryId == library.Id).ExecuteDeleteAsync(token);
                else if (currentTracks.Count > 0)
                    await RecoverLyricsLanguagesAsync(context, library.Id, incomingTracks, token);
                await context.SaveChangesAsync(token);

                foreach (var (incoming, stored) in refreshedArtists)
                    incoming.Id = stored.Id;
                foreach (var (incoming, stored) in refreshedAlbums)
                {
                    incoming.Id = stored.Id;
                    incoming.PlexArtistId = stored.PlexArtistId;
                }

                foreach (var (incoming, stored) in createdTracks)
                {
                    incoming.Id = stored.Id;
                    incoming.PlexAlbumId = stored.PlexAlbumId;
                }
                foreach (var (incoming, stored) in createdMediaData)
                {
                    incoming.Id = stored.Id;
                    incoming.PlexTrackId = stored.PlexTrackId;
                }
                if (refreshedMediaData.Count > 0)
                    await ReconcileMusicTrackStreamsAsync(context, refreshedMediaData, token);
                if (repairedAudio.Count > 0)
                    await ReconcileMusicTrackStreamsAsync(context, repairedAudio, token, audioOnly: true);
                if (refreshedArtists.Count > 0)
                {
                    var metadataArtists = refreshedArtists.Select(x => x.Incoming).ToList();
                    await SyncArtistCountries(context, metadataArtists, command.LibraryMetadata, bulkConfig, token);
                    await SyncArtistGenres(context, metadataArtists, command.LibraryMetadata, bulkConfig, token);
                    await SyncArtistActors(context, metadataArtists, command.LibraryMetadata, bulkConfig, token);
                }
                if (refreshedAlbums.Count > 0)
                    await SyncAlbumCountries(
                        context,
                        refreshedAlbums.Select(x => x.Incoming).ToList(),
                        command.LibraryMetadata,
                        bulkConfig,
                        token
                    );
                if (qualityArtists.Count > 0 || qualityAlbums.Count > 0)
                    await PersistMusicAudioQualities(
                        context,
                        qualityArtists,
                        qualityAlbums,
                        library.Id,
                        bulkConfig,
                        token
                    );

                // Refresh library metrics for every completed authoritative snapshot, including empty no-op snapshots.
                await context.SetMusicMediaMetrics(
                    library.Id,
                    artists.Count,
                    albums.Count,
                    tracks.Count,
                    tracks.Sum(x => x.MediaSize),
                    token
                );
                if (report.ChangedItemCount > 0)
                    await context
                        .PlexLibraries.Where(x => x.Id == library.Id)
                        .ExecuteUpdateAsync(x => x.SetProperty(y => y.Outdated, true), token);
            }
        });

        if (result.IsCancelledOrFailed)
            return result.LogIfFailed();

        library.Music.AddRange(artists);
        library.Albums.AddRange(albums);
        library.Tracks.AddRange(tracks);
        _log.Here().Verbose("Synchronized Music library {PlexLibraryId}: {@Report}", library.Id, report);
        return Result.Ok(report);
    }

    private static async Task RecoverLyricsLanguagesAsync(
        IReaparrDbContext dbContext,
        int libraryId,
        IReadOnlyDictionary<int, PlexMusicTrack> incomingTracks,
        CancellationToken ct
    )
    {
        // Older imports discarded the language name, leaving both identifiers empty.
        var unidentified = await dbContext
            .PlexMusicTrackDataStreams.AsTracking()
            .Where(stream =>
                stream.StreamType == StreamType.Lyrics
                && stream.Language.LanguageCode == ""
                && stream.Language.LanguageTag == ""
                && stream.PlexMusicTrackMediaData!.PlexLibraryId == libraryId
            )
            .Select(stream => new
            {
                Stream = stream,
                stream.PlexMusicTrackMediaData!.PlexApiMediaId,
                stream.PlexMusicTrackMediaData!.PlexApiPartId,
                stream.PlexMusicTrackMediaData!.PlexTrack!.PlexApiRatingKey,
                stream.PlexMusicTrackMediaData!.PlexTrack!.UpdatedAt,
            })
            .ToListAsync(ct);
        if (unidentified.Count == 0)
            return;

        var recovered = new List<(PlexMusicTrackDataStream Stream, StreamLanguage Language)>();
        foreach (var row in unidentified)
        {
            if (!incomingTracks.TryGetValue(row.PlexApiRatingKey, out var track) || track.UpdatedAt != row.UpdatedAt)
                continue;

            var part = track.MediaDataList.FirstOrDefault(data =>
                DataKey(data) == (row.PlexApiMediaId, row.PlexApiPartId)
            );
            var language = part
                ?.Streams.FirstOrDefault(stream =>
                    stream.StreamType == StreamType.Lyrics && stream.PlexApiStreamId == row.Stream.PlexApiStreamId
                )
                ?.Language;
            if (
                language is not null
                && StreamLanguageMapper.FindByIdentifier(language.LanguageCode) is not null
                && language.LanguageCode != StreamLanguageCode.Undetermined.ToCode()
            )
                recovered.Add((row.Stream, language));
        }
        if (recovered.Count == 0)
            return;

        var ids = await dbContext.InsertOrIgnoreStreamLanguagesAsync(recovered.Select(x => x.Language), ct);
        foreach (var (stream, language) in recovered)
            dbContext.Entry(stream).Property(nameof(stream.LanguageId)).CurrentValue = ids[
                (language.LanguageCode, language.LanguageTag)
            ];
    }

    private static bool HasReplacedAudioFile(PlexMusicTrack track, PlexMusicTrack incoming)
    {
        foreach (var stored in track.MediaDataList)
        {
            var row = incoming.MediaDataList.FirstOrDefault(x => DataKey(x) == DataKey(stored));
            if (row is null)
                return true;
            if (
                row.AudioStreamId is null
                && !string.IsNullOrWhiteSpace(row.AudioCodec)
                && !row.AudioCodec.Equals(stored.AudioCodec, StringComparison.OrdinalIgnoreCase)
            )
                return true;
            if (
                (row.AudioStreamId.HasValue || stored.AudioStreamId.HasValue)
                && (
                    row.Size != stored.Size
                    || row.Duration != stored.Duration
                    || row.OriginalFilename != stored.OriginalFilename
                )
            )
                return true;
        }
        return incoming.MediaDataList.Any(row =>
            row.AudioStreamId.HasValue && !track.MediaDataList.Any(x => DataKey(x) == DataKey(row))
        );
    }

    // Plex can add stream analysis without changing the timestamps of the track or its parents.
    private static bool RepairTrackAudio(
        IReaparrDbContext ctx,
        PlexMusicTrack track,
        PlexMusicTrack incoming,
        List<PlexMusicTrackMediaData> repairedAudio
    )
    {
        var changed = false;
        foreach (var stored in track.MediaDataList)
        {
            var row = incoming.MediaDataList.FirstOrDefault(x => DataKey(x) == DataKey(stored));
            if (row is null)
                continue;
            var quality = row.ClassifyAudioQuality();
            if (row.AudioStreamId is null && (stored.AudioStreamId is not null || quality == AudioQuality.Unknown))
                continue;
            var entry = ctx.Entry(stored);
            entry.CurrentValues.SetValues(
                new
                {
                    row.AudioCodec,
                    row.AudioFormat,
                    row.AudioStreamId,
                    row.AudioStreamIndex,
                    row.AudioStreamSelected,
                    row.AudioStreamDefault,
                    row.AudioBitrateKbps,
                    row.AudioBitrateMode,
                    row.AudioBitDepth,
                    row.AudioSampleRateHz,
                    row.AudioChannels,
                    row.AudioChannelLayout,
                    row.AudioProfile,
                    AudioQuality = quality,
                }
            );
            if (entry.State != EntityState.Modified)
                continue;
            changed = true;
            if (row.AudioStreamId.HasValue)
            {
                row.Id = stored.Id;
                repairedAudio.Add(row);
            }
        }
        return changed;
    }

    private static Task ReconcileMusicTrackStreamsAsync(
        IReaparrDbContext dbContext,
        IReadOnlyCollection<PlexMusicTrackMediaData> mediaData,
        CancellationToken cancellationToken,
        bool audioOnly = false
    ) =>
        PlexMediaStreamReconciler.SyncDataStreamsAsync(
            dbContext,
            mediaData,
            static data => data.Streams,
            context => context.PlexMusicTrackDataStreams,
            static (sourceStream, ownerId, languageId) =>
                new PlexMusicTrackDataStream
                {
                    Id = 0,
                    MediaDataId = ownerId,
                    PlexApiStreamId = sourceStream.PlexApiStreamId,
                    StreamType = sourceStream.StreamType,
                    LanguageId = languageId,
                    IsExternal = sourceStream.IsExternal,
                    SidecarFormat = sourceStream.SidecarFormat,
                },
            cancellationToken,
            audioOnly
        );

    private static void ReconcileTrackMedia(
        IReaparrDbContext ctx,
        PlexMusicTrack incoming,
        PlexMusicTrack track,
        int libraryId,
        int serverId,
        List<PlexMusicTrackMediaData> refreshedMediaData,
        List<(PlexMusicTrackMediaData Incoming, PlexMusicTrackMediaData Stored)> createdMediaData
    )
    {
        var remainingRows = track.MediaDataList.ToDictionary(DataKey);
        var seenKeys = new HashSet<(long MediaId, long PartId)>();
        var mediaRows = new List<PlexMusicTrackMediaData>(incoming.MediaDataList.Count);
        foreach (var row in incoming.MediaDataList)
        {
            var key = DataKey(row);
            if (!seenKeys.Add(key))
                continue;

            row.PlexTrackId = track.Id;
            row.PlexLibraryId = libraryId;
            row.PlexServerId = serverId;
            row.AudioQuality = row.ClassifyAudioQuality();
            if (remainingRows.Remove(key, out var stored))
            {
                row.Id = stored.Id;
                ctx.Entry(stored).CurrentValues.SetValues(row);
            }
            else
            {
                stored = (PlexMusicTrackMediaData)ctx.Entry(row).CurrentValues.ToObject();
                stored.PlexTrack = track;
                ctx.Entry(stored).State = EntityState.Added;
                createdMediaData.Add((row, stored));
            }

            refreshedMediaData.Add(row);
            mediaRows.Add(stored);
        }

        ctx.PlexMusicTrackData.RemoveRange(remainingRows.Values);
        track.MediaDataList = mediaRows;
        track.MediaSize = mediaRows.Sum(x => x.Size);
    }

    private static async Task PersistMusicAudioQualities(
        IReaparrDbContext ctx,
        HashSet<PlexMusicArtist> artists,
        HashSet<PlexMusicAlbum> albums,
        int libraryId,
        BulkConfig bulkConfig,
        CancellationToken ct
    )
    {
        static HashSet<AudioQuality> Qualities(IEnumerable<PlexMusicTrack> tracks)
        {
            var qualities = new HashSet<AudioQuality>();
            foreach (var track in tracks)
            foreach (var file in track.MediaDataList)
                qualities.Add(file.AudioQuality == AudioQuality.None ? AudioQuality.Unknown : file.AudioQuality);
            if (qualities.Count > 1)
                qualities.Remove(AudioQuality.Unknown);
            return qualities;
        }

        var albumQualityKeys = new HashSet<(int AlbumId, AudioQuality AudioQuality)>();
        foreach (var album in albums)
        foreach (var quality in Qualities(album.Tracks))
            albumQualityKeys.Add((album.Id, quality));
        var artistQualityKeys = new HashSet<(int ArtistId, AudioQuality AudioQuality)>();
        foreach (var artist in artists)
        foreach (var quality in Qualities(artist.Albums.SelectMany(album => album.Tracks)))
            artistQualityKeys.Add((artist.Id, quality));

        var existingAlbumQualities = await ctx.ToListInIdBatchesAsync(
            albums.Select(x => x.Id).ToHashSet(),
            (db, ids) =>
                db
                    .PlexMusicAlbumMediaQualities.Where(x =>
                        x.PlexLibraryId == libraryId && ids.Contains(x.PlexMusicAlbumId)
                    )
                    .Select(x => new
                    {
                        x.Id,
                        x.PlexMusicAlbumId,
                        Quality = x.AudioQuality,
                    }),
            ct
        );
        var obsoleteAlbumQualityIds = new List<int>();
        foreach (var quality in existingAlbumQualities)
            if (!albumQualityKeys.Remove((quality.PlexMusicAlbumId, quality.Quality)))
                obsoleteAlbumQualityIds.Add(quality.Id);
        if (obsoleteAlbumQualityIds.Count > 0)
            await ctx.BulkDeleteByIdsAsync(
                obsoleteAlbumQualityIds,
                (db, ids) => db.PlexMusicAlbumMediaQualities.Where(x => ids.Contains(x.Id)),
                ct
            );
        if (albumQualityKeys.Count > 0)
            await ctx.BulkInsertAsync(
                albumQualityKeys
                    .Select(quality => new PlexMusicAlbumMediaQuality
                    {
                        PlexLibraryId = libraryId,
                        PlexMusicAlbumId = quality.AlbumId,
                        AudioQuality = quality.AudioQuality,
                    })
                    .ToList(),
                bulkConfig,
                ct
            );

        var existingArtistQualities = await ctx.ToListInIdBatchesAsync(
            artists.Select(x => x.Id).ToHashSet(),
            (db, ids) =>
                db
                    .PlexMusicArtistMediaQualities.Where(x =>
                        x.PlexLibraryId == libraryId && ids.Contains(x.PlexMusicArtistId)
                    )
                    .Select(x => new
                    {
                        x.Id,
                        x.PlexMusicArtistId,
                        x.AudioQuality,
                    }),
            ct
        );
        var obsoleteArtistQualityIds = new List<int>();
        foreach (var quality in existingArtistQualities)
            if (!artistQualityKeys.Remove((quality.PlexMusicArtistId, quality.AudioQuality)))
                obsoleteArtistQualityIds.Add(quality.Id);
        if (obsoleteArtistQualityIds.Count > 0)
            await ctx.BulkDeleteByIdsAsync(
                obsoleteArtistQualityIds,
                (db, ids) => db.PlexMusicArtistMediaQualities.Where(x => ids.Contains(x.Id)),
                ct
            );
        if (artistQualityKeys.Count > 0)
            await ctx.BulkInsertAsync(
                artistQualityKeys
                    .Select(quality => new PlexMusicArtistMediaQuality
                    {
                        PlexLibraryId = libraryId,
                        PlexMusicArtistId = quality.ArtistId,
                        AudioQuality = quality.AudioQuality,
                    })
                    .ToList(),
                bulkConfig,
                ct
            );
    }

    private static async Task SyncArtistActors(
        IReaparrDbContext ctx,
        List<PlexMusicArtist> artists,
        InsertMediaMetaDataCommandResponse metadata,
        BulkConfig bulkConfig,
        CancellationToken ct
    )
    {
        var rows = new List<PlexMusicArtistActors>();
        var keys = new HashSet<(int ActorId, int ArtistId)>();
        foreach (var artist in artists)
        foreach (var actor in artist.Actors)
            if (metadata.PlexActors.TryGetValue(actor.Key, out var stored) && keys.Add((stored.Id, artist.Id)))
                rows.Add(new PlexMusicArtistActors(stored.Id, artist.Id));

        var artistIds = artists.Select(x => x.Id).ToList();
        await ctx
            .PlexMusicArtistActors.Where(x => EF.Parameter(artistIds).Contains(x.PlexMusicArtistId))
            .ExecuteDeleteAsync(ct);
        if (rows.Count > 0)
            await ctx.BulkInsertAsync(rows, bulkConfig, ct);
    }

    private static async Task SyncArtistGenres(
        IReaparrDbContext ctx,
        List<PlexMusicArtist> artists,
        InsertMediaMetaDataCommandResponse metadata,
        BulkConfig bulkConfig,
        CancellationToken ct
    )
    {
        var rows = new List<PlexMusicArtistGenres>();
        var keys = new HashSet<(int GenreId, int ArtistId)>();
        foreach (var artist in artists)
        foreach (var genre in artist.Genres)
            if (metadata.PlexGenresAudio.TryGetValue(genre.Key, out var stored) && keys.Add((stored.Id, artist.Id)))
                rows.Add(new PlexMusicArtistGenres(stored.Id, artist.Id));

        var artistIds = artists.Select(x => x.Id).ToList();
        await ctx
            .PlexMusicArtistGenres.Where(x => EF.Parameter(artistIds).Contains(x.PlexMusicArtistId))
            .ExecuteDeleteAsync(ct);
        if (rows.Count > 0)
            await ctx.BulkInsertAsync(rows, bulkConfig, ct);
    }

    private static async Task SyncArtistCountries(
        IReaparrDbContext ctx,
        List<PlexMusicArtist> artists,
        InsertMediaMetaDataCommandResponse metadata,
        BulkConfig bulkConfig,
        CancellationToken ct
    )
    {
        var rows = new List<PlexMusicArtistCountries>();
        var keys = new HashSet<(int CountryId, int ArtistId)>();
        foreach (var artist in artists)
        foreach (var country in artist.Countries)
            if (metadata.PlexCountries.TryGetValue(country.Key, out var stored) && keys.Add((stored.Id, artist.Id)))
                rows.Add(new PlexMusicArtistCountries(stored.Id, artist.Id));

        var artistIds = artists.Select(x => x.Id).ToList();
        await ctx
            .PlexMusicArtistCountries.Where(x => EF.Parameter(artistIds).Contains(x.PlexMusicArtistId))
            .ExecuteDeleteAsync(ct);
        if (rows.Count > 0)
            await ctx.BulkInsertAsync(rows, bulkConfig, ct);
    }

    private static async Task SyncAlbumCountries(
        IReaparrDbContext ctx,
        List<PlexMusicAlbum> albums,
        InsertMediaMetaDataCommandResponse metadata,
        BulkConfig bulkConfig,
        CancellationToken ct
    )
    {
        var rows = new List<PlexMusicAlbumCountries>();
        var keys = new HashSet<(int CountryId, int AlbumId)>();
        foreach (var album in albums)
        foreach (var country in album.Countries)
            if (metadata.PlexCountries.TryGetValue(country.Key, out var stored) && keys.Add((stored.Id, album.Id)))
                rows.Add(new PlexMusicAlbumCountries(stored.Id, album.Id));

        var albumIds = albums.Select(x => x.Id).ToList();
        await ctx
            .PlexMusicAlbumCountries.Where(x => EF.Parameter(albumIds).Contains(x.PlexMusicAlbumId))
            .ExecuteDeleteAsync(ct);
        if (rows.Count > 0)
            await ctx.BulkInsertAsync(rows, bulkConfig, ct);
    }

    private static (long MediaId, long PartId) DataKey(PlexMusicTrackMediaData data) =>
        (data.PlexApiMediaId, data.PlexApiPartId);
}

public record CrudMusicReport
{
    public int CreatedArtists { get; set; }
    public int UpdatedArtists { get; set; }
    public int DeletedArtists { get; set; }
    public int UnchangedArtists { get; set; }
    public int CreatedAlbums { get; set; }
    public int UpdatedAlbums { get; set; }
    public int DeletedAlbums { get; set; }
    public int UnchangedAlbums { get; set; }
    public int CreatedTracks { get; set; }
    public int UpdatedTracks { get; set; }
    public int DeletedTracks { get; set; }
    public int UnchangedTracks { get; set; }

    public int ChangedItemCount =>
        CreatedArtists
        + UpdatedArtists
        + DeletedArtists
        + CreatedAlbums
        + UpdatedAlbums
        + DeletedAlbums
        + CreatedTracks
        + UpdatedTracks
        + DeletedTracks;
}
