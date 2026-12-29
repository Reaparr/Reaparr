using Autofac;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Reaparr.Environment;
using Reaparr.Identity.Contracts;
using Reaparr.Settings.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Data.UnitTests;

public class ReaparrDbContextManagerMigrationProgressUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldFinishFirstStartup_WhenInterruptedBeforeOrDuringMigration(bool hasLock, bool mediaMigrated)
    {
        // Arrange
        var paths = Mock.Container.Resolve<IPathProvider>();
        SetupFileSystem(fs => fs.File.WriteAllText(paths.DatabasePath, string.Empty));
        var (media, auth) = MockDatabase.GetMemoryDbContext(Log, paths, Mock.Container.Resolve<IAppRuntimeInfo>());
        await using var mediaContext = media;
        await using var authContext = auth;
        if (mediaMigrated)
        {
            var migrated = media.Migrate();
            migrated.IsSuccess.ShouldBeTrue(migrated.ToString());
            migrated.Errors.Count.ShouldBe(0);
        }
        media.GetPendingMigrations().Any().ShouldBe(!mediaMigrated);
        auth.GetPendingMigrations().ShouldBe(auth.Database.GetMigrations().ToArray());
        await media.Database.ExecuteSqlRawAsync(
            "CREATE TABLE StartupMarker (Id INTEGER PRIMARY KEY); INSERT INTO StartupMarker VALUES (42);",
            CancellationToken
        );
        if (hasLock)
        {
            // Fail immediately instead of blocking the test runner if EF tries to acquire an occupied lock.
            await media.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "__EFMigrationsLock" ("Id" INTEGER PRIMARY KEY, "Timestamp" TEXT NOT NULL);
                INSERT INTO "__EFMigrationsLock" VALUES (1, CURRENT_TIMESTAMP);
                CREATE TRIGGER RejectOccupiedLock BEFORE INSERT ON "__EFMigrationsLock"
                WHEN EXISTS (SELECT 1 FROM "__EFMigrationsLock" WHERE Id = 1)
                BEGIN SELECT RAISE(ABORT, 'Migration lock not released'); END;
                """,
                CancellationToken
            );
        }
        var manager = Mock.Create<ReaparrDbContextManager>(
            new TypedParameter(typeof(IReaparrDbContextDatabase), media),
            new TypedParameter(typeof(IAuthDbContextDatabase), auth)
        );

        // Act
        var result = await manager.SetupAsync(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(0);
        media.GetPendingMigrations().ShouldBeEmpty();
        auth.GetPendingMigrations().ShouldBeEmpty();
        (
            await media.Database.SqlQuery<int>($"SELECT Id AS Value FROM StartupMarker").SingleAsync(CancellationToken)
        ).ShouldBe(42);
        (
            await media
                .Database.SqlQuery<int>($"SELECT Id AS Value FROM \"__EFMigrationsLock\"")
                .ToListAsync(CancellationToken)
        ).ShouldBeEmpty();
        Mock.Mock<IGeneralSettings>().VerifySet(x => x.FirstTimeSetup = true, Times.Never());
    }

    [Test]
    [Arguments(0)]
    [Arguments(2)]
    public async Task ShouldReportOrderedMigrationSteps_WhenApplyingPendingMigrations(int pendingCount)
    {
        // Arrange
        await SetupDatabase(
            59307,
            options: null,
            targetMigration: pendingCount == 0 ? null : "20261031153443_AddMusicPhotosAndOtherVideos"
        );
        var dbContext = (ReaparrDbContext)IDbContext;
        var database = dbContext.Database;
        var migrations = database.GetMigrations().ToArray();
        if (pendingCount > 0)
            await database.GetService<IMigrator>().MigrateAsync(migrations[^(pendingCount + 1)], CancellationToken);
        var pending = (await database.GetPendingMigrationsAsync(CancellationToken)).ToArray();
        pending.ShouldBe(migrations.TakeLast(pendingCount).ToArray());
        var appliedBefore = (await database.GetAppliedMigrationsAsync(CancellationToken)).ToArray();
        var databasePath = Mock.Container.Resolve<IPathProvider>().DatabasePath;
        SetAppRuntimeInfo(x => x.IsIntegrationTestMode = false);
        SetupFileSystem(fs => fs.File.WriteAllText(databasePath, string.Empty));
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.IsInMemory()).Returns(false).Verifiable(Times.Once());
        Mock.Mock<IAuthDbContextDatabase>().Setup(x => x.GetPendingMigrations()).Returns([]).Verifiable(Times.Once());
        var manager = Mock.Create<ReaparrDbContextManager>(
            new TypedParameter(typeof(IReaparrDbContextDatabase), dbContext)
        );
        using var context = TestCorrelator.CreateContext();

        // Act
        var result = await manager.SetupAsync(CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (await database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await database.GetAppliedMigrationsAsync(CancellationToken)).ShouldBe(
            appliedBefore.Concat(pending).OrderBy(x => x).ToArray()
        );
        var events = TestCorrelator.GetLogEventsFromContextId(context.Id).ToArray();
        var steps = events
            .Where(x => x.Properties.ContainsKey("MigrationStep"))
            .Select(x => new
            {
                Step = (int)((ScalarValue)x.Properties["MigrationStep"]).Value!,
                Count = (int)((ScalarValue)x.Properties["MigrationCount"]).Value!,
                Name = (string)((ScalarValue)x.Properties["MigrationName"]).Value!,
                Starting = x.MessageTemplate.Text.Contains("Starting migration"),
            })
            .ToArray();
        steps.ShouldBe(
            pending
                .SelectMany(
                    (name, index) =>
                        new[]
                        {
                            new
                            {
                                Step = index + 1,
                                Count = pendingCount,
                                Name = name,
                                Starting = true,
                            },
                            new
                            {
                                Step = index + 1,
                                Count = pendingCount,
                                Name = name,
                                Starting = false,
                            },
                        }
                )
                .ToArray()
        );
        var completions = events.Where(x => x.MessageTemplate.Text.StartsWith("All {MigrationCount}")).ToArray();
        if (pendingCount == 0)
            completions.ShouldBeEmpty();
        else
        {
            ((ScalarValue)completions.Single().Properties["MigrationCount"]).Value.ShouldBe(pendingCount);
            Array
                .IndexOf(events, completions.Single())
                .ShouldBeGreaterThan(
                    Array.IndexOf(events, events.Last(x => x.Properties.ContainsKey("MigrationStep")))
                );
        }
        Mock.Mock<IAuthDbContextDatabase>().Verify();
        Mock.Mock<IAuthDbContextDatabase>().Verify(x => x.Migrate(), Times.Never());
    }
}
