using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Autofac;
using Reaparr.Environment;
using Reaparr.Settings.Contracts;

namespace Reaparr.Settings.UnitTests;

public class ConfigManagerMigrateLegacyFileNamesUnitTests : BaseUnitTest<ConfigManager>
{
    private readonly IPathProvider _pathProvider;

    public ConfigManagerMigrateLegacyFileNamesUnitTests()
    {
        _pathProvider = Mock.Container.Resolve<IPathProvider>();
    }

    private string ConfigDirectory => _pathProvider.ConfigDirectory;
    private string LegacyConfigPath => Path.Combine(ConfigDirectory, "PlexRipperSettings.json");
    private string ConfigPath => _pathProvider.ConfigFileLocation;
    private string LegacyDatabasePath => Path.Combine(ConfigDirectory, "PlexRipperDB.db");
    private string DatabasePath => _pathProvider.DatabasePath;

    [Test]
    public void ShouldRenameLegacyConfigFile_WhenOldExistsAndNewMissing()
    {
        // Arrange
        MockFileSystem? fileSystem = null;
        SetupDependencies(builder => builder.RegisterInstance<IUserSettings>(new UserSettings()));
        SetupFileSystem(system =>
        {
            fileSystem = system;
            system.AddDirectory(ConfigDirectory);
            system.AddFile(LegacyConfigPath, new MockFileData("{}"));
        });

        // Act
        var result = Sut.Setup();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        fileSystem.ShouldNotBeNull();
        fileSystem.FileExists(LegacyConfigPath).ShouldBeFalse();
        fileSystem.FileExists(ConfigPath).ShouldBeTrue();
    }

    [Test]
    public void ShouldNotThrow_WhenNoLegacyFilesPresent()
    {
        // Arrange
        MockFileSystem? fileSystem = null;
        SetupDependencies(builder => builder.RegisterInstance<IUserSettings>(new UserSettings()));
        SetupFileSystem(system =>
        {
            fileSystem = system;
            system.AddDirectory(ConfigDirectory);
        });

        // Act
        var result = Sut.Setup();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        fileSystem.ShouldNotBeNull();
        fileSystem.FileExists(ConfigPath).ShouldBeTrue();
    }

