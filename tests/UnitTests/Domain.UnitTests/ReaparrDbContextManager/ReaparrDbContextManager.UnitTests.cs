using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Autofac;
using Microsoft.Data.Sqlite;
using Reaparr.Data;
using Reaparr.Data.Contracts;
using Reaparr.Environment;
using Reaparr.Identity.Contracts;
using Reaparr.Settings.Contracts;

namespace Reaparr.Domain.UnitTests;

public class ReaparrDbContextManagerUnitTests : BaseUnitTest<ReaparrDbContextManager>
{
    private string DatabasePath => Mock.Container.Resolve<IPathProvider>().DatabasePath;

    private void SetupDatabaseLock()
    {
        var files = new MockFileSystem();
        files.AddDirectory(Mock.Container.Resolve<IPathProvider>().ConfigDirectory);
        var path = DatabasePath + ".migration.lock";
        Mock.Mock<IFile>()
            .Setup(x => x.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            .Returns(() => files.File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            .Verifiable(Times.Once());
    }

    [Test]
    public async Task ShouldLeaveDatabaseUntouched_WhenAnotherStartupOwnsTheLock()
    {
        // Arrange
        var path = DatabasePath + ".migration.lock";
        var failure = new IOException("Database setup already in progress");
        var file = Mock.Mock<IFile>();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        file.Setup(x => x.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            .Throws(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.SetupAsync(CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(failure);
        file.Verify();
        database.Verify(x => x.CanConnect(), Times.Never());
        database.Verify(x => x.ClearAbandonedMigrationLock(), Times.Never());
        database.Verify(x => x.EnsureDeleted(), Times.Never());
        database.Verify(x => x.Migrate(), Times.Never());
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Never());
    }

    [Test]
    [Arguments(5)]
    [Arguments(6)]
    public async Task ShouldNotResetDatabase_WhenMigrationLockCleanupEncountersContention(int sqliteErrorCode)
    {
        // Arrange
        SetupDatabaseLock();
        var file = Mock.Mock<IFile>();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        file.Setup(x => x.Exists(DatabasePath)).Returns(true).Verifiable(Times.Once());
        database.Setup(x => x.CanConnect()).Returns(true).Verifiable(Times.Once());
        database.Setup(x => x.IsInMemory()).Returns(false).Verifiable(Times.Once());
        var failure = new SqliteException("Locked", sqliteErrorCode);
        database
            .Setup(x => x.ClearAbandonedMigrationLock())
            .Returns(Result.Fail<int>(new ExceptionalError(failure)))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.SetupAsync(CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        file.Verify();
        database.Verify();
        database.Verify(x => x.CloseConnection(), Times.Never());
        database.Verify(x => x.EnsureDeleted(), Times.Never());
        database.Verify(x => x.Migrate(), Times.Never());
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Never());
    }

    [Test]
    public async Task ShouldConnectToDatabaseAndCheckToMigrate_WhenDatabaseAlreadyExists()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.ClearAbandonedMigrationLock())
            .Returns(Result.Ok(0))
            .Verifiable(Times.Once());
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns([]);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.CanConnect()).Returns(true);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns([]);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.CanConnect(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Never);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.CanConnect(), Times.Never);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Never);
    }

    [Test]
    public async Task ShouldCreateDatabase_WhenDatabaseDoesNotExist()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(false).Verifiable(Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["AuthMigration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Optimize(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(0));

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Once); // Database creation involves migration
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
    }

    [Test]
    public async Task ShouldFailToCreateDatabase_WhenExceptionIsThrown()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Migrate())
            .Throws(new Exception("Test Exception"))
            .Verifiable(Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Never);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Once);
    }

    [Test]
    [Arguments(null)]
    [Arguments(11)]
    [Arguments(26)]
    public async Task ShouldBackUpAndResetDatabase_WhenConnectionFailsOrLockCleanupDetectsCorruption(
        int? sqliteErrorCode
    )
    {
        // Arrange
        SetupDatabaseLock();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        database.Setup(x => x.CanConnect()).Returns(sqliteErrorCode.HasValue).Verifiable(Times.Once());
        if (sqliteErrorCode.HasValue)
        {
            var failure = new SqliteException("Corrupt database", sqliteErrorCode.Value);
            database.Setup(x => x.IsInMemory()).Returns(false).Verifiable(Times.Once());
            database
                .Setup(x => x.ClearAbandonedMigrationLock())
                .Returns(Result.Fail<int>(new ExceptionalError(failure)))
                .Verifiable(Times.Once());
        }
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(It.IsAny<string>())).Returns(true).Verifiable(Times.Exactly(5));
        var reset = new MockSequence();
        database.InSequence(reset).Setup(x => x.CloseConnection());
        file.InSequence(reset).Setup(x => x.Copy(DatabasePath, It.IsAny<string>()));
        file.InSequence(reset).Setup(x => x.Copy(DatabasePath + "-shm", It.IsAny<string>()));
        file.InSequence(reset).Setup(x => x.Copy(DatabasePath + "-wal", It.IsAny<string>()));
        database.InSequence(reset).Setup(x => x.EnsureDeleted()).Returns(Result.Ok(true));
        Mock.Mock<IDirectory>()
            .Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Returns(new Mock<IDirectoryInfo>().Object);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["AuthMigration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Optimize(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(0));
        Mock.Mock<IGeneralSettings>().SetupSet(x => x.FirstTimeSetup = true).Verifiable(Times.Once);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        file.Verify();
        file.Verify(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()), Times.Exactly(3));
        database.Verify();
        database.Verify(x => x.CloseConnection(), Times.Once());
        database.Verify(x => x.EnsureDeleted(), Times.Once());
        Mock.Mock<IAuthDbContextDatabase>().Verify();
        Mock.Mock<IGeneralSettings>().Verify();
    }

    [Test]
    public async Task ShouldMigrateReaparrDatabase_WhenPendingMigrationsExist()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.ClearAbandonedMigrationLock())
            .Returns(Result.Ok(0))
            .Verifiable(Times.Once());
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1", "Migration2"]);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Optimize(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(0));
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns([]);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Never);
    }

    [Test]
    public async Task ShouldMigrateAuthDatabase_WhenPendingMigrationsExist()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.ClearAbandonedMigrationLock())
            .Returns(Result.Ok(1))
            .Verifiable(Times.Once());
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns([]);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns(["AuthMigration1"]);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok()).Verifiable(Times.Once);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Never);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Once);
    }

    [Test]
    public async Task ShouldSkipMigration_WhenDatabaseIsInMemory()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(true);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns(["Migration1"]);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(true);
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns(["AuthMigration1"]);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Never);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Never);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldBackUpAndResetDatabase_WhenMigrationFails(bool authFails, bool throws)
    {
        // Arrange
        SetupDatabaseLock();
        var reaparr = Mock.Mock<IReaparrDbContextDatabase>();
        var auth = Mock.Mock<IAuthDbContextDatabase>();
        var file = Mock.Mock<IFile>();
        file.Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IDirectory>()
            .Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Returns(new Mock<IDirectoryInfo>().Object);
        Mock.Mock<IGeneralSettings>().SetupSet(x => x.FirstTimeSetup = true).Verifiable(Times.Once);
        reaparr.Setup(x => x.CanConnect()).Returns(true);
        reaparr.Setup(x => x.IsInMemory()).Returns(false);
        reaparr.Setup(x => x.ClearAbandonedMigrationLock()).Returns(Result.Ok(0)).Verifiable(Times.Once());
        auth.Setup(x => x.IsInMemory()).Returns(!authFails);
        reaparr.Setup(x => x.GetPendingMigrations()).Returns(authFails ? [] : ["Migration1"]);
        if (authFails)
            auth.SetupSequence(x => x.GetPendingMigrations()).Returns(["AuthMigration1"]).Returns([]).Returns([]);
        else
            auth.Setup(x => x.GetPendingMigrations()).Returns([]);

        if (authFails)
            auth.Setup(x => x.Migrate()).Returns(Result.Fail("Auth migration failed"));
        else if (throws)
            reaparr.SetupSequence(x => x.Migrate()).Throws<InvalidOperationException>().Returns(Result.Ok());
        else
            reaparr.SetupSequence(x => x.Migrate()).Returns(Result.Fail("Migration failed")).Returns(Result.Ok());

        reaparr.Setup(x => x.Optimize(It.IsAny<CancellationToken>())).ReturnsAsync(Result.Ok(0));

        var reset = new MockSequence();
        reaparr.InSequence(reset).Setup(x => x.CloseConnection());
        file.InSequence(reset).Setup(x => x.Copy(DatabasePath, It.IsAny<string>()));
        file.InSequence(reset).Setup(x => x.Copy(DatabasePath + "-shm", It.IsAny<string>()));
        file.InSequence(reset).Setup(x => x.Copy(DatabasePath + "-wal", It.IsAny<string>()));
        reaparr.InSequence(reset).Setup(x => x.EnsureDeleted()).Returns(Result.Ok(true));

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        reaparr.Verify(x => x.CloseConnection(), Times.Once);
        file.Verify(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()), Times.Exactly(3));
        reaparr.Verify(x => x.EnsureDeleted(), Times.Once);
        reaparr.Verify(x => x.Migrate(), Times.Exactly(authFails ? 0 : 2));
        auth.Verify(x => x.Migrate(), Times.Exactly(authFails ? 1 : 0));
        Mock.Mock<IGeneralSettings>().VerifySet(x => x.FirstTimeSetup = true, Times.Once);
    }

    [Test]
    public async Task ShouldPreserveOriginalDatabaseAndReportPermissions_WhenBackupDirectoryAccessIsDenied()
    {
        // Arrange
        SetupDatabaseLock();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        var file = Mock.Mock<IFile>();
        var directory = Mock.Mock<IDirectory>();
        var failure = new UnauthorizedAccessException("Backup directory is not writable");
        var paths = Mock.Container.Resolve<IPathProvider>();
        file.Setup(x => x.Exists(paths.DatabasePath)).Returns(true).Verifiable(Times.Exactly(2));
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
#pragma warning disable CA1416 // Guarded by OS check above; Moq expression trees cannot contain inline platform guards.
            file.Setup(x => x.GetUnixFileMode(paths.DatabasePath))
                .Returns(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead
                )
                .Verifiable(Times.Once());
            file.Setup(x => x.GetUnixFileMode(paths.DatabaseBackupDirectory))
                .Returns(
                    UnixFileMode.UserRead
                        | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead
                        | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherRead
                        | UnixFileMode.OtherExecute
                )
                .Verifiable(Times.Once());
#pragma warning restore CA1416
        }

        database.Setup(x => x.CanConnect()).Returns(false).Verifiable(Times.Once());
        database.Setup(x => x.CloseConnection()).Verifiable(Times.Once());
        directory
            .Setup(x =>
                x.CreateDirectory(It.Is<string>(path => Path.GetDirectoryName(path) == paths.DatabaseBackupDirectory))
            )
            .Throws(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(failure);
        result.Errors.ShouldContain(error =>
            error.Message.Contains(paths.DatabasePath)
            && error.Message.Contains(paths.DatabaseBackupDirectory)
            && error.Message.Contains(System.Environment.UserName)
            && (
                !(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                || (error.Message.Contains("mode 644") && error.Message.Contains("mode 555"))
            )
        );
        file.Verify();
        directory.Verify();
        database.Verify();
        file.Verify(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        database.Verify(x => x.EnsureDeleted(), Times.Never);
        database.Verify(x => x.Migrate(), Times.Never);
        Mock.Mock<IGeneralSettings>().VerifySet(x => x.FirstTimeSetup = true, Times.Never);
    }

    [Test]
    public async Task ShouldPreserveOriginalDatabaseAndReportPermissions_WhenBackupDirectoryIsOnReadOnlyFileSystem()
    {
        // Arrange
        SetupDatabaseLock();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        var file = Mock.Mock<IFile>();
        var directory = Mock.Mock<IDirectory>();
        var readOnlyHResult = OperatingSystem.IsWindows() ? unchecked((int)0x80070013) : 30;
        var failure = new IOException("Read-only file system", readOnlyHResult);
        var paths = Mock.Container.Resolve<IPathProvider>();
        file.Setup(x => x.Exists(paths.DatabasePath)).Returns(true).Verifiable(Times.Exactly(2));
        database.Setup(x => x.CanConnect()).Returns(false).Verifiable(Times.Once());
        database.Setup(x => x.CloseConnection()).Verifiable(Times.Once());
        directory
            .Setup(x =>
                x.CreateDirectory(It.Is<string>(path => Path.GetDirectoryName(path) == paths.DatabaseBackupDirectory))
            )
            .Throws(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(failure);
        result.Errors.ShouldContain(error =>
            error.Message.Contains(paths.DatabasePath)
            && error.Message.Contains(paths.DatabaseBackupDirectory)
            && error.Message.Contains(System.Environment.UserName)
        );
        file.Verify();
        directory.Verify();
        database.Verify();
        file.Verify(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        database.Verify(x => x.EnsureDeleted(), Times.Never);
        database.Verify(x => x.Migrate(), Times.Never);
        Mock.Mock<IGeneralSettings>().VerifySet(x => x.FirstTimeSetup = true, Times.Never);
    }

    [Test]
    public async Task ShouldPreserveOriginalDatabaseWithoutPermissionsGuidance_WhenBackupDirectoryCreationFailsWithUnexpectedException()
    {
        // Arrange
        SetupDatabaseLock();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        var file = Mock.Mock<IFile>();
        var directory = Mock.Mock<IDirectory>();
        var failure = new IOException("Disk full");
        var paths = Mock.Container.Resolve<IPathProvider>();
        file.Setup(x => x.Exists(paths.DatabasePath)).Returns(true).Verifiable(Times.Exactly(2));
        database.Setup(x => x.CanConnect()).Returns(false).Verifiable(Times.Once());
        database.Setup(x => x.CloseConnection()).Verifiable(Times.Once());
        directory
            .Setup(x =>
                x.CreateDirectory(It.Is<string>(path => Path.GetDirectoryName(path) == paths.DatabaseBackupDirectory))
            )
            .Throws(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(failure);
        file.Verify();
        directory.Verify();
        database.Verify();
        file.Verify(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        database.Verify(x => x.EnsureDeleted(), Times.Never);
        database.Verify(x => x.Migrate(), Times.Never);
        Mock.Mock<IGeneralSettings>().VerifySet(x => x.FirstTimeSetup = true, Times.Never);
    }

    [Test]
    public async Task ShouldPreserveOriginalDatabase_WhenAccessIsDeniedDuringRecoveryAfterMigrationFailure()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.ClearAbandonedMigrationLock())
            .Returns(Result.Ok(0))
            .Verifiable(Times.Once());
        var paths = Mock.Container.Resolve<IPathProvider>();
        var database = Mock.Mock<IReaparrDbContextDatabase>();
        var file = Mock.Mock<IFile>();
        var failure = new UnauthorizedAccessException(paths.DatabasePath);
        file.SetupSequence(x => x.Exists(paths.DatabasePath)).Returns(true).Throws(failure);
        database.Setup(x => x.CanConnect()).Returns(true).Verifiable(Times.Once());
        database.Setup(x => x.IsInMemory()).Returns(false).Verifiable(Times.Once());
        database.Setup(x => x.GetPendingMigrations()).Returns(["Migration1"]).Verifiable(Times.Once());
        database.Setup(x => x.Migrate()).Returns(Result.Fail("Read-only database")).Verifiable(Times.Once());
        database.Setup(x => x.CloseConnection()).Verifiable(Times.Once());

        // Act
        var result = await Sut.SetupAsync(CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeSameAs(failure);
        result.Errors.ShouldContain(error =>
            error.Message.Contains(paths.DatabaseBackupDirectory) && error.Message.Contains(System.Environment.UserName)
        );
        database.Verify();
        file.Verify(x => x.Exists(paths.DatabasePath), Times.Exactly(2));
        database.Verify(x => x.EnsureDeleted(), Times.Never);
        Mock.Mock<IGeneralSettings>().VerifySet(x => x.FirstTimeSetup = true, Times.Never);
    }

    [Test]
    public async Task ShouldHandlePartialBackup_WhenSomeDatabaseFilesAreMissing()
    {
        // Arrange
        SetupDatabaseLock();
        List<string> dbFiles = [DatabasePath, DatabasePath + "-shm", DatabasePath + "-wal"];
        Mock.Mock<IFile>().Setup(x => x.Exists(dbFiles[0])).Returns(true);
        Mock.Mock<IFile>().Setup(x => x.Exists(dbFiles[1])).Returns(false);
        Mock.Mock<IFile>().Setup(x => x.Exists(dbFiles[2])).Returns(true);
        Mock.Mock<IFile>().Setup(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()));
        Mock.Mock<IDirectory>()
            .Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Returns(new Mock<IDirectoryInfo>().Object);

        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["AuthMigration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CloseConnection());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.EnsureDeleted()).Returns(Result.Ok(true));
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Optimize(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(0));
        Mock.Mock<IGeneralSettings>().SetupSet(x => x.FirstTimeSetup = true).Verifiable(Times.Once);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IFile>().Verify(x => x.Copy(dbFiles[0], It.IsAny<string>()), Times.Once);
        Mock.Mock<IFile>().Verify(x => x.Copy(dbFiles[2], It.IsAny<string>()), Times.Once);
        Mock.Mock<IFile>().Verify(x => x.Copy(dbFiles[1], It.IsAny<string>()), Times.Never);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
    }

    [Test]
    public async Task ShouldFailReset_WhenDatabaseDeletionFails()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IFile>().Setup(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()));
        Mock.Mock<IDirectory>()
            .Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Returns(new Mock<IDirectoryInfo>().Object);

        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CloseConnection());
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.EnsureDeleted())
            .Returns(Result.Fail("Database deletion failed"));

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.EnsureDeleted(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Never); // Should not attempt to recreate if deletion failed
    }

    [Test]
    public async Task ShouldFailReset_WhenDatabaseCreationFailsAfterReset()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IFile>().Setup(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()));
        Mock.Mock<IDirectory>()
            .Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Returns(new Mock<IDirectoryInfo>().Object);

        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CloseConnection());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.EnsureDeleted()).Returns(Result.Ok(true));
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Migrate())
            .Throws(new Exception("Database creation failed"));

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.EnsureDeleted(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
    }

    [Test]
    public async Task ShouldHandleExceptionInResetDatabase_AndReturnFailure()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.CloseConnection())
            .Throws(new Exception("Connection close failed"));
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldSetFirstTimeSetupToTrue_WhenDatabaseIsReset()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(true);
        Mock.Mock<IFile>().Setup(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()));
        Mock.Mock<IDirectory>()
            .Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Returns(new Mock<IDirectoryInfo>().Object);

        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["AuthMigration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CloseConnection());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.EnsureDeleted()).Returns(Result.Ok(true));
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Optimize(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(0));

        var generalSettingsMock = Mock.Mock<IGeneralSettings>();
        generalSettingsMock.SetupProperty(x => x.FirstTimeSetup);

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        generalSettingsMock.VerifySet(x => x.FirstTimeSetup = true, Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
    }

    [Test]
    public async Task ShouldSkipBackup_WhenDatabaseDoesNotExistDuringReset()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(DatabasePath)).Returns(false); // Database doesn't exist for backup
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["AuthMigration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CanConnect()).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.CloseConnection());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.EnsureDeleted()).Returns(Result.Ok(true));
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.Optimize(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(0));

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        Mock.Mock<IDirectory>().Verify(x => x.CreateDirectory(It.IsAny<string>()), Times.Never);
        Mock.Mock<IFile>().Verify(x => x.Copy(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
    }

    [Test]
    public async Task ShouldFailAuthDatabaseCreation_WhenExceptionIsThrown()
    {
        // Arrange
        SetupDatabaseLock();
        Mock.Mock<IFile>().Setup(x => x.Exists(It.IsAny<string>())).Returns(false);
        Mock.Mock<IReaparrDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["Migration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.GetPendingMigrations())
            .Returns(["AuthMigration1"])
            .Verifiable(Times.Once());
        Mock.Mock<IReaparrDbContextDatabase>().Setup(x => x.Migrate()).Returns(Result.Ok());
        Mock.Mock<IAuthDbContextDatabase>()
            .Setup(x => x.Migrate())
            .Throws(new Exception("Auth database creation failed"));

        // Act
        var result = await Sut.SetupAsync();

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.Migrate(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Once);
        Mock.Mock<IReaparrDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.GetPendingMigrations(), Times.Once);
    }
}
