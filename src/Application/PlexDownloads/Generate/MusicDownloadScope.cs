namespace Reaparr.Application;

internal static class MusicDownloadScope
{
    // Validate explicit selections outside the expanded subtree before its tracks are committed.
    internal static async Task<Result> ValidateChildrenAsync(
        IReaparrDbContext db,
        List<DownloadMediaDTO> selections,
        PlexMediaType parentType,
        CancellationToken cancellationToken
    )
    {
        foreach (var selection in selections)
        {
            int matched;
            if (selection.Type == PlexMediaType.MusicAlbum && parentType == PlexMediaType.MusicArtist)
                matched = await db.PlexMusicAlbums.CountAsync(
                    x =>
                        selection.MediaIds.Contains(x.Id)
                        && x.PlexLibraryId == selection.PlexLibraryId
                        && x.PlexServerId == selection.PlexServerId
                        && x.PlexLibrary!.PlexServerId == selection.PlexServerId
                        && x.PlexLibrary.Type == PlexMediaType.MusicArtist
                        && x.PlexArtist!.PlexServerId == selection.PlexServerId
                        && !x.Tracks.Any(t => t.PlexServerId != selection.PlexServerId && t.MediaDataList.Any()),
                    cancellationToken
                );
            else if (selection.Type == PlexMediaType.MusicTrack)
                matched = await db.PlexMusicTracks.CountAsync(
                    x =>
                        selection.MediaIds.Contains(x.Id)
                        && x.PlexLibraryId == selection.PlexLibraryId
                        && x.PlexServerId == selection.PlexServerId
                        && x.PlexLibrary!.PlexServerId == selection.PlexServerId
                        && x.PlexLibrary.Type == PlexMediaType.MusicArtist
                        && x.PlexAlbum!.PlexServerId == selection.PlexServerId
                        && x.PlexAlbum!.PlexArtist!.PlexServerId == selection.PlexServerId,
                    cancellationToken
                );
            else
                continue;

            if (matched != selection.MediaIds.Count)
                return ResultExtensions
                    .Create400BadRequestResult(
                        "Every selected Music item must belong to the requested library and server."
                    )
                    .LogError();
        }

        return Result.Ok();
    }
}
