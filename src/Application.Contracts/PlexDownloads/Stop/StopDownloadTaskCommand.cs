namespace Reaparr.Application.Contracts;

/// <summary>
/// Stops and disposes of the PlexDownloadClient executing the <see cref="DownloadTaskGeneric"/> if it is downloading.
/// </summary>
/// <param name="DownloadTaskGuid">The id of the <see cref="DownloadTaskGeneric"/> to stop.</param>
/// <param name="DeleteFiles">When true, deletes partially downloaded files.</param>
public record StopDownloadTaskCommand(Guid DownloadTaskGuid, bool DeleteFiles = true) : ICommand<Result>
{
    public StopDownloadTaskCommand(DownloadTaskKey key, bool deleteFiles = true)
        : this(key.Id, deleteFiles)
    {
        ResolvedKey = key;
    }

    public DownloadTaskKey? ResolvedKey { get; }

    // Explicit torrent removal also owns a retained file if finalization wins the stop race.
    public bool DeleteCompletedFile { get; init; }

    public bool PartialsOnly { get; init; }

    public bool RequireCleanRestart { get; init; }

    public IReadOnlySet<Guid>? SelectedDescendantIds { get; init; }
}
