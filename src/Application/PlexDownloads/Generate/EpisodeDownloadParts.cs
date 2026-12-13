namespace Reaparr.Application;

internal static class EpisodeDownloadParts
{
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
