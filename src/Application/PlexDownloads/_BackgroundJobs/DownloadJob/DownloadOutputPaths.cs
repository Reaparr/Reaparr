namespace Reaparr.Application;

/// <summary>Shared by direct and DASH clients until their writers have been disposed.</summary>
public sealed class DownloadOutputPaths
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _active = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
    );

    internal IDisposable? TryReserve(string output, string? resumeOutput = null)
    {
        var path = Path.GetFullPath(output);
        var resume = string.IsNullOrEmpty(resumeOutput) ? null : Path.GetFullPath(resumeOutput);
        lock (_gate)
        {
            if (_active.Contains(path) || (resume is not null && _active.Contains(resume)))
                return null;

            _active.Add(path);
            if (resume is not null)
                _active.Add(resume);
        }

        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (_gate)
            {
                _active.Remove(path);
                if (resume is not null)
                    _active.Remove(resume);
            }
        });
    }
}
