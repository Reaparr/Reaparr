namespace Reaparr.SignalR;

public interface IDownloadHubClient
{
    /// <summary>
    ///  Sends a server download progress update to the front-end.
    /// </summary>
    /// <param name="messagePackDTO"></param>
    /// <param name="cancellationToken"> The <see cref="CancellationToken"/> to use.</param>
    Task ServerDownloadProgress(
        ServerDownloadProgressMessagePackDTO messagePackDTO,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Sends a download patch update to the front-end.
    /// </summary>
    Task DownloadPatch(DownloadPatchMessagePackDTO messagePackDTO, CancellationToken cancellationToken = default);

    /// <summary>
    ///  Sends a download task update to the front-end.
    /// </summary>
    /// <param name="downloadTask"> The <see cref="DownloadTaskDTO"/> to send.</param>
    /// <param name="cancellationToken"> The <see cref="CancellationToken"/> to use.</param>
    Task DownloadTaskUpdate(DownloadTaskDTO downloadTask, CancellationToken cancellationToken = default);
}
