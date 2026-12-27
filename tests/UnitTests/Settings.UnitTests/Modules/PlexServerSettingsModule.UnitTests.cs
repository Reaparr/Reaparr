using System.ComponentModel;
using Reaparr.Settings.Contracts;

namespace Reaparr.Settings.UnitTests;

public class PlexServerSettingsModuleUnitTests : BaseUnitTest<PlexServerSettingsModule>
{
    [Test]
    public void ShouldRenameAServerByItsMachineIdentifier_WhenItDoesNotExist()
    {
        // Arrange
        var sut = PlexServerSettingsModule.Create();
        var machineIdentifier = "test";

        // Act
        sut.SetServerName(machineIdentifier, "test-name");

        // Assert
        sut.GetServerNameAlias(machineIdentifier).ShouldBe("test-name");
        sut.Data.Count.ShouldBe(1);
    }

    [Test]
    public void ShouldRenameAServerByItsMachineIdentifier_WhenItAlreadyExists()
    {
        // Arrange
        var sut = PlexServerSettingsModule.Create();
        var machineIdentifier = "test";
        sut.SetServerName(machineIdentifier, "test-name");

        // Act
        sut.SetServerName(machineIdentifier, "test-name-2");

        // Assert
        sut.GetServerNameAlias(machineIdentifier).ShouldBe("test-name-2");
        sut.Data.Count.ShouldBe(1);
    }

    [Test]
    public void ShouldReturnDownloadSchedule_WhenServerHasConfiguredSchedule()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["00:00"] = DownloadSchedule.Pause, ["06:00"] = 400 },
            },
        };
        var sut = new PlexServerSettingsModule
        {
            Data = [PlexServerSettingItemModule.Create("test-name", "machine1") with { DownloadSchedule = schedule }],
        };

        // Act
        var downloadSchedule = sut.GetDownloadSchedule("machine1");

        // Assert
        downloadSchedule.ShouldBe(schedule);
        sut.GetDownloadSchedule("missing").ShouldBeNull();
        sut.Data.Count.ShouldBe(1);
    }

    [Test]
    public void ShouldPublishExplicitPropertyNames_WhenServerSettingsChange()
    {
        // Arrange
        var sut = PlexServerSettingsModule.Create();
        var propertyNames = new List<string?>();
        ((INotifyPropertyChanged)sut).PropertyChanged += (_, args) => propertyNames.Add(args.PropertyName);

        // Act
        sut.SetServerName("machine1", "test-name");

        // Assert
        propertyNames.ShouldBe([
            nameof(PlexServerSettingsModule.Data),
            nameof(PlexServerSettingItemModule.PlexServerName),
        ]);
        sut.Data.Count.ShouldBe(1);
    }
}
