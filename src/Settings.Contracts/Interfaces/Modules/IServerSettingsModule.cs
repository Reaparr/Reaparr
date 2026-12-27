namespace Reaparr.Settings.Contracts;

public interface IServerSettingsModule : IServerSettings
{
    ServerDownloadSchedule? GetDownloadSchedule(string machineIdentifier);

    void SetServerName(string machineIdentifier, string serverName = "");

    string GetServerNameAlias(string machineIdentifier);

    bool GetAllowStreamDownloader(string machineIdentifier);
}
