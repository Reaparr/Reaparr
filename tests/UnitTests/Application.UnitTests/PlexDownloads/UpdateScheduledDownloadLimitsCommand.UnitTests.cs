namespace Reaparr.Application.UnitTests;

public class UpdateScheduledDownloadLimitsCommandUnitTests : BaseCommandUnitTest<UpdateScheduledDownloadLimitsCommand>
{
    [Test]
    public async Task ShouldRedistributeCappedSharesAndRemoveInactiveGrants_WhenServersHaveMultipleFiles()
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
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 1000 } },
        };
        settings.ServerSettings.SetDownloadSpeedLimit(servers[2].MachineIdentifier, 100);
        settings.ServerSettings.SetDownloadSpeedLimit(servers[3].MachineIdentifier, 200);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long> { [servers[3].MachineIdentifier] = 1 }
        );

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
        );

        // Assert
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([460800, 460800, 102400, 204800]);
        settings.ServerSettings.Data.Count.ShouldBe(2);
        settings
            .ServerSettings.Data.Single(x => x.MachineIdentifier == servers[2].MachineIdentifier)
            .DownloadSpeedLimit.ShouldBe(100);
        settings
            .ServerSettings.Data.Single(x => x.MachineIdentifier == servers[3].MachineIdentifier)
            .DownloadSpeedLimit.ShouldBe(200);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    public async Task ShouldRecomputeMultiServerSharesAndClearStaleGrants_WhenManualCapsAndActiveDownloadsChange()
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
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long>
            {
                [servers[0].MachineIdentifier] = 123,
                [servers[1].MachineIdentifier] = 500_000,
                [servers[2].MachineIdentifier] = 777_777,
            }
        );
        var command = new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"));

        // Act
        var first = await TestHandlerExecuteAsync(command);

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
        settings.ServerSettings.SetDownloadSpeedLimit(servers[1].MachineIdentifier, 100);
        var second = await TestHandlerExecuteAsync(command);

        // Assert
        second.IsSuccess.ShouldBeTrue();
        second.Errors.Count.ShouldBe(0);
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([2969600L, 102400L, 0L]);
        settings.ServerSettings.Data.Count.ShouldBe(1);
        settings.ServerSettings.Data.Single().MachineIdentifier.ShouldBe(servers[1].MachineIdentifier);
        settings.ServerSettings.Data.Single().DownloadSpeedLimit.ShouldBe(100);

        // Act
        settings.ServerSettings.SetDownloadSpeedLimit(servers[1].MachineIdentifier);
        (
            await dbContext
                .DownloadTaskMovieFile.Where(x =>
                    x.PlexServerId == servers[2].Id && x.DownloadStatus == DownloadStatus.Paused
                )
                .ExecuteUpdateAsync(
                    x => x.SetProperty(p => p.DownloadStatus, DownloadStatus.Downloading),
                    CancellationToken
                )
        ).ShouldBe(1);
        var third = await TestHandlerExecuteAsync(command);

        // Assert
        third.IsSuccess.ShouldBeTrue();
        third.Errors.Count.ShouldBe(0);
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([1024000L, 1024000L, 1024000L]);
        settings.ServerSettings.Data.Count.ShouldBe(1);
        settings.ServerSettings.Data.Single().MachineIdentifier.ShouldBe(servers[1].MachineIdentifier);
        settings.ServerSettings.Data.Single().DownloadSpeedLimit.ShouldBe(0);
        var files = await dbContext.DownloadTaskMovieFile.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        files
            .Select(x => (x.PlexServerId, x.DownloadStatus))
            .ShouldBe(servers.OrderBy(x => x.Id).Select(x => (x.Id, DownloadStatus.Downloading)));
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
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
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
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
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
    public async Task ShouldReleaseOnlyScheduledLimits_WhenDisabledOrTheCurrentIntervalIsUnlimited(bool enabled)
    {
        // Arrange
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule { Enabled = enabled };
        settings.ServerSettings.SetDownloadSpeedLimit("capped", 100);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["capped"] = 1, ["uncapped"] = 2 });

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
        );

        // Assert
        speedLimits.GetEffectiveDownloadSpeedLimit("capped").ShouldBe(102400);
        speedLimits.GetEffectiveDownloadSpeedLimit("uncapped").ShouldBe(0);
        settings.ServerSettings.GetDownloadSpeedLimit("capped").ShouldBe(100);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ShouldKeepTheLastAllocation_WhenTheCurrentSavedPolicyIsInvalid(int invalidLimit)
    {
        // Arrange
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = invalidLimit } },
        };
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["retained"] = 12345 });

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
        );

        // Assert
        speedLimits.GetEffectiveDownloadSpeedLimit("retained").ShouldBe(12345);
        settings.ServerSettings.Data.ShouldBeEmpty();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
    }

    [Test]
    public async Task ShouldLeaveExcessBudgetUnused_WhenEveryDownloadingServerHasAFiniteManualCap()
    {
        // Arrange
        await SetupDatabase(85331, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        using var dbContext = IDbContext;
        var servers = (await dbContext.PlexServers.ToListAsync(CancellationToken))
            .OrderBy(x => x.MachineIdentifier, StringComparer.Ordinal)
            .ToList();
        servers.Count.ShouldBe(2);
        foreach (var server in servers)
        {
            var libraryId = await dbContext
                .PlexLibraries.Where(x => x.PlexServerId == server.Id && x.Type == PlexMediaType.Movie)
                .Select(x => x.Id)
                .FirstAsync(CancellationToken);
            var tasks = FakeData.GetMovieDownloadTask(new Seed(85330 + server.Id)).Generate(1);
            tasks.SetRelationshipIds(server.Id, libraryId);
            dbContext.DownloadTaskMovie.AddRange(tasks);
        }

        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 1000 } },
        };
        settings.ServerSettings.SetDownloadSpeedLimit(servers[0].MachineIdentifier, 100);
        settings.ServerSettings.SetDownloadSpeedLimit(servers[1].MachineIdentifier, 200);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
        );

        // Assert
        servers
            .Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier))
            .ShouldBe([102400, 204800]);
        servers.Select(x => settings.ServerSettings.GetDownloadSpeedLimit(x.MachineIdentifier)).ShouldBe([100, 200]);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);

        // The manual ceilings alone would mask a missing or oversized scheduled grant.
        foreach (var server in servers)
            settings.ServerSettings.SetDownloadSpeedLimit(server.MachineIdentifier);
        servers.Select(x => speedLimits.GetEffectiveDownloadSpeedLimit(x.MachineIdentifier)).ShouldBe([102400, 204800]);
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
        settings.ServerSettings.SetDownloadSpeedLimit(machineIdentifier, 100);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(settings).As<IUserSettings>();
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(
            new Dictionary<string, long> { [machineIdentifier] = 1, ["inactive"] = 2 }
        );

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse("2026-10-05T12:00:00Z"))
        );

        // Assert
        speedLimits.GetEffectiveDownloadSpeedLimit(machineIdentifier).ShouldBe(102400);
        speedLimits.GetEffectiveDownloadSpeedLimit("inactive").ShouldBe(0);
        (await dbContext.DownloadTaskMovieFile.Select(x => x.DownloadStatus).ToListAsync(CancellationToken)).ShouldBe(
            new[] { pausedStatus }
        );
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
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
            builder.RegisterInstance(clock.Object).As<TimeProvider>();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { [machineIdentifier] = 12345 });

        // Act
        var result = await TestHandlerExecuteAsync(
            new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.Parse(localTime))
        );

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
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
            builder.RegisterInstance(clock.Object).As<TimeProvider>();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();

        // Act
        var result = await TestHandlerExecuteAsync(new UpdateScheduledDownloadLimitsCommand());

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
            builder.RegisterType<DownloadSpeedLimitProvider>().As<IDownloadSpeedLimitProvider>().SingleInstance();
            builder.RegisterInstance(clock.Object).As<TimeProvider>();
        });
        var speedLimits = Mock.Container.Resolve<IDownloadSpeedLimitProvider>();
        speedLimits.SetScheduledDownloadSpeedLimits(new Dictionary<string, long> { ["retained"] = 12345 });

        // Act
        var result = await TestHandlerExecuteAsync(new UpdateScheduledDownloadLimitsCommand(DateTimeOffset.MinValue));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        speedLimits.GetEffectiveDownloadSpeedLimit("retained").ShouldBe(12345);
        clock.Verify(x => x.GetUtcNow(), Times.Never());
    }
}
