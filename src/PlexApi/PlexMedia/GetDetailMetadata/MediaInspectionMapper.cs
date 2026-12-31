using System.Text.Json;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

internal static class MediaInspectionMapper
{
    public static PlexMediaEnrichmentDTO MapTitle(DetailMetadata item)
    {
        static List<string>? Names(IEnumerable<MetadataTag>? tags) =>
            tags?.Select(x => x.Tag?.Trim()).OfType<string>().Where(x => x.Length > 0).Distinct().ToList();

        Dictionary<string, string>? portraits = null;
        foreach (var role in item.Role ?? [])
        {
            if (
                role.Tag?.Trim() is not { Length: > 0 } name
                || !Uri.TryCreate(role.Thumb, UriKind.Absolute, out var image)
                || image.Scheme != Uri.UriSchemeHttps
                || image.Host is not ("metadata-static.plex.tv" or "images.plex.tv" or "image.tmdb.org")
                || !image.IsDefaultPort
                || image.UserInfo.Length != 0
                || image.Query.Length != 0
                || image.Fragment.Length != 0
            )
                continue;
            (portraits ??= []).TryAdd(name, image.AbsoluteUri);
        }

        decimal? imdb = null;
        decimal? tmdb = null;
        void AddRating(string? image, decimal? value)
        {
            if (value is not (>= 0 and <= 10))
                return;
            switch (image?.Split("://", 2)[0].ToLowerInvariant())
            {
                case "imdb":
                    imdb ??= value;
                    break;
                case "themoviedb" or "tmdb":
                    tmdb ??= value;
                    break;
            }
        }

        foreach (var rating in item.ExternalRatings ?? [])
            AddRating(rating.Image ?? rating.Type, rating.Value);
        AddRating(item.RatingImage, (decimal?)item.Rating);
        AddRating(item.AudienceRatingImage, (decimal?)item.AudienceRating);

        var title = new PlexMediaEnrichmentDTO
        {
            Directors = Names(item.Director),
            Writers = Names(item.Writer),
            Cast = Names(item.Role),
            CastPortraits = portraits,
            Creators = Names(
                item.Role?.Where(x => string.Equals(x.Role, "creator", StringComparison.OrdinalIgnoreCase))
            ),
            Members = Names(item.Role?.Where(x => string.Equals(x.Role, "member", StringComparison.OrdinalIgnoreCase))),
            OriginalTitle = item.OriginalTitle,
            EditionTitle = item.EditionTitle,
            ImdbRating = imdb,
            TmdbRating = tmdb,
            Status = null,
            Network = null,
            EndYear = null,
            EpisodeRuntimeMinutes = null,
            Links = [],
        };
        foreach (var guid in item.ExternalGuids ?? [])
        {
            if (guid.Id?.Split("://", 2) is not [var provider, var id] || string.IsNullOrWhiteSpace(id))
                continue;
            if (item.Type is "movie" or "show" && provider == "trakt" && int.TryParse(id, out var trakt) && trakt > 0)
                title.Links.Add(
                    new()
                    {
                        Label = "Trakt",
                        Url = $"https://trakt.tv/{(item.Type == "movie" ? "movies" : "shows")}/{trakt}",
                    }
                );
            if (item.Type == "artist" && provider == "discogs" && int.TryParse(id, out var artist) && artist > 0)
                title.Links.Add(new() { Label = "Discogs", Url = $"https://www.discogs.com/artist/{artist}" });
            if (item.Type == "artist" && provider == "lastfm" && id is not ("." or ".."))
                title.Links.Add(
                    new() { Label = "Last.fm", Url = $"https://www.last.fm/music/{Uri.EscapeDataString(id)}" }
                );
            if (
                provider == "rottentomatoes"
                && id.Split('/') is ["m" or "tv", var slug]
                && slug.Length > 0
                && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            )
                title.Links.Add(new() { Label = "Rotten Tomatoes", Url = $"https://www.rottentomatoes.com/{id}" });
        }
        return title;
    }

