namespace Reaparr.Application;

internal static class TvDownloadScope
{
    // Check every explicit selection before a parent generator can persist any part of the tree.
    // A vanished catalog ID is ignored; an existing ID in a different scope must never be expanded.
    internal static async Task<Result> ValidateAsync(
        IReaparrDbContext db,
        List<DownloadMediaDTO> selections,
        CancellationToken cancellationToken
    )
    {
        foreach (var selection in selections)
        {
            var mismatch = selection.Type switch
            {
                PlexMediaType.TvShow => await HasForeignIds(db.PlexTvShows, selection, cancellationToken),
                PlexMediaType.Season => await HasForeignIds(db.PlexTvShowSeason, selection, cancellationToken),
                PlexMediaType.Episode => await HasForeignIds(db.PlexTvShowEpisodes, selection, cancellationToken),
                _ => false,
            };
            if (mismatch)
                return ResultExtensions
                    .Create400BadRequestResult(
                        "Every selected TV item must belong to the requested library and server."
                    )
                    .LogError();
        }

        return Result.Ok();
    }

    private static Task<bool> HasForeignIds<T>(
        IQueryable<T> media,
        DownloadMediaDTO selection,
        CancellationToken cancellationToken
    )
        where T : BasePlexMedia =>
        media.AnyAsync(
            x =>
                selection.MediaIds.Contains(x.Id)
                && (x.PlexLibraryId != selection.PlexLibraryId || x.PlexServerId != selection.PlexServerId),
            cancellationToken
        );
}
