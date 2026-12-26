namespace Reaparr.Settings.Contracts;

public sealed record ServerDownloadSchedule
{
    public required bool Enabled { get; init; }
    public string? TimeZone { get; init; }
    public required List<ServerDownloadWindow> Windows { get; init; }
}

/// <summary>ISO weekdays (Monday = 1). The end is exclusive and may cross midnight.</summary>
public sealed record ServerDownloadWindow
{
    public required List<int> Days { get; init; }
    public required int FromMinute { get; init; }
    public required int UntilMinute { get; init; }
}