    public static List<PlexMediaFileInfoDTO> MapFiles(DetailMetadata item, JsonElement? rawItem)
    {
        var files = new List<PlexMediaFileInfoDTO>();
        if (item.Media is not { } versions)
            return files;
        var rawVersions = rawItem?.GetProperty("Media");
        for (var version = 0; version < versions.Count; version++)
        {
            var media = versions[version];
            if (media.Id is not > 0 || media.Part is null)
                continue;
            var optimized =
                rawVersions is { } entries
                && entries[version].TryGetProperty("proxyType", out var proxy)
                && proxy.ToString() == "42";
            for (var index = 0; index < media.Part.Count; index++)
            {
                var part = media.Part[index];
                if (part.Id is not > 0)
                    continue;
                files.Add(
                    new PlexMediaFileInfoDTO
                    {
                        PlexApiMediaId = media.Id.Value,
                        PlexApiPartId = part.Id.Value,
                        PartIndex = index,
                        IsAccessible = part.Accessible,
                        IsAvailable = part.Exists,
                        IsOptimizedVersion = optimized,
                        BitrateKbps = media.Bitrate,
                        Width = media.Width,
                        Height = media.Height,
                        AspectRatio = media.AspectRatio,
                        VideoFrameRate = media.VideoFrameRate,
                        VideoProfile = media.VideoProfile,
                        Streams = part.Stream?.Select(MapStream).ToList() ?? [],
                    }
                );
            }
        }
        return files;
    }

    private static PlexMediaStreamDTO MapStream(DetailStream stream) =>
        new()
        {
            StreamType = stream.StreamType is >= 1 and <= 4 ? (StreamType)stream.StreamType.Value : StreamType.Unknown,
            Language = StreamLanguageMapper.LanguageName(stream.LanguageTag, stream.LanguageCode, stream.Language),
            LanguageFilter = null,
            LanguageCode =
                stream.StreamType == (int)StreamType.Subtitle
                    ? KnownCode(stream.LanguageCode) ?? KnownCode(stream.LanguageTag)
                    : null,
            Codec = stream.Codec,
            Format = stream.Format,
            Title = stream.Title,
            Profile = stream.Profile,
            BitrateKbps = stream.Bitrate,
            BitDepth = stream.BitDepth,
            SampleRateHz = stream.SamplingRate,
            Channels = stream.Channels,
            ChannelLayout = stream.AudioChannelLayout,
            Width = stream.Width,
            Height = stream.Height,
            FrameRate = stream.FrameRate,
            Level = stream.Level,
            ChromaSubsampling = stream.ChromaSubsampling,
            ScanType = stream.ScanType,
            ColorSpace = stream.ColorSpace,
            ColorPrimaries = stream.ColorPrimaries,
            ColorTransfer = stream.ColorTrc,
            DolbyVisionProfile = stream.DOVIProfile,
            HdrFormat =
                stream.DOVIPresent == true
                    ? "Dolby Vision"
                    : stream.ColorTrc switch
                    {
                        "smpte2084" => "HDR (PQ)",
                        "arib-std-b67" => "HLG",
                        _ => null,
                    },
            IsDefault = stream.Default,
            IsSelected = stream.Selected,
            Forced = stream.Forced,
            Original = stream.Original,
            Dub = stream.Dub,
            HearingImpaired = stream.HearingImpaired,
            VisualImpaired = stream.VisualImpaired,
            ClosedCaptions = stream.ClosedCaptions,
            IsExternal =
                stream.StreamType != (int)StreamType.Subtitle
                    ? null
                    : stream.EmbeddedInVideo switch
                    {
                        "1" or "true" => false,
                        "0" or "false" => true,
                        _ when !string.IsNullOrWhiteSpace(stream.Key) => true,
                        _ when stream.Index >= 0 => false,
                        _ => null,
                    },
        };

    private static string? KnownCode(string? value) =>
        StreamLanguageMapper.FindByIdentifier(value) is { Language: not StreamLanguageCode.Undetermined }
            ? value?.Trim()
            : null;
}
