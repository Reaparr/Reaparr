namespace Reaparr.Settings.Contracts;

public record PlexServerSettingsModule
    : BaseSettingsModule<PlexServerSettingsModule>,
        IBaseSettingsModule<PlexServerSettingsModule>,
        IServerSettingsModule
{
    public required List<PlexServerSettingItemModule> Data { get; init; } = [];

    public static PlexServerSettingsModule Create() => new() { Data = [] };

    #region Public Methods

    public ServerDownloadSchedule? GetDownloadSchedule(string machineIdentifier) =>
        Data.Find(x => x.MachineIdentifier == machineIdentifier)?.DownloadSchedule;

    public string GetServerNameAlias(string machineIdentifier) =>
        FindOrAddServerSettingsModel(machineIdentifier)?.PlexServerName ?? string.Empty;

    public bool GetAllowStreamDownloader(string machineIdentifier) =>
        FindOrAddServerSettingsModel(machineIdentifier)?.AllowStreamDownloader ?? false;

    public void SetServerName(string machineIdentifier, string serverName = "")
    {
        var model = FindOrAddServerSettingsModel(machineIdentifier);
        if (model is null)
            return;

        if (model.PlexServerName != serverName)
        {
            model.PlexServerName = serverName;
            OnPropertyChanged(nameof(model.PlexServerName));
        }
    }

    #endregion

    #region Private Methods

    private PlexServerSettingItemModule? FindOrAddServerSettingsModel(string machineIdentifier)
    {
        if (machineIdentifier == string.Empty)
            return null;

        var serverSettingsModel = Data.FirstOrDefault(x => x.MachineIdentifier == machineIdentifier);
        if (serverSettingsModel is not null)
            return serverSettingsModel;

        Data.Add(PlexServerSettingItemModule.Create(string.Empty, machineIdentifier));

        OnPropertyChanged(nameof(Data));

        return Data.Last();
    }

    #endregion
}
