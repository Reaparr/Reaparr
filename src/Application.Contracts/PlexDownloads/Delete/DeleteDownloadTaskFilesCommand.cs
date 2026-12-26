namespace Reaparr.Application.Contracts;

/// <summary>
/// Deletes the source files from the download directory for the given file-task keys.
/// This is needed when an external tool (e.g. Sonarr/Radarr) has already imported the files
/// and Reaparr receives a delete-torrent request with <c>deleteFiles=true</c> for tasks that are
/// not actively downloading/moving. Those non-active tasks are deleted without stop semantics,
/// so this command explicitly removes files that may still be present in the download directory.
/// Only file-type keys (<see cref="DownloadTaskType.MovieData"/>, <see cref="DownloadTaskType.EpisodeData"/>,
/// <see cref="DownloadTaskType.MusicTrackData"/>, <see cref="DownloadTaskType.PhotoAsset"/>, and
/// <see cref="DownloadTaskType.OtherVideoData"/> are supported.
/// </summary>
public record DeleteDownloadTaskFilesCommand(List<DownloadTaskKey> Keys) : ICommand<Result>
{
    /// <summary>Ordinary queue cleanup does not authorize removal of published files.</summary>
    public bool PartialsOnly { get; init; }

    public bool SkipCompletedFiles { get; init; }
    public bool PreservePlainFile { get; init; }
}
