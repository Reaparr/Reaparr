namespace Reaparr.Application;

internal static class MovieDownloadParts
{
    internal static List<PlexMovieMediaData> Select(PlexMovie movie, int? requestedDataId)
    {
        var files = movie.MediaDataList;
        var selected = requestedDataId is { } id ? files.FirstOrDefault(x => x.Id == id) : null;
        selected ??= files.MaxBy(x => ((int)x.VideoQuality, x.Id));
        return selected is null ? [] : files.Where(x => x.PlexApiMediaId == selected.PlexApiMediaId).ToList();
    }
}
