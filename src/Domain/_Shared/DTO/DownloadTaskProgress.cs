namespace Reaparr.Domain;

public record DownloadTaskProgress : IDownloadTaskProgress
{
    /// <summary>The writer's claim, advanced after a successful reset. Zero is a valid revision.</summary>
    public long LifecycleRevision { get; init; }

    /// <inheritdoc/>
    public long DataTotal { get; set; }

    /// <inheritdoc/>
    public decimal Percentage { get; set; }

    /// <inheritdoc/>
    public long DataReceived { get; set; }

    /// <inheritdoc/>
    public long DownloadSpeed { get; set; }

    /// <inheritdoc/>
    public int TimeRemaining { get; set; }
}
