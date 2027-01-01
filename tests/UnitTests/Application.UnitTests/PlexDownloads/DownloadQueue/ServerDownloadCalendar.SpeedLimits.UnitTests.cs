namespace Reaparr.Application.UnitTests;

public class ServerDownloadCalendarSpeedLimitsUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldSplitBudgetInMachineIdentifierOrderAndClearInactiveGrants_WhenServersHaveMultipleFiles()
    {
        // Arrange
        await SetupDatabase(85301, config =>
        {
            config.PlexServerCount = 4;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        var dbContext = IDbContext;
        var servers = (await dbContext.PlexServers.ToListAsync(CancellationToken))
            .OrderBy(x => x.MachineIdentifier, StringComparer.Ordinal)
            .ToList();
        servers.Count.ShouldBe(4);
        var activeIds = servers.Take(3).Select(x => x.Id).ToList();
        foreach (var server in servers.Take(3))
        {
            var libraryId = await dbContext
                .PlexLibraries.Where(x => x.PlexServerId == server.Id && x.Type == PlexMediaType.Movie)
                .Select(x => x.Id)
                .FirstAsync(CancellationToken);
            var tasks = FakeData.GetMovieDownloadTask(new Seed(85310 + server.Id)).Generate(2);
            tasks.SetRelationshipIds(server.Id, libraryId);
            dbContext.DownloadTaskMovie.AddRange(tasks);
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext
            .DownloadTaskMovieFile.Where(x => activeIds.Contains(x.PlexServerId))
            .ExecuteUpdateAsync(
                x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
                CancellationToken
            );
        var activeFileServers = await dbContext
            .DownloadTaskMovieFile.Where(x => x.DownloadStatus == DownloadStatus.Downloading)
            .Select(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        activeFileServers.Distinct().Order().ShouldBe(activeIds.Order());
        activeFileServers.Count.ShouldBeGreaterThan(3);

        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 1001 } },
        };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long> { [servers[3].MachineIdentifier] = 1 }
        );

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );

        // Assert
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([341674L, 341675L, 341675L, 0L]);
        settings.ServerSettings.Data.ShouldBeEmpty();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    [Arguments(800, 800)]
    [Arguments(null, 0)]
    [Arguments(DownloadSchedule.Pause, 0)]
    public async Task ShouldShareOnlyAmongInheritingServers_AndKeepCustomSchedulePriority(int? point, int expectedKb)
    {
        await SetupDatabase(77921, config =>
        {
            config.PlexServerCount = 3;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        var db = IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var customServerId = servers[0].Id;
        (
            await db
                .PlexServers.Where(x => x.Id == customServerId)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.LocationTimeZone, "Asia/Kathmandu"), CancellationToken)
        ).ShouldBe(1);
        foreach (var server in servers)
        {
            var library = await db.PlexLibraries.FirstAsync(
                x => x.Type == PlexMediaType.Movie && x.PlexServerId == server.Id,
                CancellationToken
            );
            var tasks = FakeData.GetMovieDownloadTask(new Seed(77921 + server.Id)).Generate(1);
            tasks.SetRelationshipIds(server.Id, library.Id);
            db.DownloadTaskMovie.AddRange(tasks);
        }
        await db.SaveChangesAsync(CancellationToken);
        await db.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["00:00"] = 1000, ["13:00"] = DownloadSchedule.Pause },
            },
        };
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("", servers[0].MachineIdentifier) with
            {
                DownloadSchedule = new ServerDownloadSchedule
                {
                    Enabled = true,
                    Days = new() { ["Monday"] = new() { ["17:30"] = point } },
                },
            }
        );
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var limits = Mock.Container.Resolve<ServerDownloadCalendar>();
        foreach (var hour in new[] { 12, 13 })
        {
            var now = new DateTimeOffset(2026, 10, 5, hour, 0, 0, TimeSpan.Zero);
            var result = await limits.UpdateScheduledLimitsAsync(now, CancellationToken);
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            var share = hour == 12 ? 500 * 1024L : 0L;
            servers
                .Select(x => limits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
                .ShouldBe([expectedKb * 1024L, share, share]);
        }
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x => x.ScheduleEnforcementChanged(customServerId, true, TelemetryAction.Throttled),
            expectedKb > 0 ? Times.Once() : Times.Never()
        );
        telemetry.Verify(
            x => x.ScheduleEnforcementChanged(customServerId, true, TelemetryAction.LimitRemoved),
            Times.Never()
        );
        foreach (var server in servers.Skip(1))
        {
            telemetry.Verify(
                x => x.ScheduleEnforcementChanged(server.Id, false, TelemetryAction.Throttled),
                Times.Once()
            );
            telemetry.Verify(
                x => x.ScheduleEnforcementChanged(server.Id, false, TelemetryAction.LimitRemoved),
                Times.Once()
            );
        }
    }

    [Test]
    public async Task ShouldRecomputeMultiServerSharesAndClearStaleGrants_WhenActiveDownloadsChange()
    {
        // Arrange
        await SetupDatabase(85335, config =>
        {
            config.PlexServerCount = 3;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        var dbContext = IDbContext;
        var servers = (await dbContext.PlexServers.ToListAsync(CancellationToken))
            .OrderBy(x => x.MachineIdentifier, StringComparer.Ordinal)
            .ToList();
        servers.Count.ShouldBe(3);
        foreach (var server in servers)
        {
            var libraryId = await dbContext
                .PlexLibraries.Where(x => x.PlexServerId == server.Id && x.Type == PlexMediaType.Movie)
                .Select(x => x.Id)
                .FirstAsync(CancellationToken);
            var tasks = FakeData.GetMovieDownloadTask(new Seed(85350 + server.Id)).Generate(1);
            tasks.SetRelationshipIds(server.Id, libraryId);
            dbContext.DownloadTaskMovie.AddRange(tasks);
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        (
            await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
                x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Paused),
                CancellationToken
            )
        ).ShouldBe(3);
        var initiallyActiveServerIds = new[] { servers[0].Id, servers[1].Id };
        (
            await dbContext
                .DownloadTaskMovieFile.Where(x => initiallyActiveServerIds.Contains(x.PlexServerId))
                .ExecuteUpdateAsync(
                    x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
                    CancellationToken
                )
        ).ShouldBe(2);

        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 3_000 } },
        };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long>
            {
                [servers[0].MachineIdentifier] = 123,
                [servers[1].MachineIdentifier] = 500_000,
                [servers[2].MachineIdentifier] = 777_777,
            }
        );
        var localTime = DateTimeOffset.Parse("2026-10-05T12:00:00Z");

        // Act
        var first = await speedLimits.UpdateScheduledLimitsAsync(localTime, CancellationToken);

        // Assert
        first.IsSuccess.ShouldBeTrue();
        first.Errors.Count.ShouldBe(0);
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([1536000L, 1536000L, 0L]);
        settings.ServerSettings.Data.ShouldBeEmpty();
        (
            await dbContext
                .DownloadTaskMovieFile.Where(x => x.PlexServerId == servers[2].Id)
                .Select(x => x.DownloadStatus)
                .SingleAsync(CancellationToken)
        ).ShouldBe(DownloadStatus.Paused);

        // Act
        (
            await dbContext
                .DownloadTaskMovieFile.Where(x => x.PlexServerId == servers[2].Id)
                .ExecuteUpdateAsync(
                    x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
                    CancellationToken
                )
        ).ShouldBe(1);
        var second = await speedLimits.UpdateScheduledLimitsAsync(localTime, CancellationToken);

        // Assert
        second.IsSuccess.ShouldBeTrue();
        second.Errors.Count.ShouldBe(0);
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([1024000L, 1024000L, 1024000L]);

        // Act
        (
            await dbContext
                .DownloadTaskMovieFile.Where(x => x.PlexServerId == servers[1].Id)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Paused), CancellationToken)
        ).ShouldBe(1);
        var third = await speedLimits.UpdateScheduledLimitsAsync(localTime, CancellationToken);

        // Assert
        third.IsSuccess.ShouldBeTrue();
        third.Errors.Count.ShouldBe(0);
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([1536000L, 0L, 1536000L]);
        settings.ServerSettings.Data.ShouldBeEmpty();
        var files = await dbContext.DownloadTaskMovieFile.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        files
            .Select(x => (x.PlexServerId, x.DownloadStatus))
            .ShouldBe(
                servers
                    .OrderBy(x => x.Id)
                    .Select(x => (x.Id, x.Id == servers[1].Id ? DownloadStatus.Paused : DownloadStatus.Downloading))
            );
    }

    [Test]
    [Arguments(
        DownloadStatus.Downloading,
        DownloadStatus.Downloading,
        DownloadStatus.Downloading,
        1024000L,
        1024000L,
        1024000L
    )]
    [Arguments(DownloadStatus.Queued, DownloadStatus.Downloading, DownloadStatus.Downloading, 0L, 1536000L, 1536000L)]
    [Arguments(DownloadStatus.Downloading, DownloadStatus.Moving, DownloadStatus.Downloading, 1536000L, 0L, 1536000L)]
    [Arguments(DownloadStatus.Downloading, DownloadStatus.Downloading, DownloadStatus.Paused, 1536000L, 1536000L, 0L)]
    public async Task ShouldIncludeMusicPhotoAndOtherVideoFilesAsDistinctParticipants(
        DownloadStatus music,
        DownloadStatus photo,
        DownloadStatus video,
        long musicBytes,
        long photoBytes,
        long videoBytes
    )
    {
        // Arrange
        await SetupDatabase(85304, config =>
        {
            config.PlexServerCount = 3;
            config.PlexMusicLibraryCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var servers = await dbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var mediaTypes = new[] { PlexMediaType.MusicArtist, PlexMediaType.PhotoAlbum, PlexMediaType.OtherVideos };
        var taskOptions = new Action<FakeDataConfig>(config =>
        {
            config.MusicAlbumDownloadTasksCount = 1;
            config.MusicTrackDownloadTasksCount = 1;
            config.MusicTrackFileDownloadTasksCount = 1;
            config.PhotoFolderDownloadTasksCount = 1;
            config.PhotoImageDownloadTasksCount = 1;
            config.OtherVideoFileDownloadTasksCount = 1;
        });

        for (var index = 0; index < mediaTypes.Length; index++)
        {
            var server = servers[index];
            var library = await dbContext.PlexLibraries.SingleAsync(
                x => x.PlexServerId == server.Id && x.Type == mediaTypes[index],
                CancellationToken
            );
            switch (mediaTypes[index])
            {
                case PlexMediaType.MusicArtist:
                {
                    var task = FakeData.GetDownloadTaskMusicArtist(new Seed(85340), taskOptions).Generate();
                    new[] { task }.SetRelationshipIds(server.Id, library.Id);
                    dbContext.DownloadTaskMusicArtists.Add(task);
                    break;
                }
                case PlexMediaType.PhotoAlbum:
                {
                    var task = FakeData.GetDownloadTaskPhotoFolder(new Seed(85341), taskOptions).Generate();
                    new[] { task }.SetRelationshipIds(server.Id, library.Id);
                    dbContext.DownloadTaskPhotoFolders.Add(task);
                    break;
                }
                case PlexMediaType.OtherVideos:
                {
                    var task = FakeData.GetDownloadTaskOtherVideo(new Seed(85342), taskOptions).Generate();
                    new[] { task }.SetRelationshipIds(server.Id, library.Id);
                    dbContext.DownloadTaskOtherVideos.Add(task);
                    break;
                }
            }
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        (
            await dbContext.DownloadTaskMusicTrackFiles.ExecuteUpdateAsync(
                x => x.SetProperty(p => p.DownloadStatus, music),
                CancellationToken
            )
        ).ShouldBe(1);
        (
            await dbContext.DownloadTaskPhotoImageFiles.ExecuteUpdateAsync(
                x => x.SetProperty(p => p.DownloadStatus, photo),
                CancellationToken
            )
        ).ShouldBe(1);
        (
            await dbContext.DownloadTaskOtherVideoFiles.ExecuteUpdateAsync(
                x => x.SetProperty(p => p.DownloadStatus, video),
                CancellationToken
            )
        ).ShouldBe(1);

        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>>
                    {
                        ["Monday"] = new() { ["00:00"] = 3_000 },
                    },
                },
            },
        };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([musicBytes, photoBytes, videoBytes]);
        settings.ServerSettings.Data.ShouldBeEmpty();
        (
            await dbContext.DownloadTaskMusicTrackFiles.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)
        ).ShouldBe(music);
        (
            await dbContext.DownloadTaskPhotoImageFiles.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)
        ).ShouldBe(photo);
        (
            await dbContext.DownloadTaskOtherVideoFiles.Select(x => x.DownloadStatus).SingleAsync(CancellationToken)
        ).ShouldBe(video);
    }

    [Test]
    public async Task ShouldSplitOneKilobyteWithoutRoundingUp_WhenThreeServersAreDownloading()
    {
        // Arrange
        await SetupDatabase(85302, config =>
        {
            config.PlexServerCount = 3;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        var dbContext = IDbContext;
        foreach (var server in await dbContext.PlexServers.ToListAsync(CancellationToken))
        {
            var libraryId = await dbContext
                .PlexLibraries.Where(x => x.PlexServerId == server.Id && x.Type == PlexMediaType.Movie)
                .Select(x => x.Id)
                .FirstAsync(CancellationToken);
            var tasks = FakeData.GetMovieDownloadTask(new Seed(85320 + server.Id)).Generate(1);
            tasks.SetRelationshipIds(server.Id, libraryId);
            dbContext.DownloadTaskMovie.AddRange(tasks);
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var servers = (await dbContext.PlexServers.Select(x => x.MachineIdentifier).ToListAsync(CancellationToken))
            .Order(StringComparer.Ordinal)
            .ToList();
        servers.Count.ShouldBe(3);
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 1 } },
        };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );

        // Assert
        servers.Select(speedLimits.GetEffectiveDownloadSpeedLimit).ShouldBe([341, 341, 342]);
        settings.ServerSettings.Data.ShouldBeEmpty();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldClearScheduledLimits_WhenDisabledOrTheCurrentIntervalIsUnlimited(bool enabled)
    {
        // Arrange
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule { Enabled = enabled };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["first"] = 1, ["second"] = 2 });

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );

        // Assert
        speedLimits.GetEffectiveDownloadSpeedLimit("first").ShouldBe(0);
        speedLimits.GetEffectiveDownloadSpeedLimit("second").ShouldBe(0);
        settings.ServerSettings.Data.ShouldBeEmpty();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    [Arguments(0)]
    [Arguments(-2)]
    public async Task ShouldKeepTheLastAllocation_WhenTheCurrentSavedPolicyIsInvalid(int invalidLimit)
    {
        // Arrange
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = invalidLimit } },
        };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["retained"] = 12345 });

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );

        // Assert
        speedLimits.GetEffectiveDownloadSpeedLimit("retained").ShouldBe(12345);
        settings.ServerSettings.Data.ShouldBeEmpty();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
    }

    [Test]
    [Arguments(DownloadStatus.Paused)]
    [Arguments(DownloadStatus.AutoPaused)]
    public async Task ShouldReleaseScheduledGrantsWithoutResumingFiles_WhenAllFilesArePaused(
        DownloadStatus pausedStatus
    )
    {
        // Arrange
        await SetupDatabase(85332, config => config.MovieDownloadTasksCount = 1);
        using var dbContext = IDbContext;
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.DownloadStatus, pausedStatus),
            CancellationToken
        );
        var machineIdentifier = await dbContext
            .DownloadTaskMovieFile.Select(x => x.PlexServer!.MachineIdentifier)
            .FirstAsync(CancellationToken);
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 1000 } },
        };
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IUserSettings>());
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long> { [machineIdentifier] = 1, ["inactive"] = 2 }
        );

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );

        // Assert
        speedLimits.GetEffectiveDownloadSpeedLimit(machineIdentifier).ShouldBe(0);
        speedLimits.GetEffectiveDownloadSpeedLimit("inactive").ShouldBe(0);
        (await dbContext.DownloadTaskMovieFile.Select(x => x.DownloadStatus).ToListAsync(CancellationToken)).ShouldBe(
            new[] { pausedStatus }
        );
        settings.ServerSettings.Data.ShouldBeEmpty();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    [Arguments("2026-10-05T08:59:59+05:45", 0)]
    [Arguments("2026-10-05T09:00:00+05:45", 200)]
    [Arguments("2026-10-05T09:29:59+05:45", 200)]
    [Arguments("2026-10-05T09:30:00+05:45", 400)]
    [Arguments("2026-10-05T17:29:59+05:45", 400)]
    [Arguments("2026-10-05T17:30:00+05:45", 0)]
    [Arguments("2026-10-04T23:45:00+05:45", 800)]
    [Arguments("2026-10-05T00:00:00+05:45", 0)]
    [Arguments("2026-10-06T00:00:00+05:45", 0)]
    public async Task ShouldApplyTheLatestDailyPointWithoutCrossingMidnight_WhenLocalTimeChanges(
        string localTime,
        int expectedKb
    )
    {
        // Arrange
        await SetupDatabase(85303, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var machineIdentifier = await dbContext
            .PlexServers.Select(x => x.MachineIdentifier)
            .SingleAsync(CancellationToken);
        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>>
                    {
                        ["Monday"] = new()
                        {
                            ["17:30"] = null,
                            ["09:30"] = 400,
                            ["09:00"] = 200,
                        },
                        ["Sunday"] = new() { ["23:30"] = 800 },
                    },
                },
            },
        };
        var clock = new Mock<TimeProvider>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterInstance(clock.Object).As<TimeProvider>();
        });
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { [machineIdentifier] = 12345 });

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(DateTimeOffset.Parse(localTime), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        speedLimits.GetEffectiveDownloadSpeedLimit(machineIdentifier).ShouldBe(expectedKb * 1024L);
        settings.ServerSettings.Data.ShouldBeEmpty();
        clock.Verify(x => x.GetUtcNow(), Times.Never());
    }

    [Test]
    [Arguments("Asia/Kathmandu", "2026-10-04T18:30:00Z", 1000)]
    [Arguments("America/New_York", "2026-11-01T05:45:00Z", 3000)]
    [Arguments("America/New_York", "2026-11-01T06:45:00Z", 3000)]
    public async Task ShouldEvaluateTheConfiguredWallClock_WhenLocalTimeIsOmitted(
        string timeZone,
        string utc,
        int expectedKb
    )
    {
        // Arrange
        await SetupDatabase(85334, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var machineIdentifier = await dbContext.PlexServers.Select(x => x.MachineIdentifier).SingleAsync();
        var settings = new UserSettings
        {
            DateTimeSettings = { TimeZone = timeZone },
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>>
                    {
                        ["Monday"] = new() { ["00:00"] = 1000, ["00:30"] = 2000 },
                        ["Sunday"] = new() { ["01:00"] = 3000, ["02:00"] = 4000 },
                    },
                },
            },
        };
        var clock = new Mock<TimeProvider>(MockBehavior.Strict);
        clock.Setup(x => x.GetUtcNow()).Returns(DateTimeOffset.Parse(utc)).Verifiable(Times.Once());
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterInstance(clock.Object).As<TimeProvider>();
        });
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(cancellationToken: CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        speedLimits.GetEffectiveDownloadSpeedLimit(machineIdentifier).ShouldBe(expectedKb * 1024L);
        settings.ServerSettings.Data.ShouldBeEmpty();
        clock.Verify();
    }

    [Test]
    public async Task ShouldKeepTheLastAllocation_WhenTheExplicitTimeOverrideIsEmpty()
    {
        // Arrange
        var settings = new UserSettings();
        var clock = new Mock<TimeProvider>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterInstance(clock.Object).As<TimeProvider>();
        });
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["retained"] = 12345 });

        // Act
        var result = await speedLimits.UpdateScheduledLimitsAsync(DateTimeOffset.MinValue, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        speedLimits.GetEffectiveDownloadSpeedLimit("retained").ShouldBe(12345);
        clock.Verify(x => x.GetUtcNow(), Times.Never());
    }

    [Test]
    public async Task ShouldClearThrottlesWithoutQueryingActiveServers_WhenGlobalWindowIsPausedAndNoCustomSchedulesAreEnabled()
    {
        // Arrange
        await SetupDatabase(85336, config => config.MovieDownloadTasksCount = 1);
        var dbContext = IDbContext;
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>>
                    {
                        ["Monday"] = new() { ["00:00"] = 1000, ["13:00"] = DownloadSchedule.Pause },
                    },
                },
            },
        };
        var dbContextFactory = new Mock<IReaparrDbContextFactory>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterInstance(dbContextFactory.Object).As<IReaparrDbContextFactory>();
        });
        var speedLimits = Mock.Container.Resolve<ServerDownloadCalendar>();
        dbContextFactory
            .Setup(x => x.CreateAsync())
            .Returns(() => Task.FromResult(IDbContext))
            .Verifiable(Times.Once());
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry
            .Setup(x => x.ScheduleEnforcementChanged(server.Id, false, TelemetryAction.Throttled))
            .Verifiable(Times.Once());
        telemetry
            .Setup(x => x.ScheduleEnforcementChanged(server.Id, false, TelemetryAction.LimitRemoved))
            .Verifiable(Times.Once());

        // Act
        var throttled = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T12:00:00Z"),
            CancellationToken
        );
        var throttledLimit = speedLimits.GetEffectiveDownloadSpeedLimit(server.MachineIdentifier);
        var paused = await speedLimits.UpdateScheduledLimitsAsync(
            DateTimeOffset.Parse("2026-10-05T13:00:00Z"),
            CancellationToken
        );

        // Assert
        throttled.IsSuccess.ShouldBeTrue();
        throttled.Errors.Count.ShouldBe(0);
        throttledLimit.ShouldBe(1000 * 1024L);
        paused.IsSuccess.ShouldBeTrue();
        paused.Errors.Count.ShouldBe(0);
        speedLimits.GetEffectiveDownloadSpeedLimit(server.MachineIdentifier).ShouldBe(0L);
        dbContextFactory.Verify();
        telemetry.Verify();
    }
}