    [Test]
    public void ShouldRenameLegacyDatabaseFiles_WhenOldDbAndSidecarsExistAndNewMissing()
    {
        // Arrange
        var legacyWalPath = LegacyDatabasePath + "-wal";
        var legacyShmPath = LegacyDatabasePath + "-shm";
        var walPath = DatabasePath + "-wal";
        var shmPath = DatabasePath + "-shm";

        MockFileSystem? fileSystem = null;
        SetupDependencies(builder => builder.RegisterInstance<IUserSettings>(new UserSettings()));
        SetupFileSystem(system =>
        {
            fileSystem = system;
            system.AddDirectory(ConfigDirectory);
            system.AddFile(ConfigPath, new MockFileData("{}"));
            system.AddFile(LegacyDatabasePath, new MockFileData("legacy database"));
            system.AddFile(legacyWalPath, new MockFileData("legacy journal"));
            system.AddFile(legacyShmPath, new MockFileData("legacy index"));
        });

        // Act
        var result = Sut.Setup();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        fileSystem.ShouldNotBeNull();
        fileSystem.FileExists(LegacyDatabasePath).ShouldBeFalse();
        fileSystem.FileExists(legacyWalPath).ShouldBeFalse();
        fileSystem.FileExists(legacyShmPath).ShouldBeFalse();
        result.Errors.ShouldBeEmpty();
        fileSystem.File.ReadAllText(DatabasePath).ShouldBe("legacy database");
        fileSystem.File.ReadAllText(walPath).ShouldBe("legacy journal");
        fileSystem.File.ReadAllText(shmPath).ShouldBe("legacy index");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ShouldKeepSidecarsWithTheirDatabase_WhenBothMainFilesExist(bool activeWal)
    {
        // Arrange
        var legacy = new UserSettings();
        legacy.GeneralSettings.ActiveAccountId = 42;
        var loaded = new UserSettings();
        SetupDependencies(builder => builder.RegisterInstance<IUserSettings>(loaded));
        SetupFileSystem(system =>
        {
            system.AddFile(LegacyConfigPath, new MockFileData(UserSettingsSerializer.Serialize(legacy)));
            system.AddFile(LegacyDatabasePath, new MockFileData("legacy database"));
            system.AddFile(LegacyDatabasePath + "-wal", new MockFileData("legacy journal"));
            system.AddFile(LegacyDatabasePath + "-shm", new MockFileData("legacy index"));
            system.AddFile(DatabasePath, new MockFileData("active database"));
            if (activeWal)
                system.AddFile(DatabasePath + "-wal", new MockFileData("active journal"));
        });
        var file = Mock.Container.Resolve<IFile>();

        // Act
        var result = Sut.Setup();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        file.Exists(LegacyConfigPath).ShouldBeFalse();
        file.Exists(ConfigPath).ShouldBeTrue();
        loaded.GeneralSettings.ActiveAccountId.ShouldBe(42);
        file.ReadAllText(LegacyDatabasePath).ShouldBe("legacy database");
        file.ReadAllText(LegacyDatabasePath + "-wal").ShouldBe("legacy journal");
        file.ReadAllText(LegacyDatabasePath + "-shm").ShouldBe("legacy index");
        file.ReadAllText(DatabasePath).ShouldBe("active database");
        file.Exists(DatabasePath + "-shm").ShouldBeFalse();
        file.Exists(DatabasePath + "-wal").ShouldBe(activeWal);
        if (activeWal)
            file.ReadAllText(DatabasePath + "-wal").ShouldBe("active journal");
    }

    [Test]
    [Arguments("")]
    [Arguments("-wal")]
    [Arguments("-shm")]
    public void ShouldStopSetupAtFirstFailedRename_WithoutLosingDatabaseFiles(string failedSuffix)
    {
        // Arrange
        var suffixes = new[] { "", "-wal", "-shm" };
        SetupFileSystem(system =>
        {
            foreach (var suffix in suffixes)
                system.AddFile(LegacyDatabasePath + suffix, new MockFileData("legacy" + suffix));
        });
        var storedFile = Mock.Container.Resolve<IFile>();
        var failure = new UnauthorizedAccessException("Rename denied");
        var file = new Mock<IFile>(MockBehavior.Strict);
        file.Setup(x => x.Exists(It.IsAny<string>())).Returns<string>(storedFile.Exists);
        file.Setup(x => x.Move(It.IsAny<string>(), It.IsAny<string>())).Callback<string, string>(storedFile.Move);
        file.Setup(x => x.Move(LegacyDatabasePath + failedSuffix, DatabasePath + failedSuffix)).Throws(failure);
        var manager = new ConfigManager(
            Log,
            _pathProvider,
            new UserSettings(),
            file.Object,
            Mock.Container.Resolve<IPath>(),
            Mock.Container.Resolve<IDirectory>()
        );

        // Act
        var result = manager.Setup();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        var failedIndex = Array.IndexOf(suffixes, failedSuffix);
        for (var index = 0; index < suffixes.Length; index++)
        {
            var suffix = suffixes[index];
            file.Verify(
                x => x.Move(LegacyDatabasePath + suffix, DatabasePath + suffix),
                index <= failedIndex ? Times.Once() : Times.Never()
            );
            var moved = index < failedIndex;
            storedFile.Exists((moved ? LegacyDatabasePath : DatabasePath) + suffix).ShouldBeFalse();
            storedFile.ReadAllText((moved ? DatabasePath : LegacyDatabasePath) + suffix).ShouldBe("legacy" + suffix);
        }
        file.Verify(x => x.WriteAllText(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        storedFile.Exists(ConfigPath).ShouldBeFalse();
    }

    [Test]
    public void ShouldRenameOnlyWal_WhenOnlyWalPresent()
    {
        // Arrange
        var legacyWalPath = LegacyDatabasePath + "-wal";
        var walPath = DatabasePath + "-wal";
        var shmPath = DatabasePath + "-shm";

        MockFileSystem? fileSystem = null;
        SetupDependencies(builder => builder.RegisterInstance<IUserSettings>(new UserSettings()));
        SetupFileSystem(system =>
        {
            fileSystem = system;
            system.AddDirectory(ConfigDirectory);
            system.AddFile(ConfigPath, new MockFileData("{}"));
            system.AddFile(DatabasePath, new MockFileData("db"));
            system.AddFile(legacyWalPath, new MockFileData("wal"));
        });

        // Act
        var result = Sut.Setup();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        fileSystem.ShouldNotBeNull();
        fileSystem.FileExists(legacyWalPath).ShouldBeFalse();
        result.Errors.ShouldBeEmpty();
        fileSystem.File.ReadAllText(DatabasePath).ShouldBe("db");
        fileSystem.File.ReadAllText(walPath).ShouldBe("wal");
        fileSystem.FileExists(shmPath).ShouldBeFalse();
    }

    [Test]
    public void ShouldCreateConfigDirectory_WhenConfigDirectoryMissing()
    {
        // Arrange
        MockFileSystem? fileSystem = null;
        SetupDependencies(builder => builder.RegisterInstance<IUserSettings>(new UserSettings()));
        SetupFileSystem(system => fileSystem = system);

        // Act
        var result = Sut.Setup();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        fileSystem.ShouldNotBeNull();
        fileSystem.Directory.Exists(ConfigDirectory).ShouldBeTrue();
        fileSystem.FileExists(ConfigPath).ShouldBeTrue();
    }
}
