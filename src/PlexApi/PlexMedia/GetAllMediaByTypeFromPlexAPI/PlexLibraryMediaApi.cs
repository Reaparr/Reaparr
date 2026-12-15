using System.Globalization;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

internal static class PlexLibraryMediaApi
{
    internal static PhotoMetadataPage? ToPhotoPage(this LibrarySectionListingResponseMediaContainer? container) =>
        container is null
            ? null
            : new PhotoMetadataPage(
                container.Offset,
                container.Size,
                container.TotalSize,
                container.Directory?.Select(PhotoMetadataItem.From).ToList(),
                container.Metadata?.Select(PhotoMetadataItem.From).ToList(),
                container.Photo?.Select(PhotoMetadataItem.From).ToList(),
                container.Video?.Select(PhotoMetadataItem.From).ToList()
            );

    internal static PhotoMetadataPage? ToPhotoPage(this LibraryBrowseResponseMediaContainer? container) =>
        container is null
            ? null
            : new PhotoMetadataPage(
                container.Offset,
                container.Size,
                container.TotalSize,
                container.Directory?.Select(PhotoMetadataItem.From).ToList(),
                container.Metadata?.Select(PhotoMetadataItem.From).ToList(),
                container.Photo?.Select(PhotoMetadataItem.From).ToList(),
                container.Video?.Select(PhotoMetadataItem.From).ToList()
            );

    internal static PhotoMetadataPage? ToPhotoPage(this MetadataBrowseResponseMediaContainer? container) =>
        container is null
            ? null
            : new PhotoMetadataPage(
                container.Offset,
                container.Size,
                container.TotalSize,
                container.Directory?.Select(PhotoMetadataItem.From).ToList(),
                container.Metadata?.Select(PhotoMetadataItem.From).ToList(),
                container.Photo?.Select(PhotoMetadataItem.From).ToList(),
                container.Video?.Select(PhotoMetadataItem.From).ToList()
            );

    internal static async Task<Result<List<PlexLibraryMediaItem>>> ReadPhotoPagesAsync(
        Func<int, Task<Result<PhotoMetadataPage?>>> readPage,
        PlexMediaType missingType,
        string description,
        CancellationToken ct
    )
    {
        var items = new List<PlexLibraryMediaItem>();
        var offset = 0;
        long? total = null;
        HashSet<string>? windows = null;
        while (true)
        {
            if (ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

            var response = await readPage(offset);
            if (response.IsCancelledOrFailed)
                return response.LogIfFailed().ToResult<List<PlexLibraryMediaItem>>();
            var page = response.Value;
            if (page is null || page.Offset is < 0 || page.Size is < 0 || page.TotalSize is < 0)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>($"Plex returned invalid {description} pagination values")
                    .LogError();
            if ((page.Offset ?? offset) != offset)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>($"Plex returned an unexpected {description} offset")
                    .LogError();
            if (offset > 0 && page.Offset is null && page.TotalSize is null)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>(
                        $"Plex returned unpaged {description} metadata after pagination started"
                    )
                    .LogError();
            if (total.HasValue && page.TotalSize != total)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>(
                        $"Plex changed or omitted the {description} total during enumeration"
                    )
                    .LogError();

            var window = offset == 0 ? items : new List<PlexLibraryMediaItem>();
            AppendPhotoItems(window, page.Directory, PlexLibraryMediaItemOrigin.Directory, missingType);
            AppendPhotoItems(window, page.Metadata, PlexLibraryMediaItemOrigin.Metadata, missingType);
            AppendPhotoItems(window, page.Photo, PlexLibraryMediaItemOrigin.Photo, missingType);
            AppendPhotoItems(window, page.Video, PlexLibraryMediaItemOrigin.Video, missingType);
            var end = (long)offset + window.Count;
            total ??= page.TotalSize;
            if (page.Size.HasValue && page.Size != window.Count)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>(
                        $"Plex returned a {description} size inconsistent with its item window"
                    )
                    .LogError();
            if (end > total || end > int.MaxValue)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>(
                        $"Plex returned a {description} window beyond its reported total or paging range"
                    )
                    .LogError();
            if (window.Count == 0 && end < total)
                return Result
                    .Fail<List<PlexLibraryMediaItem>>($"Plex returned an incomplete {description} page")
                    .LogError();

            var complete = window.Count == 0 || end == total || (page.Offset is null && page.TotalSize is null);
            if (offset == 0 && complete)
                return Result.Ok(items);

            if (window.Count > 0)
            {
                windows ??= [];
                var identity = string.Join("\u001f", window.Select(WindowItemIdentity).Order(StringComparer.Ordinal));
                if (!windows.Add(identity))
                    return Result
                        .Fail<List<PlexLibraryMediaItem>>($"Plex returned a repeated nonempty {description} window")
                        .LogError();
            }

            if (offset > 0)
                items.AddRange(window);
            if (complete)
                return Result.Ok(items);
            offset = (int)end;
        }
    }

    private static string WindowItemIdentity(PlexLibraryMediaItem item)
    {
        var metadata = item.Metadata;
        var media = metadata.Media?.FirstOrDefault();
        var part = media?.Parts.FirstOrDefault();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{item.Origin}\u001e{metadata.RatingKey}\u001e{metadata.Key}\u001e{metadata.Type}\u001e{metadata.Subtype}\u001e{metadata.Media?.Count}\u001e{media?.Id}\u001e{part?.Id}\u001e{part?.Key}"
        );
    }

