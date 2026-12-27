using System.IO.Abstractions;
using Autofac;
using Reaparr.Environment;
using Reaparr.Settings.Contracts;

namespace Reaparr.Settings.UnitTests;

public class ConfigManagerLoadConfigUnitTests : BaseUnitTest<ConfigManager>
{
    [Test]
    public void ShouldLoadSettingsAndSendToUserSettings_WhenSettingsCanBeReadFromFile()
    {
        // Arrange
        var settingsModel = FakeData.GetSettingsModel(new Seed(89944)).Generate();
        var settingsJson = UserSettingsSerializer.Serialize(settingsModel);
        var configPath = Mock.Container.Resolve<IPathProvider>().ConfigFileLocation;
        Mock.Mock<IFile>().Setup(x => x.ReadAllText(configPath)).Returns(settingsJson).Verifiable(Times.Once());
        var loaded = new UserSettings();
        Mock.Mock<IUserSettings>()
            .Setup(x => x.UpdateSettings(It.IsAny<ISettingsModel>()))
            .Returns<ISettingsModel>(loaded.UpdateSettings)
            .Verifiable(Times.Once());

        // Act
        var loadResult = Sut.LoadConfig();

        // Assert
        loadResult.IsSuccess.ShouldBeTrue();
        loadResult.Errors.ShouldBeEmpty();
        loaded.ToDTO().ShouldBeEquivalentTo(settingsModel.ToDTO());
        Mock.Mock<IFile>().Verify();
        Mock.Mock<IUserSettings>().Verify();
        Mock.Mock<IUserSettings>().Verify(x => x.Reset(), Times.Never);
    }

    [Test]
    public void ShouldResetSettings_WhenFailingToReadSettingsFromFile()
    {
        // Arrange
        var configPath = Mock.Container.Resolve<IPathProvider>().ConfigFileLocation;
        Mock.Mock<IFile>().Setup(x => x.ReadAllText(configPath)).Throws(new IOException("Cannot read settings"));

        // Were mocking other methods from ConfigManager, that's why we need to mock it manually here
        var sut = new Mock<ConfigManager>(
            MockBehavior.Strict,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IUserSettings>(),
            Mock.Container.Resolve<IFile>(),
            Mock.Container.Resolve<IPath>(),
            Mock.Container.Resolve<IDirectory>()
        );
        sut.Setup(x => x.ResetConfig()).Returns(Result.Ok);
        sut.Setup(x => x.LoadConfig()).CallBase();

        // Act
        var loadResult = sut.Object.LoadConfig();

        // Assert
        loadResult.IsSuccess.ShouldBeTrue();
        loadResult.Errors.ShouldBeEmpty();
        sut.Verify(x => x.ResetConfig(), Times.Once);
        Mock.Mock<IFile>().Verify(x => x.ReadAllText(configPath), Times.Once());
        Mock.Mock<IUserSettings>().Verify(x => x.UpdateSettings(It.IsAny<ISettingsModel>()), Times.Never());
    }

    [Test]
    public void ShouldResetSettingsWhenUserSettingsCouldNotBeSetFromJsonSerialization_WhenReadingInvalidParsedJsonSettings()
    {
        // Arrange
        var configPath = Mock.Container.Resolve<IPathProvider>().ConfigFileLocation;
        Mock.Mock<IFile>().Setup(x => x.ReadAllText(configPath)).Returns("{}");
        Mock.Mock<IUserSettings>()
            .Setup(x => x.UpdateSettings(It.IsAny<ISettingsModel>()))
            .Throws(new InvalidOperationException("Cannot apply settings"))
            .Verifiable(Times.Once());

        // Were mocking other methods from ConfigManager, that's why we need to mock it manually here
        var sut = new Mock<ConfigManager>(
            MockBehavior.Strict,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IUserSettings>(),
            Mock.Container.Resolve<IFile>(),
            Mock.Container.Resolve<IPath>(),
            Mock.Container.Resolve<IDirectory>()
        );
        sut.Setup(x => x.ResetConfig()).Returns(Result.Ok);
        sut.Setup(x => x.LoadConfig()).CallBase();

        // Act
        var loadResult = sut.Object.LoadConfig();

        // Assert
        loadResult.IsSuccess.ShouldBeTrue();
        loadResult.Errors.ShouldBeEmpty();
        sut.Verify(x => x.ResetConfig(), Times.Once);
        Mock.Mock<IUserSettings>().Verify();
    }

    [Test]
    [Arguments("@#$%^&")]
    [Arguments(
        """{"ServerSettings":{"Data":[null,{"MachineIdentifier":"office","PlexServerName":"Office","AllowStreamDownloader":true}]}}"""
    )]
    public void ShouldResetSettingsWhenSerializationThrowsException_WhenReadingInvalidJsonSettings(string json)
    {
        // Arrange
        var configPath = Mock.Container.Resolve<IPathProvider>().ConfigFileLocation;
        Mock.Mock<IFile>().Setup(x => x.ReadAllText(configPath)).Returns(json);

        // Were mocking other methods from ConfigManager, that's why we need to mock it manually here
        var sut = new Mock<ConfigManager>(
            MockBehavior.Strict,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IUserSettings>(),
            Mock.Container.Resolve<IFile>(),
            Mock.Container.Resolve<IPath>(),
            Mock.Container.Resolve<IDirectory>()
        );
        sut.Setup(x => x.ResetConfig()).Returns(Result.Ok);
        sut.Setup(x => x.LoadConfig()).CallBase();

        // Act
        var loadResult = sut.Object.LoadConfig();

        // Assert
        loadResult.IsSuccess.ShouldBeTrue();
        loadResult.Errors.ShouldBeEmpty();
        sut.Verify(x => x.ResetConfig(), Times.Once);
        Mock.Mock<IFile>().Verify(x => x.ReadAllText(configPath), Times.Once());
        Mock.Mock<IUserSettings>().Verify(x => x.UpdateSettings(It.IsAny<ISettingsModel>()), Times.Never());
    }
}
