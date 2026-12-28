namespace Reaparr.Application.Contracts;

public static class DownloadMediaExtensions
{
    /// <summary>
    /// Merges the <see cref="DownloadMediaDTO"/>s by PlexServerId and <see cref="PlexMediaType"/>.
    /// </summary>
    /// <param name="source"></param>
    /// <param name="type"></param>
    /// <returns></returns>
    public static List<DownloadMediaDTO> Merge(this List<DownloadMediaDTO> source, PlexMediaType type)
    {
        var typedList = source.FindAll(x => x.Type == type);

        var result = new List<DownloadMediaDTO>();

        foreach (
            var (plexServerId, selectionKind) in typedList.Select(x => (x.PlexServerId, x.SelectionKind)).Distinct()
        )
        {
            var plexLibraryIds = typedList.Select(x => x.PlexLibraryId).Distinct().ToList();
            result.Add(
                new DownloadMediaDTO
                {
                    MediaIds = typedList
                        .FindAll(x => x.PlexServerId == plexServerId && x.SelectionKind == selectionKind)
                        .SelectMany(x => x.MediaIds)
                        .ToList(),
                    PlexServerId = plexServerId,
                    PlexLibraryId = plexLibraryIds.Count > 1 ? 0 : plexLibraryIds.FirstOrDefault(),
                    Type = type,
                    Qualities = typedList
                        .FindAll(x => x.PlexServerId == plexServerId && x.SelectionKind == selectionKind)
                        .SelectMany(x => x.Qualities)
                        .ToList(),
                    KeepCompletedInDownloadFolder = typedList
                        .FindAll(x => x.PlexServerId == plexServerId && x.SelectionKind == selectionKind)
                        .Any(x => x.KeepCompletedInDownloadFolder),
                    SelectionKind = selectionKind,
                }
            );
        }

        return result;
    }

    public static List<DownloadMediaDTO> MergeAndGroupList(this List<DownloadMediaDTO> downloadMediaList) =>
        GroupSelections(downloadMediaList, musicOnly: false);

    /// <summary>
    /// Merges music selections while keeping placement choices scoped to each media identity.
    /// </summary>
    public static List<DownloadMediaDTO> MergeMusicSelections(this List<DownloadMediaDTO> downloadMediaList) =>
        GroupSelections(
            downloadMediaList.Where(x =>
                x.Type is PlexMediaType.MusicArtist or PlexMediaType.MusicAlbum or PlexMediaType.MusicTrack
            ),
            musicOnly: true
        );

    private static List<DownloadMediaDTO> GroupSelections(IEnumerable<DownloadMediaDTO> selections, bool musicOnly)
    {
        var result = new List<DownloadMediaDTO>();
        foreach (
            var group in selections.GroupBy(x => new
            {
                x.PlexServerId,
                x.PlexLibraryId,
                x.Type,
                x.SelectionKind,
            })
        )
        {
            var ids = group.SelectMany(x => x.MediaIds).Distinct();
            // A selector belongs to the DTO that selected its media, not every sibling in the library.
            var qualities = new List<PlexMediaQualityDTO>();
            foreach (var selection in group)
            {
                if (selection.Qualities.Count == 0)
                    continue;
                var selectedIds =
                    selection.Qualities.Count > 1 && selection.MediaIds.Count > 1
                        ? selection.MediaIds.ToHashSet()
                        : null;
                foreach (var quality in selection.Qualities)
                    if (selectedIds?.Contains(quality.MediaId) ?? selection.MediaIds.Contains(quality.MediaId))
                        qualities.Add(quality);
            }
            var merged = group.First() with { Qualities = qualities };
            if (
                !musicOnly
                && group.Key.Type
                    is not (
                        PlexMediaType.TvShow
                        or PlexMediaType.Season
                        or PlexMediaType.Episode
                        or PlexMediaType.Movie
                        or PlexMediaType.OtherVideos
                    )
            )
            {
                result.Add(
                    merged with
                    {
                        MediaIds = ids.ToList(),
                        KeepCompletedInDownloadFolder = group.Any(x => x.KeepCompletedInDownloadFolder),
                    }
                );
                continue;
            }

            var keptMediaIds = group
                .Where(x => x.KeepCompletedInDownloadFolder)
                .SelectMany(x => x.MediaIds)
                .ToHashSet();
            foreach (var placement in ids.GroupBy(keptMediaIds.Contains))
                result.Add(
                    merged with
                    {
                        MediaIds = placement.ToList(),
                        KeepCompletedInDownloadFolder = placement.Key,
                    }
                );
        }

        return result;
    }
}
