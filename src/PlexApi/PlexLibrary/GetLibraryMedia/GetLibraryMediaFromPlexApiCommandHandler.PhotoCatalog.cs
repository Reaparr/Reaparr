using OpenPlexApi.Client;
using PhotoItem = Reaparr.PlexApi.PlexLibraryMediaApi.PlexLibraryMediaItem;
using PhotoItemShape = Reaparr.PlexApi.PlexLibraryMediaApi.PlexLibraryMediaItemShape;

namespace Reaparr.PlexApi;

public partial class GetLibraryMediaFromPlexApiCommandHandler
{
    private LibraryMetadata PublishPhotoCatalog(PhotoCatalogState state)
    {
        var library = state.Library;
        BuildPhotoFolders(library, state.Assets.Values);
        foreach (var album in state.Albums.Values.OrderBy(x => x.PlexApiRatingKey))
            library.PhotoAlbums.Add(album);

        var clipCount = 0;
        foreach (var asset in state.Assets.Values.OrderBy(x => x.Entity.PlexApiRatingKey))
        {
            library.PhotoMediaData.Add(asset.Entity);
            if (asset.Entity.AssetKind == PhotoAssetKind.VideoClip)
                clipCount++;

            if (asset.AlbumKeys is null)
                continue;
            foreach (var albumKey in asset.AlbumKeys)
            {
                var album = state.Albums[albumKey];
                var membership = new PlexPhotoAlbumMembership
                {
                    PlexPhotoAlbumId = 0,
                    PlexPhotoMediaDataId = 0,
                    PlexPhotoAlbum = album,
                    PlexPhotoMediaData = asset.Entity,
                };
                album.Memberships.Add(membership);
                asset.Entity.AlbumMemberships.Add(membership);
            }
        }

        return new LibraryMetadata(library) { PhotoClipCount = clipCount };
    }

    private static Result MergePhotoAsset(PhotoItem item, int? albumKey, PhotoCatalogState catalog)
    {
        var ratingKey = item.RatingKey;
        if (!catalog.Assets.TryGetValue(ratingKey, out var state))
        {
            state = new PhotoAssetState(item.Metadata.ToPlexPhotoMediaData(item.MediaType!.Value));
            if (!catalog.PartIds.Add(state.Entity.PlexApiPartId))
                return Result
                    .Fail("Plex returned duplicate photo part identity {PlexApiPartId}", state.Entity.PlexApiPartId)
                    .LogError();
            catalog.Assets.Add(ratingKey, state);
        }
        else if (!AreEquivalentPhotoAssets(state.Entity, item))
        {
            return Result
                .Fail(
                    "Plex returned conflicting single-file representations for photo asset {PlexApiRatingKey}",
                    ratingKey
                )
                .LogError();
        }

        if (albumKey.HasValue)
            (state.AlbumKeys ??= []).Add(albumKey.Value);
        return Result.Ok();
    }

    private static Result ValidatePhotoItem(PhotoItem item, int sectionId)
    {
        var metadata = item.Metadata;
        if (metadata.LibrarySectionId is { } owner && owner != sectionId)
            return Result.Fail("Plex returned photo metadata belonging to another library").LogError();

        switch (item.Shape)
        {
            case PhotoItemShape.Folder:
            case PhotoItemShape.Album:
                return Result.Ok();
            case PhotoItemShape.Asset:
            {
                var media = metadata.Media;
                if (item.RatingKey <= 0)
                    return Result.Fail("Plex returned a photo asset without a positive rating key").LogError();
                if (media is not { Count: 1 } || media[0].Parts.Count != 1)
                    return Result
                        .Fail("Plex photo assets must contain exactly one Media item with exactly one Part")
                        .LogError();

                var mediaItem = media[0];
                var part = mediaItem.Parts[0];
                if (
                    mediaItem.Id is not (> 0 and <= int.MaxValue)
                    || part.Id is not (> 0 and <= int.MaxValue)
                    || string.IsNullOrWhiteSpace(part.Key)
                )
                    return Result
                        .Fail("Plex returned a photo asset without valid single-file transfer identity")
                        .LogError();
                if (IsPhotoChildrenKey(metadata.Key) || item.MediaType == PlexMediaType.PhotoAlbum)
                    return Result.Fail("Plex returned a photo album with asset parts").LogError();
                return item.MediaType is PlexMediaType.PhotoImage or PlexMediaType.OtherVideos
                    ? Result.Ok()
                    : Result.Fail("Plex returned an unknown photo asset type").LogError();
            }
            default:
                if (string.IsNullOrWhiteSpace(metadata.RatingKey))
                    return string.IsNullOrWhiteSpace(metadata.Key)
                        ? Result.Fail("Plex returned a photo navigation item without a key").LogError()
                        : Result.Fail("Plex returned a navigation item with an unsupported type").LogError();
                return item.RatingKey > 0 && !string.IsNullOrWhiteSpace(metadata.Key)
                    ? Result.Fail("Plex returned an unsupported photo album type").LogError()
                    : Result.Fail("Plex returned metadata without an asset or album shape").LogError();
        }
    }

