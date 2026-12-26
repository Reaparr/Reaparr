using System.Reactive.Linq;

namespace Reaparr.Settings.Contracts;

public record PlexServerSettingsModule
    : BaseSettingsModule<PlexServerSettingsModule>,
        IBaseSettingsModule<PlexServerSettingsModule>,
        IServerSettingsModule
{
    public required List<PlexServerSettingItemModule> Data { get; init; } = [];

    public static PlexServerSettingsModule Create() => new() { Data = [] };

    #region Public Methods

    public IObservable<int> GetDownloadSpeedLimitObservable(string machineIdentifier)
    {
        FindOrAddServerSettingsModel(machineIdentifier);

        return HasChanged
            .SelectMany(x => x.Data)
            .Where(x => x.MachineIdentifier == machineIdentifier)
            .Select(x => x.DownloadSpeedLimit)
            .DistinctUntilChanged();
    }

    public ServerDownloadSchedule? GetDownloadSchedule(string machineIdentifier) =>
        Data.Find(x => x.MachineIdentifier == machineIdentifier)?.DownloadSchedule;

    public int GetDownloadSpeedLimit(string machineIdentifier) =>
        FindOrAddServerSettingsModel(machineIdentifier)?.DownloadSpeedLimit ?? 0;

    public string GetServerNameAlias(string machineIdentifier) =>
        FindOrAddServerSettingsModel(machineIdentifier)?.PlexServerName ?? string.Empty;

    public bool GetAllowStreamDownloader(string machineIdentifier) =>
        FindOrAddServerSettingsModel(machineIdentifier)?.AllowStreamDownloader ?? false;

    public void SetDownloadSpeedLimit(string machineIdentifier, int downloadSpeedLimit = 0)
    {
        var model = FindOrAddServerSettingsModel(machineIdentifier);
        if (model is null)
            return;

        if (model.DownloadSpeedLimit != downloadSpeedLimit)
        {
            model.DownloadSpeedLimit = downloadSpeedLimit;
            OnPropertyChanged(nameof(model.DownloadSpeedLimit));
        }
    }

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
