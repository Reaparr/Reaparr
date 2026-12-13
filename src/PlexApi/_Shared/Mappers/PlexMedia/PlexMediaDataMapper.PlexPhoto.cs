using System.Globalization;

namespace Reaparr.PlexApi;

public static partial class PlexMediaDataMapper
{
    public static List<PlexPhotoMediaData> ToPlexPhotoMediaDataList(this List<LibraryMediaItemDTO> source) =>
        source.Select(value => value.ToPlexPhotoMediaData()).ToList();

    internal static PlexPhotoMediaData ToPlexPhotoMediaData(
        this PlexLibraryMediaApi.PhotoMetadataItem source,
        PlexMediaType mediaType
    ) => source.ToMediaItemDTO(mediaType).ToPlexPhotoMediaData(source.Summary);

    public static PlexPhotoMediaData ToPlexPhotoMediaData(this LibraryMediaItemDTO source) =>
        source.ToPlexPhotoMediaData(source.Summary);

    private static PlexPhotoMediaData ToPlexPhotoMediaData(this LibraryMediaItemDTO source, string? summary)
    {
        if (source.Media.Count != 1 || source.Media[0].Parts.Count != 1)
            throw new InvalidOperationException(
                "Plex photo assets must contain exactly one Media item with exactly one Part"
            );

        var media = source.Media[0];
        var part = media.Parts[0];
        var (kind, sourcePath, size, duration) = GetPhotoAssetFields(
            source.Type,
            part.File,
            part.Size,
            part.Duration,
            media.Duration
        );

        return new PlexPhotoMediaData
        {
            PlexLibraryId = 0,
            PlexServerId = 0,
            PlexApiRatingKey = source.RatingKey,
            PlexApiMediaId = media.Id,
            PlexApiPartId = part.Id,
            AssetKind = kind,
            Title = source.Title,
            SearchTitle = source.SearchTitle,
            Summary = summary,
            HasThumb = !string.IsNullOrWhiteSpace(source.Thumb),
            AddedAt = source.AddedAt,
            UpdatedAt = source.UpdatedAt,
            OriginallyAvailableAt = ParseOriginalDate(source.OriginallyAvailableAt),
            SourcePath = sourcePath,
            OriginalFilename = sourcePath.GetSourcePathLeafName(),
            Key = part.Key,
            Size = size,
            Container = string.IsNullOrWhiteSpace(part.Container) ? media.Container : part.Container,
            Width = media.Width > 0 ? media.Width : null,
            Height = media.Height > 0 ? media.Height : null,
            Duration = duration,
            VideoCodec = string.IsNullOrWhiteSpace(media.VideoCodec) ? null : media.VideoCodec,
            AudioCodec = string.IsNullOrWhiteSpace(media.AudioCodec) ? null : media.AudioCodec,
        };
    }

    internal static (PhotoAssetKind Kind, string? SourcePath, long Size, int? Duration) GetPhotoAssetFields(
        PlexMediaType type,
        string? file,
        long? size,
        int? partDuration,
        int? mediaDuration
    ) =>
        (
            type is PlexMediaType.OtherVideos or PlexMediaType.Movie ? PhotoAssetKind.VideoClip : PhotoAssetKind.Image,
            string.IsNullOrWhiteSpace(file) ? null : file,
            Math.Max(0, size ?? 0),
            partDuration > 0 ? partDuration
            : mediaDuration > 0 ? mediaDuration
            : null
        );

    private static DateTime? ParseOriginalDate(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed
        )
            ? parsed.UtcDateTime
            : null;
}