    private static void AppendPhotoItems(
        List<PlexLibraryMediaItem> items,
        List<PhotoMetadataItem>? source,
        PlexLibraryMediaItemOrigin origin,
        PlexMediaType missingType
    )
    {
        if (source is null)
            return;
        foreach (var metadata in source)
            items.Add(NormalizePhotoItem(metadata, origin, missingType));
    }

    internal static PlexLibraryMediaItem NormalizePhotoItem(
        PhotoMetadataItem metadata,
        PlexLibraryMediaItemOrigin origin,
        PlexMediaType missingType
    )
    {
        var type = metadata.Type?.Trim().ToLowerInvariant();
        var mediaType = type switch
        {
            null or "" when string.Equals(metadata.Subtype?.Trim(), "photo", StringComparison.OrdinalIgnoreCase) =>
                PlexMediaType.PhotoImage,
            null or "" when origin == PlexLibraryMediaItemOrigin.Photo => PlexMediaType.PhotoImage,
            null or "" when origin == PlexLibraryMediaItemOrigin.Video => PlexMediaType.OtherVideos,
            null or "" when origin == PlexLibraryMediaItemOrigin.Directory => (PlexMediaType?)null,
            null or "" => missingType,
            "photo" or "image" => PlexMediaType.PhotoImage,
            "clip" or "video" or "movie" => PlexMediaType.OtherVideos,
            "photoalbum" or "album" => PlexMediaType.PhotoAlbum,
            _ => null,
        };
        var ratingKey = int.TryParse(
            metadata.RatingKey,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var key
        )
            ? key
            : 0;
        var shape =
            metadata.Media is { Count: > 0 } ? PlexLibraryMediaItemShape.Asset
            : ratingKey > 0
            && !string.IsNullOrWhiteSpace(metadata.Key)
            && type is null or "" or "photo" or "image" or "photoalbum" or "album" or "directory"
                ? PlexLibraryMediaItemShape.Album
            : string.IsNullOrWhiteSpace(metadata.RatingKey)
            && !string.IsNullOrWhiteSpace(metadata.Key)
            && (origin == PlexLibraryMediaItemOrigin.Directory || type is null or "" or "folder" or "directory")
                ? PlexLibraryMediaItemShape.Folder
            : PlexLibraryMediaItemShape.Unknown;
        return new PlexLibraryMediaItem(metadata, origin, mediaType, shape, ratingKey);
    }

    internal enum PlexLibraryMediaItemOrigin
    {
        Directory,
        Metadata,
        Photo,
        Video,
    }

