using System.Globalization;
using OpenPlexApi.Client;
using OpenPlexApi.Model;
using PhotoItem = Reaparr.PlexApi.PlexLibraryMediaApi.PlexLibraryMediaItem;
using PhotoItemShape = Reaparr.PlexApi.PlexLibraryMediaApi.PlexLibraryMediaItemShape;

namespace Reaparr.PlexApi;

public partial class GetLibraryMediaFromPlexApiCommandHandler
{
    private static readonly PlexMediaType[] _photoMediaTypes =
    [
        PlexMediaType.PhotoImage,
        PlexMediaType.PhotoAlbum,
        PlexMediaType.OtherVideos,
    ];

    private async Task<Result<LibraryMetadata>> PopulatePhotoLibraryAsync(PlexLibrary library, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

        if (
            !int.TryParse(library.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sectionId)
            || sectionId <= 0
        )
            return Result.Fail<LibraryMetadata>($"Photo library key '{library.Key}' is not numeric").LogError();

        var clientResult = await _plexApiClientFactory.CreateClientAsync(
            library.PlexServerId,
            new PlexApiClientOptions
            {
                PlexLibraryId = library.Id,
                Timeout = 30,
                RetryCount = 1,
            },
            ct
        );
        if (clientResult.IsCancelledOrFailed)
            return clientResult.LogIfFailed().ToResult<LibraryMetadata>();

        using var client = clientResult.Value;
        var state = new PhotoCatalogState(library, sectionId, client);
        foreach (var mediaType in _photoMediaTypes)
        {
            var pageResult = await PlexLibraryMediaApi.ReadPhotoPagesAsync(
                async offset =>
                {
                    var response = await state
                        .Client.Content.ListContentAsync(
                            sectionId,
                            xPlexContainerStart: offset,
                            xPlexContainerSize: 100,
                            type: mediaType == PlexMediaType.OtherVideos
                                ? MediaType.Clip
                                : (MediaType)mediaType.ToPlexMetadataTypeId(),
                            sort: "titleSort:asc",
                            includeMeta: BoolInt.True,
                            includeGuids: BoolInt.True,
                            cancellationToken: ct
                        )
                        .ToResponse();
                    return response.Map(static value => value.MediaContainer.ToPhotoPage());
                },
                mediaType,
                "photo media",
                ct
            );
            if (pageResult.IsCancelledOrFailed)
                return pageResult.LogIfFailed().ToResult<LibraryMetadata>();

            foreach (var item in pageResult.Value)
            {
                if (ct.IsCancellationRequested)
                    return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

                var itemResult = await ProcessPhotoItemAsync(item, state, ct);
                if (itemResult.IsCancelledOrFailed)
                    return itemResult.LogIfFailed();
            }
        }

        while (state.TryDequeueFolder(out var pendingFolder))
        {
            var folderResult = await ReadPhotoFolderTreeAsync(pendingFolder, state, ct);
            if (folderResult.IsCancelledOrFailed)
                return folderResult.LogIfFailed();
        }

        // Once we attach children to the library roots, finish publishing the graph as one unit.
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

        return PublishPhotoCatalog(state);
    }

    private async ValueTask<Result> ProcessPhotoItemAsync(PhotoItem item, PhotoCatalogState state, CancellationToken ct)
    {
        var validationResult = ValidatePhotoItem(item, state.SectionId);
        if (validationResult.IsCancelledOrFailed)
            return validationResult.LogIfFailed();

        switch (item.Shape)
        {
            case PhotoItemShape.Folder:
                if (!TryGetPhotoFolderNavigation(item.Metadata.Key, state.SectionId, out var folderNavigation))
                    return Result.Fail("Plex returned a photo folder without a valid parent token").LogError();

                state.EnqueueFolder(folderNavigation);
                return Result.Ok();
            case PhotoItemShape.Asset:
                return MergePhotoAsset(item, null, state);
            case PhotoItemShape.Album:
                return await ReadPhotoAlbumAsync(item, state, ct);
            default:
                return Result.Fail("Plex returned an unsupported photo item shape").LogError();
        }
    }

