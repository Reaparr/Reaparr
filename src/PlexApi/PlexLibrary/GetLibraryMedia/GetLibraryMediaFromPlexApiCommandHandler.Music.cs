using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Reaparr.PlexApi;

public partial class GetLibraryMediaFromPlexApiCommandHandler
{
    private async Task<
        Result<Dictionary<(int Track, long Media, long Part), PlexMusicTrackMediaData>>
    > RepairMusicStreamsAsync(PlexLibrary library, List<LibraryMediaItemDTO> inventory, CancellationToken ct)
    {
        var pending =
            new Dictionary<
                (int Track, long Media, long Part),
                (
                    DateTime? Updated,
                    LibraryMediaItemMediaDTO Media,
                    LibraryMediaItemPartDTO Part,
                    LibraryMediaItemStreamDTO? Audio
                )
            >();
        foreach (var track in inventory)
        {
            if (track.Type != PlexMediaType.MusicTrack)
                continue;
            foreach (var media in track.Media)
            foreach (var part in media.Parts)
            {
                if (media.Id <= 0 || part.Id <= 0)
                    continue;
                var audio = part.SelectAudioStream();
                if (audio.NeedsAudioRepair(media, part))
                    pending.TryAdd((track.RatingKey, media.Id, part.Id), (track.UpdatedAt, media, part, audio));
            }
        }

        var cached = new Dictionary<(int Track, long Media, long Part), PlexMusicTrackMediaData>();
        if (pending.Count == 0)
            return Result.Ok(cached);

        var stored = await _dbContext.ToListInIdBatchesAsync(
            pending.Keys.Select(key => key.Track).ToHashSet(),
            (db, keys) =>
                db
                    .PlexMusicTrackData.Where(file =>
                        file.PlexLibraryId == library.Id
                        && file.PlexServerId == library.PlexServerId
                        && keys.Contains(file.PlexApiRatingKey)
                        && file.AudioStreamId != null
                    )
                    .Include(file => file.Streams.Where(stream => stream.StreamType == StreamType.Audio))
                        .ThenInclude(stream => stream.Language)
                    .Select(file => new { File = file, file.PlexTrack!.UpdatedAt }),
            ct
        );
        foreach (var row in stored)
        {
            var file = row.File;
            var key = (file.PlexApiRatingKey, file.PlexApiMediaId, file.PlexApiPartId);
            if (!pending.TryGetValue(key, out var item) || item.Updated != row.UpdatedAt)
                continue;

            var part = item.Part;
            var stream = item.Audio;
            var codec = string.IsNullOrWhiteSpace(stream?.Codec) ? item.Media.AudioCodec : stream.Codec;
            if (
                file.Size != part.Size
                || file.OriginalFilename != part.File.GetFileName()
                || file.Duration != part.MusicDuration(item.Media)
                || (
                    !string.IsNullOrWhiteSpace(codec)
                    && !codec.Trim().Equals(file.AudioCodec, StringComparison.OrdinalIgnoreCase)
                )
                || (stream is not null && stream.Id != file.AudioStreamId)
                || (
                    !string.IsNullOrWhiteSpace(stream?.Format)
                    && !stream.Format.Trim().Equals(file.AudioFormat?.Trim(), StringComparison.OrdinalIgnoreCase)
                )
                || (stream?.BitDepth > 0 && stream.BitDepth != file.AudioBitDepth)
                || (stream?.SamplingRate > 0 && stream.SamplingRate != file.AudioSampleRateHz)
                || file.ClassifyAudioQuality() == AudioQuality.Unknown
            )
                continue;

            cached.Add(key, file);
            pending.Remove(key);
        }

        foreach (var keys in pending.Keys.Select(key => key.Track).Distinct().Chunk(100))
        {
            if (ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand));
            var details = await _commandExecutor.Send(
                new GetDetailMetadataByRatingKeysCommand(
                    library.PlexServerId,
                    keys.Select(key => key.ToString(CultureInfo.InvariantCulture)).ToArray()
                )
                {
                    MusicSyncLibraryId = library.Id,
                },
                ct
            );
            if (details.IsCancelled)
                return details.ToResult();
            if (details.IsFailed)
            {
                // Details are optional. The completed listing still owns the library inventory.
                details.LogIfFailed();
                continue;
            }

            foreach (var detail in details.Value)
            {
                if (detail.Type != PlexMediaType.MusicTrack || !keys.Contains(detail.RatingKey))
                    continue;
                foreach (var media in detail.Media)
                foreach (var part in media.Parts)
                {
                    if (
                        !pending.TryGetValue((detail.RatingKey, media.Id, part.Id), out var item)
                        || (detail.UpdatedAt.HasValue && item.Updated.HasValue && detail.UpdatedAt != item.Updated)
                        || (part.Size > 0 && item.Part.Size > 0 && part.Size != item.Part.Size)
                        || (part.File.Length > 0 && item.Part.File.Length > 0 && part.File != item.Part.File)
                    )
                        continue;

                    var duration = part.MusicDuration(media);
                    var listedDuration = item.Part.MusicDuration(item.Media);
                    if (duration > 0 && listedDuration > 0 && duration != listedDuration)
                        continue;

                    if (item.Part.SelectAudioStream() is not { } listed)
                    {
                        item.Part.Stream.AddRange(part.Stream.Where(stream => stream.StreamType == StreamType.Audio));
                        continue;
                    }

                    // A partial detail response cannot change which stream the listing selected.
                    var match = part.Stream.Find(stream =>
                        stream.StreamType == StreamType.Audio && stream.Id == listed.Id
                    );
                    if (
                        match is null
                        || listed.Id <= 0
                        || (listed.BitDepth > 0 && match.BitDepth > 0 && listed.BitDepth != match.BitDepth)
                        || (
                            listed.SamplingRate > 0
                            && match.SamplingRate > 0
                            && listed.SamplingRate != match.SamplingRate
                        )
                        || (
                            !string.IsNullOrWhiteSpace(listed.Codec)
                            && !string.IsNullOrWhiteSpace(match.Codec)
                            && !listed.Codec.Trim().Equals(match.Codec.Trim(), StringComparison.OrdinalIgnoreCase)
                        )
                    )
                        continue;

                    var repaired = listed with
                    {
                        Codec = string.IsNullOrWhiteSpace(match.Codec) ? listed.Codec : match.Codec,
                        Format = match.Format ?? listed.Format,
                        BitDepth = match.BitDepth > 0 ? match.BitDepth : listed.BitDepth,
                        SamplingRate = match.SamplingRate > 0 ? match.SamplingRate : listed.SamplingRate,
                        Bitrate = match.Bitrate > 0 ? match.Bitrate : listed.Bitrate,
                        BitrateMode = match.BitrateMode ?? listed.BitrateMode,
                        Channels = match.Channels > 0 ? match.Channels : listed.Channels,
                        AudioChannelLayout = match.AudioChannelLayout ?? listed.AudioChannelLayout,
                        Profile = match.Profile ?? listed.Profile,
                    };
                    if (!repaired.NeedsAudioRepair(item.Media, item.Part))
                        item.Part.Stream[item.Part.Stream.IndexOf(listed)] = repaired;
                }
            }
        }
        return Result.Ok(cached);
    }
}