    private static bool AreEquivalentPhotoAssets(PlexPhotoMediaData existing, PhotoItem observation)
    {
        var media = observation.Metadata.Media![0];
        var part = media.Parts[0];
        var (kind, sourcePath, size, duration) = PlexMediaDataMapper.GetPhotoAssetFields(
            observation.MediaType!.Value,
            part.File,
            part.Size,
            part.Duration,
            media.Duration
        );
        return existing.PlexApiMediaId == media.Id
            && existing.PlexApiPartId == part.Id
            && existing.AssetKind == kind
            && AreEquivalentPhotoSourcePaths(existing.SourcePath, sourcePath)
            && existing.Key == part.Key
            && existing.Size == size
            && existing.Duration == duration;
    }

    private static bool AreEquivalentPhotoSourcePaths(string? existing, string? observed)
    {
        if (existing == observed)
            return true;
        if (existing is null || observed is null)
            return false;
        if (
            !existing.TryCreatePhotoRootIdentity(out var existingIdentity, out _, out _)
            || !observed.TryCreatePhotoRootIdentity(out var observedIdentity, out _, out _)
        )
            return false;
        return existingIdentity == observedIdentity;
    }

    private void BuildPhotoFolders(PlexLibrary library, IEnumerable<PhotoAssetState> assets)
    {
        var roots = library.PhotoFolders.Where(x => x.ParentId is null).ToList();
        foreach (var root in roots)
        {
            root.PlexLibraryId = library.Id;
            root.PlexServerId = library.PlexServerId;
        }

        var foldersByIdentity = roots.ToDictionary(x => (x.RootIdentityKey!, x.RelativePath), x => x);
        foreach (var state in assets)
        {
            var asset = state.Entity;
            asset.PlexLibraryId = library.Id;
            asset.PlexServerId = library.PlexServerId;
            var sourcePath = asset.SourcePath;
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                _log.Here()
                    .Debug(
                        "Photo asset {PlexApiRatingKey} has no Plex source path; retaining it without a folder",
                        asset.PlexApiRatingKey
                    );
                continue;
            }

            if (!sourcePath.TryResolvePhotoSourcePath(roots, out var match))
            {
                _log.Here()
                    .Warning(
                        "Unable to map photo asset {PlexApiRatingKey} source path {SourcePath}; retaining it without a folder",
                        asset.PlexApiRatingKey,
                        sourcePath
                    );
                continue;
            }

            var current = match.Root;
            var displayPath = match.RelativePath.AsSpan();
            var canonicalPath = match.CanonicalRelativePath;
            for (var slash = canonicalPath.IndexOf('/'); slash >= 0; slash = canonicalPath.IndexOf('/', slash + 1))
            {
                var relativePath = canonicalPath[..slash];
                var displayEnd = displayPath.IndexOf('/');
                var key = (match.Root.RootIdentityKey!, relativePath);
                if (!foldersByIdentity.TryGetValue(key, out var folder))
                {
                    folder = new PlexPhotoFolder
                    {
                        PlexLibraryId = library.Id,
                        PlexServerId = library.PlexServerId,
                        Parent = current,
                        RelativePath = relativePath,
                        Title = displayPath[..displayEnd].ToString(),
                    };
                    current.Children.Add(folder);
                    foldersByIdentity.Add(key, folder);
                    library.PhotoFolders.Add(folder);
                }

                current = folder;
                displayPath = displayPath[(displayEnd + 1)..];
            }

            asset.PlexPhotoFolder = current;
            current.Files.Add(asset);
        }
    }

    private sealed class PhotoCatalogState
    {
        public PhotoCatalogState(PlexLibrary library, int sectionId, IPlexClient client)
        {
            Library = library;
            SectionId = sectionId;
            Client = client;
            EnqueueFolder(new PhotoFolderNavigation(null, [], PHOTO_ROOT_PARENT_TOKEN));
        }

        public PlexLibrary Library { get; }
        public int SectionId { get; }
        public IPlexClient Client { get; }
        public Dictionary<int, PlexPhotoAlbum> Albums { get; } = [];
        public Dictionary<int, PhotoAssetState> Assets { get; } = [];
        private HashSet<string> QueuedFolderParents { get; } = [];
        private Queue<PhotoFolderNavigation> PendingFolderQueue { get; } = [];
        public HashSet<(int AlbumId, string Identity)> AlbumNavigationKeys { get; } = [];
        public HashSet<int> PartIds { get; } = [];
        public HashSet<string> ActiveFolderParents { get; } = [];
        public HashSet<string> CompletedFolderParents { get; } = [];

        public void EnqueueFolder(PhotoFolderNavigation navigation)
        {
            if (QueuedFolderParents.Add(navigation.Identity))
                PendingFolderQueue.Enqueue(navigation);
        }

        public bool TryDequeueFolder(out PhotoFolderNavigation navigation) =>
            PendingFolderQueue.TryDequeue(out navigation!);
    }

    private sealed class PhotoAssetState
    {
        public PhotoAssetState(PlexPhotoMediaData entity)
        {
            Entity = entity;
        }

        public PlexPhotoMediaData Entity { get; }
        public HashSet<int>? AlbumKeys { get; set; }
    }
}