    private async Task<Result> ReadPhotoAlbumAsync(PhotoItem item, PhotoCatalogState state, CancellationToken ct)
    {
        if (!TryGetPhotoAlbumNavigation(item.Metadata.Key, out var navigation))
            return Result.Fail("Plex returned a photo album without a valid children token").LogError();

        var ratingKey = item.RatingKey;
        if (!state.AlbumNavigationKeys.Add((ratingKey, navigation.Identity)))
            return Result.Ok();

        if (!state.Albums.ContainsKey(ratingKey))
        {
            var album = item.Metadata.ToPlexPhotoAlbum(item.MediaType ?? PlexMediaType.PhotoAlbum);
            album.PlexLibraryId = state.Library.Id;
            album.PlexServerId = state.Library.PlexServerId;
            state.Albums.Add(ratingKey, album);
        }

        var children = await ReadPhotoChildrenAsync(
            state,
            navigation.AdditionalQuery,
            ReadPageAsync,
            "photo album children",
            ct
        );
        if (children.IsCancelledOrFailed)
            return children.LogIfFailed().ToResult();

        foreach (var child in children.Value)
        {
            if (ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

            var validation = ValidatePhotoItem(child, state.SectionId);
            if (validation.IsCancelledOrFailed)
                return validation.LogIfFailed();
            if (child.Shape == PhotoItemShape.Album)
            {
                var nestedAlbumResult = await ReadPhotoAlbumAsync(child, state, ct);
                if (nestedAlbumResult.IsCancelledOrFailed)
                    return nestedAlbumResult.LogIfFailed();
                continue;
            }

            if (child.Shape == PhotoItemShape.Folder)
            {
                if (!TryGetPhotoFolderNavigation(child.Metadata.Key, state.SectionId, out var folderNavigation))
                    return Result.Fail("Plex returned a photo folder without a valid parent token").LogError();

                state.EnqueueFolder(folderNavigation);
                continue;
            }

            var merge = MergePhotoAsset(child, ratingKey, state);
            if (merge.IsCancelledOrFailed)
                return merge;
        }

        return Result.Ok();

        async Task<Result<PlexLibraryMediaApi.PhotoMetadataPage?>> ReadPageAsync(IPlexClient client, int offset)
        {
            var response = await client
                .Library.GetMetadataChildrenAsync(
                    navigation.RequestId,
                    xPlexContainerStart2: offset,
                    xPlexContainerSize2: 100,
                    includeMeta: BoolInt.True,
                    cancellationToken: ct
                )
                .ToResponse();
            return response.Map(static value => value.MediaContainer.ToPhotoPage());
        }
    }

    private async Task<Result> ReadPhotoFolderTreeAsync(
        PhotoFolderNavigation navigation,
        PhotoCatalogState state,
        CancellationToken ct
    )
    {
        var identity = navigation.Identity;
        if (state.CompletedFolderParents.Contains(identity))
            return Result.Ok();
        if (!state.ActiveFolderParents.Add(identity))
            return Result
                .Fail("Plex returned a cyclic photo folder navigation path at '{Identity}'", identity)
                .LogError();

        var pageResult = await ReadPhotoChildrenAsync(
            state,
            navigation.AdditionalQuery,
            ReadPageAsync,
            "photo folder",
            ct
        );
        if (pageResult.IsCancelledOrFailed)
            return pageResult.LogIfFailed().ToResult();

        foreach (var item in pageResult.Value)
        {
            if (ct.IsCancellationRequested)
                return ResultExtensions.TaskIsCancelled(nameof(GetLibraryMediaFromPlexApiCommand)).LogIfFailed();

            var validationResult = ValidatePhotoItem(item, state.SectionId);
            if (validationResult.IsCancelledOrFailed)
                return validationResult.LogIfFailed();

            if (item.Shape == PhotoItemShape.Asset)
            {
                var mergeResult = MergePhotoAsset(item, null, state);
                if (mergeResult.IsCancelledOrFailed)
                    return mergeResult;
                continue;
            }

            if (item.Shape == PhotoItemShape.Album)
            {
                var albumResult = await ReadPhotoAlbumAsync(item, state, ct);
                if (albumResult.IsCancelledOrFailed)
                    return albumResult.LogIfFailed();
                continue;
            }
            if (!TryGetPhotoFolderNavigation(item.Metadata.Key, state.SectionId, out var childNavigation))
                return Result.Fail("Plex returned a photo folder without a valid parent token").LogError();

            var childResult = await ReadPhotoFolderTreeAsync(childNavigation, state, ct);
            if (childResult.IsCancelledOrFailed)
                return childResult.LogIfFailed();
        }

        state.ActiveFolderParents.Remove(identity);
        state.CompletedFolderParents.Add(identity);
        return Result.Ok();

        async Task<Result<PlexLibraryMediaApi.PhotoMetadataPage?>> ReadPageAsync(IPlexClient client, int offset)
        {
            var response = await client
                .Library.GetSectionFolderAsync(
                    state.SectionId,
                    offset,
                    100,
                    navigation.Parent is null ? default : new Option<string>(navigation.Parent),
                    BoolInt.True,
                    ct
                )
                .ToResponse();
            return response.Map(static value => value.MediaContainer.ToPhotoPage());
        }
    }

    private async Task<Result<List<PhotoItem>>> ReadPhotoChildrenAsync(
        PhotoCatalogState state,
        IReadOnlyList<KeyValuePair<string, string>> additionalQuery,
        Func<IPlexClient, int, Task<Result<PlexLibraryMediaApi.PhotoMetadataPage?>>> readPage,
        string description,
        CancellationToken ct
    )
    {
        if (additionalQuery.Count == 0)
            return await ReadPagesAsync(state.Client);

        var scoped = await _plexApiClientFactory.CreateClientAsync(
            state.Library.PlexServerId,
            new PlexApiClientOptions
            {
                PlexLibraryId = state.Library.Id,
                Timeout = 30,
                AdditionalQuery = additionalQuery,
            },
            ct
        );
        if (scoped.IsCancelledOrFailed)
            return scoped.LogIfFailed().ToResult<List<PhotoItem>>();

        using var client = scoped.Value;
        return await ReadPagesAsync(client);

        Task<Result<List<PhotoItem>>> ReadPagesAsync(IPlexClient pageClient) =>
            PlexLibraryMediaApi.ReadPhotoPagesAsync(
                offset => readPage(pageClient, offset),
                PlexMediaType.PhotoImage,
                description,
                ct
            );
    }
}
