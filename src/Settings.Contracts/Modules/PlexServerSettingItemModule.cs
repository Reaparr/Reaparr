namespace Reaparr.Settings.Contracts;

public record PlexServerSettingItemModule : BaseSettingsModule<PlexServerSettingItemModule>
{
    public static PlexServerSettingItemModule Create(string plexServerName, string machineIdentifier) =>
        new()
        {
            PlexServerName = plexServerName,
            MachineIdentifier = machineIdentifier,
            DownloadSpeedLimit = 0,
            AllowStreamDownloader = false,
        };

    // User-defined alias. Leave it empty to display the current name from Plex.
    public required string PlexServerName
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;

    public required string MachineIdentifier { get; init; }

    public required int DownloadSpeedLimit
    {
        get;
        set => SetProperty(ref field, value);
    }

    public ServerDownloadSchedule? DownloadSchedule { get; init; }

    public required bool AllowStreamDownloader
    {
        get;
        set => SetProperty(ref field, value);
    }
}
