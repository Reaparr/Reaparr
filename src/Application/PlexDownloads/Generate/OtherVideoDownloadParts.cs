namespace Reaparr.Application;

internal static class OtherVideoDownloadParts
{
    internal static ICollection<PlexOtherVideoMediaData> Select(PlexOtherVideo video, int? requestedDataId)
    {
        var files = video.MediaDataList;
        if (files.Count <= 1)
            return files;

        var selected = requestedDataId is { } id ? files.FirstOrDefault(x => x.Id == id) : null;
        selected ??= files.MaxBy(x => ((int)x.VideoQuality, x.Id));
        var mediaId = selected!.PlexApiMediaId;
        return files.Where(x => x.PlexApiMediaId == mediaId).ToList();
    }
}
