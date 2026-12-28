namespace Reaparr.Settings.Contracts;

/// <summary>An enabled override replaces the entire global week, including its shared speed budget.</summary>
public sealed record ServerDownloadSchedule : DownloadSchedule
{
    public bool UseReaparrTime { get; init; }

    public static bool IsValid(ServerDownloadSchedule? schedule) => schedule is null || IsValidDays(schedule.Days);
}
