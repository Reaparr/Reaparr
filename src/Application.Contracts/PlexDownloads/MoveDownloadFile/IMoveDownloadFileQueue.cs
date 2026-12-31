namespace Reaparr.Application.Contracts;

public interface IMoveDownloadFileQueue
{
    /// <summary>
    /// Will check for any downloadTask that has finished downloading and start a moveDownloadJob for it.
    /// </summary>
    /// <returns> Result with the DownloadTaskKey that was started or a warning if no DownloadTask was found. </returns>
    Task<Result> CheckMoveDownloadFileJobQueue() => CheckMoveDownloadFileJobQueue(CancellationToken.None);

    /// <summary>Skip the firing that requested continuation: Quartz still owns its file until the job returns.</summary>
    Task<Result> CheckMoveDownloadFileJobQueue(CancellationToken cancellationToken, Guid? executingFileId = null);

    /// <summary>Coalesces move-queue checks until the last overlapping control operation finishes.</summary>
    IAsyncDisposable DeferChecks();
}
