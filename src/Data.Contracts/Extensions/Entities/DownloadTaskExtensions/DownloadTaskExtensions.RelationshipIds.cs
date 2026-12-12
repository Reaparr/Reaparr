namespace Reaparr.Data.Contracts;

public static partial class DownloadTaskExtensions
{
    /// <summary>
    /// Assigns the Plex server and library IDs to each task and its loaded descendants.
    /// </summary>
    public static void SetRelationshipIds<T>(this ICollection<T> downloadTasks, int plexServerId, int plexLibraryId)
        where T : DownloadTaskBase
    {
        foreach (var task in downloadTasks)
            SetRelationshipIds(task, plexServerId, plexLibraryId);
    }

    private static void SetRelationshipIds(DownloadTaskBase task, int plexServerId, int plexLibraryId)
    {
        task.PlexServerId = plexServerId;
        task.PlexLibraryId = plexLibraryId;

        if (task is DownloadTaskParentBase parent)
        {
            foreach (var child in parent.GetChildren())
                SetRelationshipIds(child, plexServerId, plexLibraryId);
        }
    }
}
