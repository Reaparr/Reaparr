namespace Reaparr.Domain;

/// <summary>
/// Defines keys for current settings and startup metadata published to PostHog person profiles.
/// </summary>
public static class TelemetryProfileProperty
{
    // Keep Reaparr's established PostHog nickname key, even though the default display lookup uses "name".
    public const string Name = "$name";
    public const string TelemetryEnabled = "telemetry_enabled";
    public const string HasDownloadSchedule = "has_download_schedule";
    public const string HasServerScheduleOverride = "has_server_schedule_override";
    public const string SettingsPrefix = "settings.";
    public const string HeaderAuthentication = SettingsPrefix + "authenticationSettings.headerAuthentication";
    public const string Runtime = "runtime";
    public const string BuildTime = "buildtime";
}