    internal enum PlexLibraryMediaItemShape
    {
        Unknown,
        Folder,
        Album,
        Asset,
    }

    internal sealed record PhotoMetadataPage(
        long? Offset,
        long? Size,
        long? TotalSize,
        List<PhotoMetadataItem>? Directory,
        List<PhotoMetadataItem>? Metadata,
        List<PhotoMetadataItem>? Photo,
        List<PhotoMetadataItem>? Video
    );

    internal sealed record PhotoMediaPart(long? Id, string? Key, string? File, long? Size, int? Duration);

    internal sealed record PhotoMedia(long? Id, int? Duration, List<PhotoMediaPart> Parts);

    internal sealed class PhotoMetadataItem
    {
        private readonly ListedMetadata? _listed;
        private readonly BrowseMetadata? _browseMetadata;
        private readonly Metadata? _browse;

        private PhotoMetadataItem(ListedMetadata listed)
        {
            _listed = listed;
            RatingKey = listed.RatingKey;
            Key = listed.Key;
            Type = listed.Type;
            Subtype = listed.Subtype;
            Summary = listed.Summary;
            LibrarySectionId = listed.LibrarySectionID;
            Media = listed
                .Media?.Select(m => new PhotoMedia(
                    m.Id,
                    m.Duration,
                    m.Part?.Select(p => new PhotoMediaPart(p.Id, p.Key, p.File, p.Size, p.Duration)).ToList() ?? []
                ))
                .ToList();
        }

        private PhotoMetadataItem(BrowseMetadata browse)
        {
            _browseMetadata = browse;
            RatingKey = browse.RatingKey;
            Key = browse.Key;
            Type = browse.Type;
            Subtype = browse.Subtype;
            Summary = browse.Summary;
            LibrarySectionId = browse.LibrarySectionID;
            Media = browse
                .Media?.Select(m => new PhotoMedia(
                    m.Id,
                    m.Duration,
                    m.Part?.Select(p => new PhotoMediaPart(p.Id, p.Key, p.File, p.Size, p.Duration)).ToList() ?? []
                ))
                .ToList();
        }

        private PhotoMetadataItem(Metadata browse)
        {
            _browse = browse;
            RatingKey = browse.RatingKey;
            Key = browse.Key;
            Type = browse.Type;
            Subtype = browse.Subtype;
            Summary = browse.Summary;
            LibrarySectionId = browse.LibrarySectionID;
            Media = browse
                .Media?.Select(m => new PhotoMedia(
                    m.Id,
                    m.Duration,
                    m.Part?.Select(p => new PhotoMediaPart(p.Id, p.Key, p.File, p.Size, p.Duration)).ToList() ?? []
                ))
                .ToList();
        }

        public static PhotoMetadataItem From(ListedMetadata listed) => new(listed);

        public static PhotoMetadataItem From(BrowseMetadata browse) => new(browse);

        public static PhotoMetadataItem From(Metadata browse) => new(browse);

        public string? RatingKey { get; }

        public string? Key { get; }

        public string? Type { get; }

        public string? Subtype { get; }

        public string? Summary { get; }

        public long? LibrarySectionId { get; }

        public List<PhotoMedia>? Media { get; }

        public LibraryMediaItemDTO ToMediaItemDTO(PlexMediaType mediaType) =>
            _listed is not null ? _listed.ToMediaItemDTO(mediaType)
            : _browseMetadata is not null ? _browseMetadata.ToMediaItemDTO(mediaType)
            : _browse!.ToMediaItemDTO(mediaType);
    }

    internal sealed record PlexLibraryMediaItem(
        PhotoMetadataItem Metadata,
        PlexLibraryMediaItemOrigin Origin,
        PlexMediaType? MediaType,
        PlexLibraryMediaItemShape Shape,
        int RatingKey
    );
}

internal sealed record PlexLibraryMediaPage(IReadOnlyList<LibraryMediaItemDTO> Items, int? Total);
