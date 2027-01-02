using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public static class MediaContainerMappers
{
    public static LibraryMediaItemDTO ToMediaItemDTO(this ListedMetadata data, PlexMediaType? typeOverride = null)
    {
        var mediaType = typeOverride ?? (data.Type ?? string.Empty).ToPlexMediaType();
        var safeTitle = data.Title ?? string.Empty;
        var inferVideoQuality = ShouldInferVideoQuality(mediaType, data.Subtype, typeOverride);

        return new LibraryMediaItemDTO
        {
            RatingKey = ParseRatingKey(data.RatingKey),
            Key = data.Key ?? string.Empty,
            Type = mediaType,
            Title = safeTitle,
            Summary = data.Summary ?? string.Empty,
            Year = data.Year ?? 0,
            SortIndex = 0, // Set later on
            SortTitle = string.IsNullOrWhiteSpace(data.TitleSort) ? safeTitle.ToSortTitle() : data.TitleSort,
            SearchTitle = safeTitle.ToSearchTitle(),
            OriginalTitle = data.OriginalTitle ?? string.Empty,
            ChildCount = data.ChildCount ?? 0,
            Media = data.Media?.Select(x => x.ToItemMediaDTO(inferVideoQuality)).ToList() ?? [],
            Genre = data.Genre?.Select(x => x.ToGenreDTO()).ToList() ?? [],
            Country = data.Country?.Select(x => x.ToCountryDTO()).ToList() ?? [],
            Role = data.Role?.Select(x => x.ToRoleDTO()).ToList() ?? [],
            Studio = data.Studio ?? string.Empty,
            ContentRating = data.ContentRating ?? string.Empty,
            Index = data.Index ?? -1,
            ParentIndex = data.ParentIndex ?? -1,
            // Duration is in milliseconds and we want seconds
            Duration = data.Duration is { } milliseconds ? milliseconds / 1000 : 0,
            Thumb = data.Thumb!,
            Art = data.Art!,
            Theme = data.Theme!,
            Guid = data.Guid ?? string.Empty,
            AddedAt = DateTimeExtensions.FromUnixTime(data.AddedAt ?? 0),
            UpdatedAt = data.UpdatedAt is { } updated ? DateTimeExtensions.FromUnixTime(updated) : null,
            OriginallyAvailableAt = data.OriginallyAvailableAt ?? string.Empty,
            Ratings = [],
            Guids = MapExternalGuids(data.ExternalGuids),
            GrandparentTitle = data.GrandparentTitle ?? string.Empty,
            ParentTitle = data.ParentTitle ?? string.Empty,
            ParentGuid = data.ParentGuid ?? string.Empty,
            ParentRatingKey = data.ParentRatingKey ?? string.Empty,
            AudienceRating = data.AudienceRating,
            Rating = data.Rating ?? 0f,
        };
    }

    public static LibraryMediaItemDTO ToMediaItemDTO(this DetailMetadata data, PlexMediaType? typeOverride = null)
    {
        var mediaType = typeOverride ?? (data.Type ?? string.Empty).ToPlexMediaType();
        var safeTitle = data.Title ?? string.Empty;
        var inferVideoQuality = ShouldInferVideoQuality(mediaType, data.Subtype, typeOverride);

        return new LibraryMediaItemDTO
        {
            RatingKey = ParseRatingKey(data.RatingKey),
            Key = data.Key ?? string.Empty,
            Type = mediaType,
            Title = safeTitle,
            Summary = data.Summary ?? string.Empty,
            Year = data.Year ?? 0,
            SortIndex = 0, // Set later on
            SortTitle = string.IsNullOrWhiteSpace(data.TitleSort) ? safeTitle.ToSortTitle() : data.TitleSort,
            SearchTitle = safeTitle.ToSearchTitle(),
            OriginalTitle = data.OriginalTitle ?? string.Empty,
            ChildCount = data.ChildCount ?? 0,
            Media = data.Media?.Select(x => x.ToItemMediaDTO(inferVideoQuality)).ToList() ?? [],
            Genre = data.Genre?.Select(x => x.ToGenreDTO()).ToList() ?? [],
            Country = data.Country?.Select(x => x.ToCountryDTO()).ToList() ?? [],
            Role = data.Role?.Select(x => x.ToRoleDTO()).ToList() ?? [],
            Studio = data.Studio ?? string.Empty,
            ContentRating = data.ContentRating ?? string.Empty,
            Index = data.Index ?? -1,
            ParentIndex = data.ParentIndex ?? -1,
            // Duration is in milliseconds and we want seconds
            Duration = data.Duration is { } milliseconds ? milliseconds / 1000 : 0,
            Thumb = data.Thumb!,
            Art = data.Art!,
            Theme = data.Theme!,
            Guid = data.Guid ?? string.Empty,
            AddedAt = DateTimeExtensions.FromUnixTime(data.AddedAt ?? 0),
            UpdatedAt = data.UpdatedAt is { } updated ? DateTimeExtensions.FromUnixTime(updated) : null,
            OriginallyAvailableAt = data.OriginallyAvailableAt ?? string.Empty,
            Ratings = [],
            Guids = MapExternalGuids(data.ExternalGuids),
            GrandparentTitle = data.GrandparentTitle ?? string.Empty,
            ParentTitle = data.ParentTitle ?? string.Empty,
            ParentGuid = data.ParentGuid ?? string.Empty,
            ParentRatingKey = data.ParentRatingKey ?? string.Empty,
            AudienceRating = data.AudienceRating,
            Rating = data.Rating ?? 0f,
        };
    }

    public static LibraryMediaItemDTO ToMediaItemDTO(this BrowseMetadata data, PlexMediaType? typeOverride = null)
    {
        var mediaType = typeOverride ?? (data.Type ?? string.Empty).ToPlexMediaType();
        var safeTitle = data.Title ?? string.Empty;
        var inferVideoQuality = ShouldInferVideoQuality(mediaType, data.Subtype, typeOverride);

        return new LibraryMediaItemDTO
        {
            RatingKey = ParseRatingKey(data.RatingKey),
            Key = data.Key ?? string.Empty,
            Type = mediaType,
            Title = safeTitle,
            Summary = data.Summary ?? string.Empty,
            Year = data.Year ?? 0,
            SortIndex = 0, // Set later on
            SortTitle = string.IsNullOrWhiteSpace(data.TitleSort) ? safeTitle.ToSortTitle() : data.TitleSort,
            SearchTitle = safeTitle.ToSearchTitle(),
            OriginalTitle = data.OriginalTitle ?? string.Empty,
            ChildCount = data.ChildCount ?? 0,
            Media = data.Media?.Select(x => x.ToItemMediaDTO(inferVideoQuality)).ToList() ?? [],
            Genre = data.Genre?.Select(x => x.ToGenreDTO()).ToList() ?? [],
            Country = data.Country?.Select(x => x.ToCountryDTO()).ToList() ?? [],
            Role = data.Role?.Select(x => x.ToRoleDTO()).ToList() ?? [],
            Studio = data.Studio ?? string.Empty,
            ContentRating = data.ContentRating ?? string.Empty,
            Index = data.Index ?? -1,
            ParentIndex = data.ParentIndex ?? -1,
            // Duration is in milliseconds and we want seconds
            Duration = data.Duration is { } milliseconds ? milliseconds / 1000 : 0,
            Thumb = data.Thumb!,
            Art = data.Art!,
            Theme = data.Theme!,
            Guid = data.Guid ?? string.Empty,
            AddedAt = DateTimeExtensions.FromUnixTime(data.AddedAt ?? 0),
            UpdatedAt = data.UpdatedAt is { } updated ? DateTimeExtensions.FromUnixTime(updated) : null,
            OriginallyAvailableAt = data.OriginallyAvailableAt ?? string.Empty,
            Ratings = [],
            Guids = MapExternalGuids(data.ExternalGuids),
            GrandparentTitle = data.GrandparentTitle ?? string.Empty,
            ParentTitle = data.ParentTitle ?? string.Empty,
            ParentGuid = data.ParentGuid ?? string.Empty,
            ParentRatingKey = data.ParentRatingKey ?? string.Empty,
            AudienceRating = data.AudienceRating,
            Rating = data.Rating ?? 0f,
        };
    }

    public static LibraryMediaItemDTO ToMediaItemDTO(this Metadata data, PlexMediaType? typeOverride = null)
    {
        var mediaType = typeOverride ?? (data.Type ?? string.Empty).ToPlexMediaType();
        var safeTitle = data.Title ?? string.Empty;
        var inferVideoQuality = ShouldInferVideoQuality(mediaType, data.Subtype, typeOverride);

        return new LibraryMediaItemDTO
        {
            RatingKey = ParseRatingKey(data.RatingKey),
            Key = data.Key ?? string.Empty,
            Type = mediaType,
            Title = safeTitle,
            Summary = data.Summary ?? string.Empty,
            Year = data.Year ?? 0,
            SortIndex = 0, // Set later on
            SortTitle = string.IsNullOrWhiteSpace(data.TitleSort) ? safeTitle.ToSortTitle() : data.TitleSort,
            SearchTitle = safeTitle.ToSearchTitle(),
            OriginalTitle = data.OriginalTitle ?? string.Empty,
            ChildCount = data.ChildCount ?? 0,
            Media = data.Media?.Select(x => x.ToItemMediaDTO(inferVideoQuality)).ToList() ?? [],
            Genre = data.Genre?.Select(x => x.ToGenreDTO()).ToList() ?? [],
            Country = data.Country?.Select(x => x.ToCountryDTO()).ToList() ?? [],
            Role = data.Role?.Select(x => x.ToRoleDTO()).ToList() ?? [],
            Studio = data.Studio ?? string.Empty,
            ContentRating = data.ContentRating ?? string.Empty,
            Index = data.Index ?? -1,
            ParentIndex = data.ParentIndex ?? -1,
            // Duration is in milliseconds and we want seconds
            Duration = data.Duration is { } milliseconds ? milliseconds / 1000 : 0,
            Thumb = data.Thumb!,
            Art = data.Art!,
            Theme = data.Theme!,
            Guid = data.Guid ?? string.Empty,
            AddedAt = DateTimeExtensions.FromUnixTime(data.AddedAt ?? 0),
            UpdatedAt = data.UpdatedAt is { } updated ? DateTimeExtensions.FromUnixTime(updated) : null,
            OriginallyAvailableAt = data.OriginallyAvailableAt ?? string.Empty,
            Ratings = [],
            Guids = MapExternalGuids(data.ExternalGuids),
            GrandparentTitle = data.GrandparentTitle ?? string.Empty,
            ParentTitle = data.ParentTitle ?? string.Empty,
            ParentGuid = data.ParentGuid ?? string.Empty,
            ParentRatingKey = data.ParentRatingKey ?? string.Empty,
            AudienceRating = data.AudienceRating,
            Rating = data.Rating ?? 0f,
        };
    }

    public static LibraryMediaItemGenreDTO ToGenreDTO(this Tag x) => MapGenre(x.VarTag);

    public static LibraryMediaItemGenreDTO ToGenreDTO(this MetadataTag x) => MapGenre(x.Tag ?? string.Empty);

    public static LibraryMediaItemCountryDTO ToCountryDTO(this Tag x) => MapCountry(x.VarTag);

    public static LibraryMediaItemCountryDTO ToCountryDTO(this MetadataTag x) => MapCountry(x.Tag ?? string.Empty);

    public static LibraryMediaItemRoleDTO ToRoleDTO(this Tag x) => MapRole(x.VarTag);

    public static LibraryMediaItemRoleDTO ToRoleDTO(this MetadataTag x) => MapRole(x.Tag ?? string.Empty);

    public static LibraryMediaItemMediaDTO ToItemMediaDTO(this MetadataMedia media, bool inferVideoQuality = true) =>
        new()
        {
            Id = media.Id ?? 0,
            Duration = media.Duration ?? 0,
            Bitrate = media.Bitrate ?? 0,
            Width = media.Width ?? 0,
            Height = media.Height ?? 0,
            AspectRatio = media.AspectRatio ?? 0,
            AudioChannels = media.AudioChannels ?? 0,
            AudioCodec = media.AudioCodec ?? string.Empty,
            VideoCodec = media.VideoCodec ?? string.Empty,
            VideoResolution = inferVideoQuality
                ? ResolveVideoQuality(
                    media.VideoResolution,
                    media.Width,
                    media.Height,
                    media.Part?.FirstOrDefault()?.File
                )
                : VideoQuality.Unknown,
            Container = media.Container ?? string.Empty,
            VideoFrameRate = media.VideoFrameRate ?? string.Empty,
            VideoProfile = media.VideoProfile ?? string.Empty,
            AudioProfile = media.AudioProfile ?? string.Empty,
            Parts = media.Part?.Select(x => x.ToItemPartDTO()).ToList() ?? [],
            OptimizedForStreaming = media.OptimizedForStreaming == MediaOptimizedForStreaming.Enabled,
        };

    public static LibraryMediaItemMediaDTO ToItemMediaDTO(this DetailMedia media, bool inferVideoQuality = true) =>
        new()
        {
            Id = media.Id ?? 0,
            Duration = media.Duration ?? 0,
            Bitrate = media.Bitrate ?? 0,
            Width = media.Width ?? 0,
            Height = media.Height ?? 0,
            AspectRatio = media.AspectRatio ?? 0,
            AudioChannels = media.AudioChannels ?? 0,
            AudioCodec = media.AudioCodec ?? string.Empty,
            VideoCodec = media.VideoCodec ?? string.Empty,
            VideoResolution = inferVideoQuality
                ? ResolveVideoQuality(
                    media.VideoResolution,
                    media.Width,
                    media.Height,
                    media.Part?.FirstOrDefault()?.File
                )
                : VideoQuality.Unknown,
            Container = media.Container ?? string.Empty,
            VideoFrameRate = media.VideoFrameRate ?? string.Empty,
            VideoProfile = media.VideoProfile ?? string.Empty,
            AudioProfile = media.AudioProfile ?? string.Empty,
            Parts = media.Part?.Select(x => x.ToItemPartDTO()).ToList() ?? [],
            OptimizedForStreaming = media.OptimizedForStreaming == MediaOptimizedForStreaming.Enabled,
        };

    public static LibraryMediaItemMediaDTO ToItemMediaDTO(this Media media, bool inferVideoQuality = true) =>
        new()
        {
            Id = media.Id ?? 0,
            Duration = media.Duration ?? 0,
            Bitrate = media.Bitrate ?? 0,
            Width = media.Width ?? 0,
            Height = media.Height ?? 0,
            AspectRatio = media.AspectRatio ?? 0,
            AudioChannels = media.AudioChannels ?? 0,
            AudioCodec = media.AudioCodec ?? string.Empty,
            VideoCodec = media.VideoCodec ?? string.Empty,
            VideoResolution = inferVideoQuality
                ? ResolveVideoQuality(
                    media.VideoResolution,
                    media.Width,
                    media.Height,
                    media.Part?.FirstOrDefault()?.File
                )
                : VideoQuality.Unknown,
            Container = media.Container ?? string.Empty,
            VideoFrameRate = media.VideoFrameRate ?? string.Empty,
            VideoProfile = media.VideoProfile ?? string.Empty,
            AudioProfile = media.AudioProfile ?? string.Empty,
            Parts = media.Part?.Select(x => x.ToItemPartDTO()).ToList() ?? [],
            OptimizedForStreaming = media.OptimizedForStreaming == MediaOptimizedForStreaming.Enabled,
        };

    public static LibraryMediaItemPartDTO ToItemPartDTO(this MetadataPart part) =>
        new()
        {
            Id = part.Id ?? 0,
            Key = part.Key ?? string.Empty,
            Duration = part.Duration ?? -1,
            File = part.File ?? string.Empty,
            Size = part.Size ?? -1,
            Container = part.Container ?? string.Empty,
            Stream = part.Stream?.Select(x => x.ToItemStreamDTO()).ToList() ?? [],
        };

    public static LibraryMediaItemPartDTO ToItemPartDTO(this DetailPart part) =>
        new()
        {
            Id = part.Id ?? 0,
            Key = part.Key ?? string.Empty,
            Duration = part.Duration ?? -1,
            File = part.File ?? string.Empty,
            Size = part.Size ?? -1,
            Container = part.Container ?? string.Empty,
            Stream = part.Stream?.Select(x => x.ToItemStreamDTO()).ToList() ?? [],
        };

    public static LibraryMediaItemPartDTO ToItemPartDTO(this Part part) =>
        new()
        {
            Id = part.Id ?? 0,
            Key = part.Key ?? string.Empty,
            Duration = part.Duration ?? -1,
            File = part.File ?? string.Empty,
            Size = part.Size ?? -1,
            Container = part.Container ?? string.Empty,
            Stream = part.Stream?.Select(x => x.ToItemStreamDTO()).ToList() ?? [],
        };

    public static LibraryMediaItemStreamDTO ToItemStreamDTO(this MetadataStream source) =>
        new()
        {
            Id = source.Id,
            Key = source.Key,
            StreamType = MapStreamType(source.StreamType),
            Default = source.Default,
            Codec = source.Codec ?? string.Empty,
            Format = source.Format,
            Index = source.Index,
            Bitrate = source.Bitrate ?? 0,
            Language = source.Language ?? string.Empty,
            LanguageTag = source.LanguageTag ?? string.Empty,
            LanguageCode = source.LanguageCode ?? string.Empty,
            DOVIBLCompatID = source.DOVIBLCompatID,
            DOVIBLPresent = source.DOVIBLPresent,
            DOVIELPresent = source.DOVIELPresent,
            DOVILevel = source.DOVILevel,
            DOVIPresent = source.DOVIPresent,
            DOVIProfile = source.DOVIProfile,
            DOVIRPUPresent = source.DOVIRPUPresent,
            DOVIVersion = source.DOVIVersion,
            BitDepth = source.BitDepth,
            ChromaLocation = source.ChromaLocation,
            ChromaSubsampling = source.ChromaSubsampling,
            CodedHeight = source.CodedHeight,
            CodedWidth = source.CodedWidth,
            ColorPrimaries = source.ColorPrimaries,
            ColorRange = source.ColorRange,
            ColorSpace = source.ColorSpace,
            ColorTrc = source.ColorTrc,
            FrameRate = source.FrameRate,
            Height = source.Height,
            Level = source.Level,
            Original = source.Original,
            HasScalingMatrix = source.HasScalingMatrix,
            Profile = source.Profile,
            ScanType = source.ScanType,
            RefFrames = source.RefFrames,
            Width = source.Width,
            DisplayTitle = source.DisplayTitle ?? string.Empty,
            ExtendedDisplayTitle = source.ExtendedDisplayTitle!,
            Selected = source.Selected,
            Forced = source.Forced,
            Channels = source.Channels,
            AudioChannelLayout = source.AudioChannelLayout,
            SamplingRate = source.SamplingRate,
            CanAutoSync = source.CanAutoSync?.Bool ?? (source.CanAutoSync?.AllowSyncOneOf == AllowSyncOneOf.Enabled),
            HearingImpaired = source.HearingImpaired,
            Dub = source.Dub,
            Title = source.Title,
            BitrateMode = source.BitrateMode?.ToString().ToLowerInvariant(),
        };

    public static LibraryMediaItemStreamDTO ToItemStreamDTO(this DetailStream source) =>
        new()
        {
            Id = source.Id ?? 0,
            Key = source.Key,
            StreamType = MapStreamType(source.StreamType),
            Default = source.Default,
            Codec = source.Codec ?? string.Empty,
            Format = source.Format,
            Index = source.Index,
            Bitrate = source.Bitrate ?? 0,
            Language = source.Language ?? string.Empty,
            LanguageTag = source.LanguageTag ?? string.Empty,
            LanguageCode = source.LanguageCode ?? string.Empty,
            DOVIBLCompatID = source.DOVIBLCompatID,
            DOVIBLPresent = source.DOVIBLPresent,
            DOVIELPresent = source.DOVIELPresent,
            DOVILevel = source.DOVILevel,
            DOVIPresent = source.DOVIPresent,
            DOVIProfile = source.DOVIProfile,
            DOVIRPUPresent = source.DOVIRPUPresent,
            DOVIVersion = source.DOVIVersion,
            BitDepth = source.BitDepth,
            ChromaLocation = source.ChromaLocation,
            ChromaSubsampling = source.ChromaSubsampling,
            CodedHeight = source.CodedHeight,
            CodedWidth = source.CodedWidth,
            ColorPrimaries = source.ColorPrimaries,
            ColorRange = source.ColorRange,
            ColorSpace = source.ColorSpace,
            ColorTrc = source.ColorTrc,
            FrameRate = source.FrameRate,
            Height = source.Height,
            Level = source.Level,
            Original = source.Original,
            HasScalingMatrix = source.HasScalingMatrix,
            Profile = source.Profile,
            ScanType = source.ScanType,
            RefFrames = source.RefFrames,
            Width = source.Width,
            DisplayTitle = source.DisplayTitle ?? string.Empty,
            ExtendedDisplayTitle = source.ExtendedDisplayTitle!,
            Selected = source.Selected,
            Forced = source.Forced,
            Channels = source.Channels,
            AudioChannelLayout = source.AudioChannelLayout,
            SamplingRate = source.SamplingRate,
            CanAutoSync = source.CanAutoSync?.Bool ?? (source.CanAutoSync?.AllowSyncOneOf == AllowSyncOneOf.Enabled),
            HearingImpaired = source.HearingImpaired,
            Dub = source.Dub,
            Title = source.Title,
            BitrateMode = source.BitrateMode?.ToString().ToLowerInvariant(),
        };

    public static LibraryMediaItemStreamDTO ToItemStreamDTO(this PlexStream source) =>
        new()
        {
            Id = source.Id,
            Key = source.Key,
            StreamType = MapStreamType(source.StreamType),
            Default = source.Default,
            Codec = source.Codec,
            Format = source.Format,
            Index = source.Index,
            Bitrate = source.Bitrate ?? 0,
            Language = source.Language ?? string.Empty,
            LanguageTag = source.LanguageTag ?? string.Empty,
            LanguageCode = source.LanguageCode ?? string.Empty,
            DOVIBLCompatID = source.DOVIBLCompatID,
            DOVIBLPresent = source.DOVIBLPresent,
            DOVIELPresent = source.DOVIELPresent,
            DOVILevel = source.DOVILevel,
            DOVIPresent = source.DOVIPresent,
            DOVIProfile = source.DOVIProfile,
            DOVIRPUPresent = source.DOVIRPUPresent,
            DOVIVersion = source.DOVIVersion,
            BitDepth = source.BitDepth,
            ChromaLocation = source.ChromaLocation,
            ChromaSubsampling = source.ChromaSubsampling,
            CodedHeight = source.CodedHeight,
            CodedWidth = source.CodedWidth,
            ColorPrimaries = source.ColorPrimaries,
            ColorRange = source.ColorRange,
            ColorSpace = source.ColorSpace,
            ColorTrc = source.ColorTrc,
            FrameRate = source.FrameRate,
            Height = source.Height,
            Level = source.Level,
            Original = source.Original,
            HasScalingMatrix = source.HasScalingMatrix,
            Profile = source.Profile,
            ScanType = source.ScanType,
            RefFrames = source.RefFrames,
            Width = source.Width,
            DisplayTitle = source.DisplayTitle,
            ExtendedDisplayTitle = source.ExtendedDisplayTitle!,
            Selected = source.Selected,
            Forced = source.Forced,
            Channels = source.Channels,
            AudioChannelLayout = source.AudioChannelLayout,
            SamplingRate = source.SamplingRate,
            CanAutoSync = source.CanAutoSync?.Bool ?? (source.CanAutoSync?.AllowSyncOneOf == AllowSyncOneOf.Enabled),
            HearingImpaired = source.HearingImpaired,
            Dub = source.Dub,
            Title = source.Title,
            BitrateMode = source.BitrateMode?.ToString().ToLowerInvariant(),
        };

    private static VideoQuality ResolveVideoQuality(string? resolution, int? width, int? height, string? file)
    {
        var quality = resolution.ToVideoQuality();
        if (quality != VideoQuality.Unknown)
            return quality;

        if (width is > 0 || height is > 0)
        {
            var byWidth = width is > 0
                ? PlexApiFixesExtensions.ToVideoQualityByWidth(width.Value)
                : VideoQuality.Unknown;
            var byHeight = height is > 0
                ? PlexApiFixesExtensions.ToVideoQualityByHeight(height.Value)
                : VideoQuality.Unknown;
            return byWidth > byHeight ? byWidth : byHeight;
        }

        return file.ParseQualityFromFileName().ToVideoQuality();
    }

    private static bool ShouldInferVideoQuality(
        PlexMediaType mediaType,
        string? subtype,
        PlexMediaType? typeOverride
    ) =>
        typeOverride is null
        && (mediaType is PlexMediaType.Movie or PlexMediaType.Episode or PlexMediaType.OtherVideos)
        && subtype != PlexMediaType.PhotoImage.ToPlexApiString();

    private static List<MetaDataGuidsDTO> MapExternalGuids(List<DetailGuid>? guids) =>
        guids?.Where(x => !string.IsNullOrWhiteSpace(x.Id)).Select(x => new MetaDataGuidsDTO(x.Id!)).ToList() ?? [];

    private static List<MetaDataGuidsDTO> MapExternalGuids(List<ExternalGuid>? guids) =>
        guids?.Where(x => !string.IsNullOrWhiteSpace(x.Id)).Select(x => new MetaDataGuidsDTO(x.Id)).ToList() ?? [];

    private static int ParseRatingKey(string? ratingKey) => int.TryParse(ratingKey, out var parsed) ? parsed : -1;

    private static StreamType MapStreamType(int? streamType) =>
        streamType switch
        {
            (int)StreamType.Video => StreamType.Video,
            (int)StreamType.Audio => StreamType.Audio,
            (int)StreamType.Subtitle => StreamType.Subtitle,
            (int)StreamType.Lyrics => StreamType.Lyrics,
            _ => StreamType.Unknown,
        };

    private static LibraryMediaItemGenreDTO MapGenre(string name) =>
        new()
        {
            Name = name,
            PlexId = -1,
            Filter = string.Empty,
            Key = name.ToMd5Hash(),
        };

    private static LibraryMediaItemCountryDTO MapCountry(string name) =>
        new()
        {
            Name = name,
            PlexId = -1,
            Filter = string.Empty,
            Key = name.ToMd5Hash(),
        };

    private static LibraryMediaItemRoleDTO MapRole(string name) =>
        new()
        {
            Name = name,
            PlexId = -1,
            Role = null,
            Filter = null,
            Thumb = null,
            Key = name.ToMd5Hash(),
        };
}
