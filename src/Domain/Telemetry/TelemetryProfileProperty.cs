namespace Reaparr.Domain;

/// <summary>
/// Defines keys for current settings and startup metadata published to PostHog person profiles.
/// </summary>
public static class TelemetryProfileProperty
{
    public const string Name = "$name";
    public const string SettingsPrefix = "settings.";
    public const string HeaderAuthentication = SettingsPrefix + "authenticationSettings.headerAuthentication";
    public const string Runtime = "runtime";
    public const string BuildTime = "buildtime";
}
