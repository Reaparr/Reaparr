namespace Reaparr.Application;

internal static class EpisodeDownloadParts
{
    internal sealed record QueuedVersion(Guid RootId, VideoQuality VideoQuality, int? MissingDataId);

    internal static async Task<ILookup<int, QueuedVersion>> GetQueuedVersionsAsync(
        IReaparrDbContext db,
        IQueryable<PlexTvShowEpisode> episodes,
        IntegrationIdentity? integration,
        CancellationToken cancellationToken
    )
    {
        // A queued part reserves its version, not every file in that version.
        var versions = await (
            from file in db.DownloadTaskTvShowEpisodeFile.WhereIntegrationOwnershipMatches(integration)
            where file.DownloadStatus == DownloadStatus.Queued
            join episode in episodes
                on new
                {
                    file.PlexServerId,
                    file.PlexLibraryId,
                    file.PlexApiRatingKey,
                } equals new
                {
                    episode.PlexServerId,
                    episode.PlexLibraryId,
                    episode.PlexApiRatingKey,
                }
            select new
            {
                episode.Id,
                RootId = file.Parent!.Parent!.ParentId,
                file.VideoQuality,
                MissingDataId = episode
                    .MediaDataList.Where(part =>
                        part.PlexApiMediaId == file.PlexApiMediaId
                        && !file.Parent!.Children.Any(existing =>
                            existing.PlexApiMediaId == part.PlexApiMediaId
                            && existing.PlexApiPartId == part.PlexApiPartId
                        )
                    )
                    .OrderBy(part => part.Id)
                    .Select(part => (int?)part.Id)
                    .FirstOrDefault(),
            }
        )
            .Distinct()
            .OrderBy(x => x.MissingDataId)
            .ToListAsync(cancellationToken);
        return versions.ToLookup(x => x.Id, x => new QueuedVersion(x.RootId, x.VideoQuality, x.MissingDataId));
    }

    internal static ICollection<PlexTvShowEpisodeMediaData> Select(PlexTvShowEpisode episode, int? requestedDataId)
    {
        var files = episode.MediaDataList;
        if (files.Count <= 1)
            return files;

        var selected = requestedDataId is { } id ? files.FirstOrDefault(x => x.Id == id) : null;
        selected ??= files.MaxBy(x => ((int)x.VideoQuality, x.Id));
        var mediaId = selected!.PlexApiMediaId;
        return files.Where(x => x.PlexApiMediaId == mediaId).ToList();
    }
}
