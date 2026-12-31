namespace Reaparr.Application.UnitTests;

public class DownloadSpeedLimitProviderUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(null, 0L)]
    [Arguments(1L, 1L)]
    [Arguments(12345L, 12345L)]
    public void ShouldReturnScheduledLimitOrUnlimited_WhenAllocationIsPresentOrMissing(
        long? scheduledLimit,
        long expected
    )
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        if (scheduledLimit.HasValue)
            sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = scheduledLimit.Value });

        // Act
        var effectiveLimit = sut.GetEffectiveDownloadSpeedLimit("machine1");

        // Assert
        effectiveLimit.ShouldBe(expected);
    }

    [Test]
    public void ShouldReplaceCompleteAllocationAndClearStaleGrants_WhenPublishingScheduledLimits()
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = 100, ["machine2"] = 200 });

        // Act
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine2"] = 300 });

        // Assert
        sut.GetEffectiveDownloadSpeedLimit("machine1").ShouldBe(0);
        sut.GetEffectiveDownloadSpeedLimit("machine2").ShouldBe(300);

        // Act
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long>());

        // Assert
        sut.GetEffectiveDownloadSpeedLimit("machine2").ShouldBe(0);
    }

    [Test]
    public async Task ShouldKeepThePublishedSnapshot_WhenSettingsChangeUntilTheNextRecalculation()
    {
        // Arrange
        await SetupDatabase(85336, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(file => file.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var machine = await db.PlexServers.Select(x => x.MachineIdentifier).SingleAsync(CancellationToken);
        var points = new Dictionary<string, int?> { ["00:00"] = 100 };
        Mock.Container.Resolve<IUserSettings>().DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new() { ["Monday"] = points },
        };
        var calendar = Mock.Container.Resolve<IServerDownloadCalendar>();
        IDownloadSpeedLimitProvider reader = Mock.Container.Resolve<ServerDownloadCalendar>();
        var now = DateTimeOffset.Parse("2026-10-05T12:00:00Z");
        (await calendar.UpdateScheduledLimitsAsync(now, CancellationToken)).IsSuccess.ShouldBeTrue();

        // Act
        points["00:00"] = 900;

        // Assert
        reader.GetEffectiveDownloadSpeedLimit(machine).ShouldBe(100 * 1024L);
        (await calendar.UpdateScheduledLimitsAsync(now, CancellationToken)).IsSuccess.ShouldBeTrue();
        reader.GetEffectiveDownloadSpeedLimit(machine).ShouldBe(900 * 1024L);
    }

    [Test]
    public void ShouldEmitCurrentEffectiveLimitImmediately_WhenAllocationPredatesSubscription()
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = 12345 });
        var emittedValues = new List<long>();

        // Act
        using var subscription = sut.GetEffectiveDownloadSpeedLimitObservable("machine1").Subscribe(emittedValues.Add);

        // Assert
        emittedValues.ShouldBe([12345L]);
    }

    [Test]
    public void ShouldEmitDistinctLiveChanges_WhenScheduledAllocationChanges()
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        var emittedValues = new List<long>();
        using var subscription = sut.GetEffectiveDownloadSpeedLimitObservable("machine1").Subscribe(emittedValues.Add);

        // Act
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = 15000, ["machine2"] = 1 });
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = 15000, ["machine2"] = 2 });
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = 20480 });
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long>());

        // Assert
        emittedValues.ShouldBe([0L, 15000L, 20480L, 0L]);
    }

    [Test]
    public void ShouldPreserve64BitLimitsAndUnlimitedSentinel_WhenReadingEffectiveLimit()
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();

        // Act
        var unlimited = sut.GetEffectiveDownloadSpeedLimit("unlimited");
        sut.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long> { ["limited"] = long.MaxValue, ["unlimited"] = 1 }
        );
        var maximumScheduledLimit = sut.GetEffectiveDownloadSpeedLimit("limited");
        var minimumScheduledLimit = sut.GetEffectiveDownloadSpeedLimit("unlimited");

        // Assert
        unlimited.ShouldBe(0);
        maximumScheduledLimit.ShouldBe(long.MaxValue);
        minimumScheduledLimit.ShouldBe(1);
    }

    [Test]
    public void ShouldRevealLatestGrantOnlyForTheAffectedSubscriber_WhenScheduledAllocationChanges()
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["first"] = 2048, ["second"] = 512 });
        var first = new List<long>();
        var second = new List<long>();
        using var firstSubscription = sut.GetEffectiveDownloadSpeedLimitObservable("first").Subscribe(first.Add);
        using var secondSubscription = sut.GetEffectiveDownloadSpeedLimitObservable("second").Subscribe(second.Add);

        // Act
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["first"] = 4096 });

        // Assert
        first.ShouldBe([2048L, 4096L]);
        second.ShouldBe([512L, 0L]);
        sut.GetEffectiveDownloadSpeedLimit("first").ShouldBe(4096);
        sut.GetEffectiveDownloadSpeedLimit("second").ShouldBe(0);
    }

    [Test]
    [Arguments(false, 0L)]
    [Arguments(false, 40960L)]
    [Arguments(true, 0L)]
    public async Task ShouldReleaseRemovedServerLimitsForExistingSubscribers_WhenReplacingSettings(
        bool reset,
        long grant
    )
    {
        // Arrange
        await SetupDatabase(85337, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        var db = IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        foreach (var server in servers)
        {
            var library = await db.PlexLibraries.FirstAsync(
                x => x.PlexServerId == server.Id && x.Type == PlexMediaType.Movie,
                CancellationToken
            );
            var tasks = FakeData.GetMovieDownloadTask(new Seed(85337 + server.Id)).Generate(1);
            tasks.SetRelationshipIds(server.Id, library.Id);
            db.DownloadTaskMovie.AddRange(tasks);
        }
        await db.SaveChangesAsync(CancellationToken);
        await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(f => f.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var firstId = servers[0].MachineIdentifier;
        var secondId = servers[1].MachineIdentifier;
        static PlexServerSettingItemModule Limited(string id, int limit) =>
            PlexServerSettingItemModule.Create("", id) with
            {
                DownloadSchedule = new ServerDownloadSchedule
                {
                    Enabled = true,
                    UseReaparrTime = true,
                    Days = new() { ["Monday"] = new() { ["00:00"] = limit } },
                },
            };
        var settings = new UserSettings();
        settings.ServerSettings.Data.Add(Limited(firstId, 20));
        settings.ServerSettings.Data.Add(Limited(secondId, 10));
        var replacement = new UserSettings();
        replacement.ServerSettings.Data.Add(Limited(secondId, 10));
        if (grant > 0)
            replacement.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
            {
                Enabled = true,
                Days = new() { ["Monday"] = new() { ["00:00"] = 40 } },
            };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        var now = DateTimeOffset.Parse("2026-10-05T12:00:00Z");
        (await sut.UpdateScheduledLimitsAsync(now, CancellationToken)).IsSuccess.ShouldBeTrue();
        var first = new List<long>();
        var second = new List<long>();
        using var firstSubscription = sut.GetEffectiveDownloadSpeedLimitObservable(firstId).Subscribe(first.Add);
        using var secondSubscription = sut.GetEffectiveDownloadSpeedLimitObservable(secondId).Subscribe(second.Add);
        first.ShouldBe([20480L]);
        second.ShouldBe([10240L]);

        // Act
        if (reset)
            settings.Reset();
        else
            settings.UpdateSettings(replacement);
        (await sut.UpdateScheduledLimitsAsync(now, CancellationToken)).IsSuccess.ShouldBeTrue();

        // Assert
        first.ShouldBe([20480L, grant]);
        second.ShouldBe(reset ? [10240L, 0L] : [10240L]);
        if (reset)
            settings.ServerSettings.Data.ShouldBeEmpty();
        else
        {
            var remaining = settings.ServerSettings.Data.ShouldHaveSingleItem();
            remaining.MachineIdentifier.ShouldBe(secondId);
            remaining.DownloadSchedule!.Days["Monday"]["00:00"].ShouldBe(10);
        }
    }

    [Test]
    [Arguments(0L)]
    [Arguments(-1L)]
    public void ShouldRejectNonPositiveScheduledLimitsWithoutPublishingAPartialAllocation_WhenPublishingAllocation(
        long invalidLimit
    )
    {
        // Arrange
        var sut = Mock.Container.Resolve<ServerDownloadCalendar>();
        sut.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["machine1"] = 100 });
        var emitted = new List<long>();
        using var subscription = sut.GetEffectiveDownloadSpeedLimitObservable("machine1").Subscribe(emitted.Add);

        // Act
        Should.Throw<ArgumentOutOfRangeException>(() =>
            sut.SetScheduledDownloadSpeedLimits(
                new Dictionary<string, long> { ["machine1"] = 200, ["machine2"] = invalidLimit }
            )
        );

        // Assert
        emitted.ShouldBe([100L]);
        sut.GetEffectiveDownloadSpeedLimit("machine1").ShouldBe(100);
        sut.GetEffectiveDownloadSpeedLimit("machine2").ShouldBe(0);
    }
}
