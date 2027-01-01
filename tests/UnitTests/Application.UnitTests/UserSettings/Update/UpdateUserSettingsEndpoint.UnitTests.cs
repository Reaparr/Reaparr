using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Reaparr.Settings;

namespace Reaparr.Application.UnitTests;

public class UpdateUserSettingsEndpointUnitTests
    : BaseEndpointUnitTest<UpdateUserSettingsEndpoint, UpdateUserSettingsEndpointRequest, SettingsModelDTO>
{
    [Test]
    public async Task ShouldReportSetupOnlyOnce_WhenCompletedSettingsAreSavedAgain()
    {
        // Arrange
        var settings = new UserSettings();
        settings.GeneralSettings.FirstTimeSetup.ShouldBeTrue();
        var dto = settings.ToDTO();
        dto.GeneralSettings.FirstTimeSetup = false;
        var request = new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto };
        void Register(IServiceCollection services) => services.AddSingleton<IUserSettings>(settings);
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry
            .Setup(x => x.SetupCompleted())
            .Callback(() => settings.GeneralSettings.FirstTimeSetup.ShouldBeFalse())
            .Verifiable(Times.Once());

        // Act
        var first = await TestEndpointHandleAsync(request, Register);
        var repeated = await TestEndpointHandleAsync(request, Register);

        // Assert
        first.StatusCode.ShouldBe(200);
        repeated.StatusCode.ShouldBe(200);
        settings.GeneralSettings.FirstTimeSetup.ShouldBeFalse();
        telemetry.Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldDelegateTelemetryPreferenceToTelemetry_WhenUpdatingSettings(bool initiallyEnabled)
    {
        var settings = new UserSettings { GeneralSettings = { ShareUsageAndErrorReports = initiallyEnabled } };
        var requested = new List<bool>();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry
            .Setup(x => x.SetTelemetryEnabledAsync(It.IsAny<bool>()))
            .Callback<bool>(value =>
            {
                requested.Add(value);
                settings.GeneralSettings.ShareUsageAndErrorReports = value;
            })
            .Returns(Task.CompletedTask);
        var dto = settings.ToDTO();
        var request = new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto };
        void Register(IServiceCollection services) => services.AddSingleton<IUserSettings>(settings);

        dto.GeneralSettings.ShareUsageAndErrorReports = !initiallyEnabled;
        var changed = await TestEndpointHandleAsync(request, Register);
        changed.StatusCode.ShouldBe(200);
        settings.GeneralSettings.ShareUsageAndErrorReports.ShouldBe(!initiallyEnabled);
        requested.ShouldBe([!initiallyEnabled]);

        dto.GeneralSettings.DisableAnimatedBackground = true;
        (await TestEndpointHandleAsync(request, Register)).StatusCode.ShouldBe(200);
        requested.ShouldBe([!initiallyEnabled, !initiallyEnabled]);

        dto.GeneralSettings.ShareUsageAndErrorReports = initiallyEnabled;
        (await TestEndpointHandleAsync(request, Register)).StatusCode.ShouldBe(200);
        settings.GeneralSettings.ShareUsageAndErrorReports.ShouldBe(initiallyEnabled);
        settings.GeneralSettings.DisableAnimatedBackground.ShouldBeTrue();
        requested.ShouldBe([!initiallyEnabled, !initiallyEnabled, initiallyEnabled]);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldIgnoreAConflictingPreferenceAndReturnTheEnvironmentLock(bool savedPreference)
    {
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.SetupGet(x => x.IsDisabledByEnvironment).Returns(true);
        telemetry
            .Setup(x => x.SetTelemetryEnabledAsync(!savedPreference))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        var settings = new UserSettings { GeneralSettings = { ShareUsageAndErrorReports = savedPreference } };
        var dto = settings.ToDTO();
        dto.GeneralSettings.ShareUsageAndErrorReports = !savedPreference;
        dto.GeneralSettings.DisableAnimatedBackground = true;

        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        result.StatusCode.ShouldBe(200);
        settings.GeneralSettings.ShareUsageAndErrorReports.ShouldBe(savedPreference);
        settings.GeneralSettings.DisableAnimatedBackground.ShouldBeTrue();
        var body = result.Endpoint.HttpContext.Response.Body;
        body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<SettingsModelDTO>>(
            body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        var general = response!.Value!.GeneralSettings;
        general.ShareUsageAndErrorReports.ShouldBe(savedPreference);
        general.TelemetryDisabledByEnvironment.ShouldBeTrue();
        telemetry.Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPersistDisclaimerChoice_WhenSettingsAreUpdatedAndReloaded(bool hasAgreed)
    {
        // Arrange
        var settings = new UserSettings();
        settings.GeneralSettings.HasAgreedToDisclaimer = !hasAgreed;
        settings.GeneralSettings.DisableAnimatedBackground = true;
        settings.LanguageSettings.Language = "fr-FR";
        SetupFileSystem(system => system.AddDirectory(Mock.Container.Resolve<IPathProvider>().ConfigDirectory));
        var fileSystem = Mock.Container.Resolve<IFileSystem>();
        var paths = Mock.Container.Resolve<IPathProvider>();
        var writer = new ConfigManager(
            Mock.Container.Resolve<ILogger>(),
            paths,
            settings,
            fileSystem.File,
            fileSystem.Path,
            fileSystem.Directory
        );
        writer.SaveConfig().IsSuccess.ShouldBeTrue();
        var dto = settings.ToDTO();
        dto.GeneralSettings.HasAgreedToDisclaimer = hasAgreed;
        var reloaded = new UserSettings();
        var reader = new ConfigManager(
            Mock.Container.Resolve<ILogger>(),
            paths,
            reloaded,
            fileSystem.File,
            fileSystem.Path,
            fileSystem.Directory
        );

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );
        var saved = writer.SaveConfig();
        var loaded = reader.LoadConfig();

        // Assert
        result.IsValid.ShouldBeTrue();
        result.ValidationErrors.ShouldBeEmpty();
        result.StatusCode.ShouldBe(200);
        settings.GeneralSettings.HasAgreedToDisclaimer.ShouldBe(hasAgreed);
        saved.IsSuccess.ShouldBeTrue();
        saved.Errors.ShouldBeEmpty();
        loaded.IsSuccess.ShouldBeTrue();
        loaded.Errors.ShouldBeEmpty();
        reloaded.GeneralSettings.HasAgreedToDisclaimer.ShouldBe(hasAgreed);
        reloaded.GeneralSettings.DisableAnimatedBackground.ShouldBeTrue();
        reloaded.LanguageSettings.Language.ShouldBe("fr-FR");
        reloaded.ToDTO().ShouldBeEquivalentTo(dto);
    }

    [Test]
    public async Task ShouldWakeOnlyChangedServer_WhenScheduleIsSavedReloadedOrDisabled()
    {
        await SetupDatabase(77904, config => config.PlexServerCount = 2);
        var servers = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var target = servers[0];
        var settings = new UserSettings();
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["00:00"] = DownloadSchedule.Pause, ["23:00"] = 400 },
                ["Tuesday"] = new() { ["00:00"] = 400, ["06:00"] = DownloadSchedule.Pause },
            },
        };
        var otherSchedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = new() { ["Friday"] = new() { ["00:00"] = 250 } },
        };
        settings.ServerSettings.Data.Add(PlexServerSettingItemModule.Create("Target", target.MachineIdentifier));
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Other", servers[1].MachineIdentifier) with
            {
                DownloadSchedule = otherSchedule,
            }
        );
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None))
            .Returns(ValueTask.CompletedTask);
        var queue = Mock.Mock<IDownloadQueue>();
        queue
            .Setup(x =>
                x.CheckDownloadQueue(
                    It.Is<List<int>>(ids => ids.Count == 1 && ids[0] == target.Id),
                    CancellationToken.None
                )
            )
            .ReturnOk();
        var request = UserSettingsSerializer.Deserialize(UserSettingsSerializer.Serialize(settings)).ToDTO();
        request.ServerSettings.Data[0] = request.ServerSettings.Data[0] with { DownloadSchedule = schedule };

        var response = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = request },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        response.StatusCode.ShouldBe(200);
        queue.Verify(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), CancellationToken.None), Times.Once());
        var reloaded = UserSettingsSerializer.Deserialize(UserSettingsSerializer.Serialize(settings));
        reloaded.ServerSettings.GetDownloadSchedule(target.MachineIdentifier).ShouldBe(schedule);
        reloaded.ServerSettings.GetDownloadSchedule(servers[1].MachineIdentifier).ShouldBe(otherSchedule);
        var unchanged = reloaded.ToDTO();
        await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = unchanged },
            services => services.AddSingleton<IUserSettings>(settings)
        );
        queue.Verify(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), CancellationToken.None), Times.Once());
        var disabled = UserSettingsSerializer.Deserialize(UserSettingsSerializer.Serialize(settings)).ToDTO();
        disabled.ServerSettings.Data[0] = disabled.ServerSettings.Data[0] with
        {
            DownloadSchedule = schedule with { Enabled = false },
        };
        await TestEndpointHandleAsync(new UpdateUserSettingsEndpointRequest { SettingsModelDto = disabled }, services =>
            services.AddSingleton<IUserSettings>(settings)
        );
        queue.Verify(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), CancellationToken.None), Times.Exactly(2));
        scheduler.Verify(
            x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None),
            Times.Exactly(2)
        );
        settings.ServerSettings.GetDownloadSchedule(target.MachineIdentifier).ShouldNotBeNull().Enabled.ShouldBeFalse();
        settings.ServerSettings.GetDownloadSchedule(servers[1].MachineIdentifier).ShouldBe(otherSchedule);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldWakeOnlyForChangesToTheFirstMatchingServerRow(bool disabledFirst)
    {
        // Arrange
        await SetupDatabase(77906, config => config.PlexServerCount = 1);
        var server = await IDbContext.PlexServers.SingleAsync(CancellationToken);
        var settings = new UserSettings();
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = new() { ["Monday"] = new() { ["09:00"] = DownloadSchedule.Pause } },
        };
        var row = PlexServerSettingItemModule.Create("Target", server.MachineIdentifier);
        settings.ServerSettings.Data.Add(
            row with
            {
                DownloadSchedule = disabledFirst ? schedule with { Enabled = false } : null,
            }
        );
        settings.ServerSettings.Data.Add(row with { DownloadSchedule = schedule });
        var scheduler = Mock.Mock<IScheduler>();
        scheduler
            .Setup(x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None))
            .Returns(ValueTask.CompletedTask);
        var queue = Mock.Mock<IDownloadQueue>();
        queue
            .Setup(x =>
                x.CheckDownloadQueue(
                    It.Is<List<int>>(ids => ids.Count == 1 && ids[0] == server.Id),
                    CancellationToken.None
                )
            )
            .ReturnOk();

        // Editing the shadowed row does not change the effective schedule.
        var request = UserSettingsSerializer.Deserialize(UserSettingsSerializer.Serialize(settings)).ToDTO();
        request.ServerSettings.Data[1] = row with { DownloadSchedule = schedule with { UseReaparrTime = true } };
        var unchanged = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = request },
            services => services.AddSingleton<IUserSettings>(settings)
        );
        unchanged.StatusCode.ShouldBe(200);
        queue.Verify(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), CancellationToken.None), Times.Never());
        scheduler.Verify(
            x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None),
            Times.Never()
        );

        // Moving that same row to the front activates the restriction immediately.
        var reordered = UserSettingsSerializer.Deserialize(UserSettingsSerializer.Serialize(settings)).ToDTO();
        reordered.ServerSettings.Data.Reverse();
        var changed = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = reordered },
            services => services.AddSingleton<IUserSettings>(settings)
        );
        changed.StatusCode.ShouldBe(200);
        settings.ServerSettings.GetDownloadSchedule(server.MachineIdentifier).ShouldNotBeNull().Enabled.ShouldBeTrue();
        queue.Verify(x => x.CheckDownloadQueue(It.IsAny<List<int>>(), CancellationToken.None), Times.Once());
        scheduler.Verify(
            x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None),
            Times.Once()
        );
    }

    [Test]
    public async Task ShouldWakeQueuesImmediately_WhenGlobalPauseIsAppliedOrRemoved()
    {
        var settings = new UserSettings();
        var queue = Mock.Mock<IDownloadQueue>();
        queue.Setup(x => x.CheckDownloadQueueForAllServers(CancellationToken.None)).ReturnOk();
        Mock.Mock<IScheduler>()
            .Setup(x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None))
            .Returns(ValueTask.CompletedTask);
        var request = settings.ToDTO();
        request.DownloadManagerSettings.DownloadSchedule.Enabled = true;
        request.DownloadManagerSettings.DownloadSchedule.Days["Monday"] = new() { ["00:00"] = DownloadSchedule.Pause };

        foreach (var enabled in new[] { true, false })
        {
            request.DownloadManagerSettings.DownloadSchedule.Enabled = enabled;
            var response = await TestEndpointHandleAsync(
                new UpdateUserSettingsEndpointRequest { SettingsModelDto = request },
                services => services.AddSingleton<IUserSettings>(settings)
            );
            response.StatusCode.ShouldBe(200);
            settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBe(enabled);
            queue.Verify(
                x => x.CheckDownloadQueueForAllServers(CancellationToken.None),
                Times.Exactly(enabled ? 1 : 2)
            );
        }
    }

    [Test]
    public async Task ShouldRejectInvalidServerPointBeforeUpdatingSettings()
    {
        var settings = new UserSettings();
        var request = new UserSettings().ToDTO();
        request.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("", "remote") with
            {
                DownloadSchedule = new ServerDownloadSchedule
                {
                    Enabled = true,
                    Days = new() { ["Monday"] = new() { ["07:15"] = DownloadSchedule.Pause } },
                },
            }
        );
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = request },
            services => services.AddSingleton<IUserSettings>(settings)
        );
        result.IsValid.ShouldBeFalse();
        settings.ServerSettings.Data.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldRejectNullSettings_WhenNoSettingsBodyIsProvided()
    {
        // Arrange
        var settings = new UserSettings();
        var request = new UpdateUserSettingsEndpointRequest { SettingsModelDto = null };

        // Act
        var result = await TestEndpointHandleAsync(request, services => services.AddSingleton<IUserSettings>(settings));

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
        result.ValidationErrors[0].PropertyName.ShouldBe(nameof(UpdateUserSettingsEndpointRequest.SettingsModelDto));
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeFalse();
    }

    [Test]
    [Arguments("null", "SettingsModelDto.ServerSettings.Data")]
    [Arguments("[null]", "SettingsModelDto.ServerSettings.Data[0]")]
    public async Task ShouldRejectInvalidServerLists_WithoutApplyingSettingsOrScheduling(string data, string property)
    {
        // Arrange
        var settings = new UserSettings();
        settings.ServerSettings.SetServerName("retained", "Original server");
        var before = UserSettingsSerializer.Serialize(settings);
        var requested = new UserSettings();
        requested.LanguageSettings.Language = "nl-NL";
        var json = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(requested.ToDTO()))!;
        json["ServerSettings"]!["Data"] = System.Text.Json.Nodes.JsonNode.Parse(data);
        var dto = json.Deserialize<SettingsModelDTO>(DefaultJsonSerializerOptions.ConfigStandard);
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings).AddSingleton(scheduler.Object)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.ShouldHaveSingleItem().PropertyName.ShouldBe(property);
        result.Response.ShouldBeNull();
        UserSettingsSerializer.Serialize(settings).ShouldBe(before);
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-2)]
    public async Task ShouldRetainCurrentPolicy_WhenAChangePointLimitIsInvalid(int invalidLimit)
    {
        // Arrange
        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 100 } },
                },
            },
        };
        var retainedSchedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = new() { ["Friday"] = new() { ["00:00"] = 250 } },
        };
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Retained", "retained") with
            {
                DownloadSchedule = retainedSchedule,
            }
        );
        var dto = settings.ToDTO();
        dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Monday"] = new() { ["00:00"] = invalidLimit },
        };

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        settings.DownloadManagerSettings.DownloadSchedule.Days.Keys.ShouldBe(["Monday"]);
        settings
            .DownloadManagerSettings.DownloadSchedule.Days["Monday"]
            .ShouldBe(new Dictionary<string, int?> { ["00:00"] = 100 }, ignoreOrder: true);
        settings.ServerSettings.GetDownloadSchedule("retained").ShouldBe(retainedSchedule);
    }

    [Test]
    [Arguments("monday", "09:30")]
    [Arguments("funday", "09:30")]
    [Arguments("Monday", "9:30")]
    [Arguments("Monday", "24:00")]
    [Arguments("Monday", "09:15")]
    [Arguments("Monday", "09:60")]
    [Arguments("Monday", "")]
    public async Task ShouldRetainCurrentPolicy_WhenAChangePointKeyIsInvalid(string day, string time)
    {
        // Arrange
        var settings = new UserSettings();
        var dto = settings.ToDTO();
        dto.DownloadManagerSettings.DownloadSchedule.Enabled = true;
        dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>
        {
            [day] = new() { [time] = 100 },
        };

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeFalse();
        settings.DownloadManagerSettings.DownloadSchedule.Days.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldRejectAnUnknownUiClock_WithoutApplyingScheduleChanges()
    {
        // Arrange
        var settings = new UserSettings();
        var previousTimeZone = settings.DateTimeSettings.TimeZone;
        var dto = settings.ToDTO();
        dto.DateTimeSettings.TimeZone = "Not/A_Timezone";
        dto.DownloadManagerSettings.DownloadSchedule.Enabled = true;

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
        settings.DateTimeSettings.TimeZone.ShouldBe(previousTimeZone);
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeFalse();
    }

    [Test]
    public async Task ShouldUseTheUiTimezoneAndPreserveOtherSettings_WhenTheScheduleIsUpdated()
    {
        // Arrange
        var settings = new UserSettings();
        var retainedSchedule = new ServerDownloadSchedule
        {
            Enabled = false,
            Days = new() { ["Friday"] = new() { ["00:00"] = 250 } },
        };
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Retained", "retained") with
            {
                DownloadSchedule = retainedSchedule,
            }
        );
        settings.AuthenticationSettings.HeaderAuthentication.Enabled = true;
        settings.AuthenticationSettings.HeaderAuthentication.TrustedProxies = ["10.100.0.4"];
        var dto = settings.ToDTO();
        dto.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        dto.DownloadManagerSettings.DownloadSchedule.Enabled = true;
        dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Tuesday"] = new() { ["09:30"] = 123, ["17:00"] = null },
        };

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.ValidationErrors.Count.ShouldBe(0);
        result.StatusCode.ShouldBe(200);
        settings.DateTimeSettings.TimeZone.ShouldBe("Asia/Kathmandu");
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        settings.DownloadManagerSettings.DownloadSchedule.Days.Keys.ShouldBe(["Tuesday"]);
        settings
            .DownloadManagerSettings.DownloadSchedule.Days["Tuesday"]
            .ShouldBe(new Dictionary<string, int?> { ["09:30"] = 123, ["17:00"] = null }, ignoreOrder: true);
        settings.ServerSettings.GetDownloadSchedule("retained").ShouldBe(retainedSchedule);
        settings.AuthenticationSettings.HeaderAuthentication.Enabled.ShouldBeTrue();
        settings.AuthenticationSettings.HeaderAuthentication.TrustedProxies.ShouldBe(["10.100.0.4"]);
    }

    [Test]
    public async Task ShouldKeepAppliedSettings_WhenSchedulerRefreshFails()
    {
        // Arrange
        var settings = new UserSettings { DateTimeSettings = { TimeZone = "UTC" } };
        var dto = settings.ToDTO();
        dto.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        dto.DownloadManagerSettings.DownloadSchedule.Enabled = true;
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);
        scheduler
            .Setup(x =>
                x.RescheduleJob(
                    UpdateScheduledDownloadLimitsJob.GetTriggerKey(),
                    It.IsAny<ITrigger>(),
                    CancellationToken.None
                )
            )
            .ThrowsAsync(new SchedulerException("scheduler unavailable"))
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        settings.DateTimeSettings.TimeZone.ShouldBe("Asia/Kathmandu");
        result.ValidationErrors.Count.ShouldBe(0);
        result.StatusCode.ShouldBe(200);
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        scheduler.Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRetainTheCurrentBudget_WhenScheduleDataIsMissing(bool missingSchedule)
    {
        // Arrange
        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 100 } },
                },
            },
        };
        var dto = settings.ToDTO();
        if (missingSchedule)
            dto.DownloadManagerSettings.DownloadSchedule = null!;
        else
            dto.DownloadManagerSettings.DownloadSchedule.Days = null!;

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services => services.AddSingleton<IUserSettings>(settings)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        settings.DownloadManagerSettings.DownloadSchedule.Days.Keys.ShouldBe(["Monday"]);
        settings
            .DownloadManagerSettings.DownloadSchedule.Days["Monday"]
            .ShouldBe(new Dictionary<string, int?> { ["00:00"] = 100 }, ignoreOrder: true);
    }

    [Test]
    [Arguments("timezone")]
    [Arguments("limit")]
    [Arguments("enabled")]
    [Arguments("removed-day")]
    public async Task ShouldRefreshDownloadScheduling_WhenRelevantSettingsChange(string change)
    {
        // Arrange
        var settings = new UserSettings
        {
            DateTimeSettings = { TimeZone = "UTC" },
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["09:30"] = 100 } },
                },
            },
        };
        var dto = settings.ToDTO();
        switch (change)
        {
            case "timezone":
                dto.DateTimeSettings.TimeZone = "Asia/Kathmandu";
                break;
            case "limit":
                dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>
                {
                    ["Monday"] = new() { ["09:30"] = 200 },
                };
                break;
            case "enabled":
                dto.DownloadManagerSettings.DownloadSchedule.Enabled = false;
                break;
            case "removed-day":
                dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>();
                break;
        }

        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);
        var jobKey = UpdateScheduledDownloadLimitsJob.GetJobKey();
        var triggerKey = UpdateScheduledDownloadLimitsJob.GetTriggerKey();
        string? observedTimeZone = null;
        DownloadSchedule? observedSchedule = null;
        if (change == "timezone")
            scheduler
                .Setup(x =>
                    x.RescheduleJob(
                        triggerKey,
                        It.Is<ITrigger>(trigger =>
                            trigger.Key.Equals(triggerKey)
                            && trigger.JobKey.Equals(jobKey)
                            && trigger is ICronTrigger
                            && ((ICronTrigger)trigger).TimeZone.Id == "Asia/Kathmandu"
                            && ((ICronTrigger)trigger).CronExpressionString == "0 0,15,30,45 * * * ?"
                        ),
                        CancellationToken.None
                    )
                )
                .ReturnsAsync(DateTimeOffset.UnixEpoch)
                .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.TriggerJob(jobKey, null, CancellationToken.None))
            .Callback(() =>
            {
                observedTimeZone = settings.DateTimeSettings.TimeZone;
                observedSchedule = settings.DownloadManagerSettings.DownloadSchedule;
            })
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.ValidationErrors.Count.ShouldBe(0);
        result.StatusCode.ShouldBe(200);
        observedTimeZone.ShouldBe(dto.DateTimeSettings.TimeZone);
        observedSchedule.ShouldNotBeNull();
        observedSchedule.Enabled.ShouldBe(dto.DownloadManagerSettings.DownloadSchedule.Enabled);
        observedSchedule.Days.Keys.ShouldBe(dto.DownloadManagerSettings.DownloadSchedule.Days.Keys, ignoreOrder: true);
        foreach (var (day, points) in dto.DownloadManagerSettings.DownloadSchedule.Days)
            observedSchedule.Days[day].ShouldBe(points, ignoreOrder: true);
        scheduler.Verify();
        if (change != "timezone")
            scheduler.Verify(
                x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldLeaveQuartzUnchanged_WhenOnlyUnrelatedSettingsAndPointOrderChange()
    {
        // Arrange
        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>>
                    {
                        ["Monday"] = new() { ["09:00"] = 100, ["17:00"] = null },
                        ["Tuesday"] = new() { ["12:00"] = 200 },
                    },
                },
            },
        };
        var dto = settings.ToDTO();
        dto.GeneralSettings.DisableAnimatedBackground = !settings.GeneralSettings.DisableAnimatedBackground;
        dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Tuesday"] = new() { ["12:00"] = 200 },
            ["Monday"] = new() { ["17:00"] = null, ["09:00"] = 100 },
        };
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.ValidationErrors.Count.ShouldBe(0);
        result.StatusCode.ShouldBe(200);
        settings.GeneralSettings.DisableAnimatedBackground.ShouldBe(dto.GeneralSettings.DisableAnimatedBackground);
        scheduler.Verify(
            x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        scheduler.Verify(
            x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None),
            Times.Never()
        );
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldKeepAppliedSettings_WhenQuartzCannotRefreshTheSchedule(bool failRescheduling)
    {
        // Arrange
        var settings = new UserSettings { DateTimeSettings = { TimeZone = "UTC" } };
        var dto = settings.ToDTO();
        dto.DownloadManagerSettings.DownloadSchedule.Enabled = true;
        if (failRescheduling)
            dto.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);
        var jobKey = UpdateScheduledDownloadLimitsJob.GetJobKey();
        if (failRescheduling)
            scheduler
                .Setup(x =>
                    x.RescheduleJob(
                        UpdateScheduledDownloadLimitsJob.GetTriggerKey(),
                        It.Is<ITrigger>(trigger =>
                            trigger.JobKey.Equals(jobKey)
                            && trigger is ICronTrigger
                            && ((ICronTrigger)trigger).TimeZone.Id == "Asia/Kathmandu"
                        ),
                        CancellationToken.None
                    )
                )
                .ThrowsAsync(new SchedulerException("scheduler unavailable"))
                .Verifiable(Times.Once());
        else
            scheduler
                .Setup(x => x.TriggerJob(jobKey, null, CancellationToken.None))
                .ThrowsAsync(new SchedulerException("scheduler unavailable"))
                .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.ValidationErrors.Count.ShouldBe(0);
        result.StatusCode.ShouldBe(200);
        settings.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        settings.DateTimeSettings.TimeZone.ShouldBe(dto.DateTimeSettings.TimeZone);
        scheduler.Verify();
        if (failRescheduling)
            scheduler.Verify(x => x.TriggerJob(jobKey, null, CancellationToken.None), Times.Never());
        else
            scheduler.Verify(
                x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReallocateScheduledBudget_WhenGlobalScheduleChanges()
    {
        // Arrange
        var machines = await SetupDownloadingServersAsync();
        var dbContext = IDbContext;
        (
            await dbContext
                .DownloadTaskMovieFile.Select(x => x.PlexServer!.MachineIdentifier)
                .Distinct()
                .OrderBy(x => x)
                .ToArrayAsync(CancellationToken)
        ).ShouldBe([.. machines.Order()]);
        var beforeFiles = await dbContext
            .DownloadTaskMovieFile.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DownloadStatus })
            .ToArrayAsync(CancellationToken);
        var settings = new UserSettings
        {
            DownloadManagerSettings =
            {
                DownloadSchedule = new DownloadSchedule
                {
                    Enabled = true,
                    Days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["00:00"] = 1000 } },
                },
            },
        };
        using var limits = new ServerDownloadCalendar(
            Log,
            settings,
            Mock.Container.Resolve<IReaparrDbContextFactory>(),
            TimeProvider.System,
            Mock.Mock<ITelemetry>().Object
        );
        var localTime = DateTimeOffset.Parse("2026-10-05T12:00:00Z");
        var initial = await limits.UpdateScheduledLimitsAsync(localTime, CancellationToken);
        initial.IsSuccess.ShouldBeTrue();
        initial.Errors.Count.ShouldBe(0);
        foreach (var machine in machines)
            limits.GetEffectiveDownloadSpeedLimit(machine).ShouldBe(500 * 1024L);
        var dto = settings.ToDTO();
        dto.DownloadManagerSettings.DownloadSchedule.Days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Monday"] = new() { ["00:00"] = 600 },
        };
        Result? allocationResult = null;
        var updateLimits = limits.UpdateScheduledLimitsAsync;
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);
        scheduler
            .Setup(x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None))
            .Returns(async () =>
            {
                allocationResult = await updateLimits(localTime, CancellationToken.None);
            })
            .Verifiable(Times.Once());

        // Act
        var endpoint = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );

        // Assert
        endpoint.IsValid.ShouldBeTrue();
        endpoint.StatusCode.ShouldBe(200);
        settings.DownloadManagerSettings.DownloadSchedule.Days["Monday"]["00:00"].ShouldBe(600);
        allocationResult.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        allocationResult.Errors.Count.ShouldBe(0);
        foreach (var machine in machines)
            limits.GetEffectiveDownloadSpeedLimit(machine).ShouldBe(300 * 1024L);
        (
            await dbContext
                .DownloadTaskMovieFile.OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.DownloadStatus })
                .ToArrayAsync(CancellationToken)
        ).ShouldBe(beforeFiles);
        scheduler.Verify();
        scheduler.Verify(
            x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    public async Task ShouldNotRefreshAllocation_WhenOnlyServerNamesOrderOrUnchangedSchedulesChange()
    {
        // Arrange
        var retainedSchedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["00:00"] = 100, ["06:00"] = null },
            },
        };
        var settings = new UserSettings();
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Limited", "limited") with
            {
                DownloadSchedule = retainedSchedule,
            }
        );
        settings.ServerSettings.Data.Add(PlexServerSettingItemModule.Create("Unlimited", "unlimited"));
        var dto = new UserSettings
        {
            ServerSettings = new PlexServerSettingsModule
            {
                Data =
                [
                    settings.ServerSettings.Data[1] with
                    {
                        PlexServerName = "Renamed",
                    },
                    settings.ServerSettings.Data[0] with
                    {
                        AllowStreamDownloader = true,
                    },
                    PlexServerSettingItemModule.Create("New default", "new-unlimited"),
                ],
            },
        }.ToDTO();
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);

        // Act
        var endpoint = await TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );

        // Assert
        endpoint.IsValid.ShouldBeTrue();
        endpoint.StatusCode.ShouldBe(200);
        settings
            .ServerSettings.Data.Select(x => (x.MachineIdentifier, x.PlexServerName, x.AllowStreamDownloader))
            .ShouldBe([
                ("unlimited", "Renamed", false),
                ("limited", "Limited", true),
                ("new-unlimited", "New default", false),
            ]);
        settings.ServerSettings.Data[0].DownloadSchedule.ShouldBeNull();
        settings.ServerSettings.Data[1].DownloadSchedule.ShouldBe(retainedSchedule);
        settings.ServerSettings.Data[2].DownloadSchedule.ShouldBeNull();
        scheduler.Verify(
            x => x.TriggerJob(UpdateScheduledDownloadLimitsJob.GetJobKey(), null, CancellationToken.None),
            Times.Never()
        );
        scheduler.Verify(
            x => x.RescheduleJob(It.IsAny<TriggerKey>(), It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    public async Task ShouldKeepAppliedSettings_WhenTheResponseWriteFails()
    {
        // Arrange
        var settings = new UserSettings();
        var dto = settings.ToDTO();
        dto.GeneralSettings.DisableAnimatedBackground = true;
        var endpoint = SetupEndpointUnitTest<UpdateUserSettingsEndpoint>(services =>
            services.AddSingleton<IUserSettings>(settings)
        );
        endpoint.HttpContext.Response.Body = new ThrowingResponseStream();

        // Act
        var exception = await Should.ThrowAsync<IOException>(() =>
            endpoint.HandleAsync(new UpdateUserSettingsEndpointRequest { SettingsModelDto = dto }, CancellationToken)
        );

        // Assert
        exception.Message.ShouldBe("response failed");
        settings.GeneralSettings.DisableAnimatedBackground.ShouldBeTrue();
    }

    private async Task<string[]> SetupDownloadingServersAsync()
    {
        await SetupDatabase(71997, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 0;
        });
        var dbContext = IDbContext;
        foreach (
            var library in await dbContext
                .PlexLibraries.Where(x => x.Type == PlexMediaType.Movie)
                .ToListAsync(CancellationToken)
        )
        {
            var task = FakeData.GetMovieDownloadTask(new Seed(71997 + library.Id)).Generate();
            new[] { task }.SetRelationshipIds(library.PlexServerId, library.Id);
            dbContext.DownloadTaskMovie.Add(task);
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext.DownloadTaskMovieFile.ExecuteUpdateAsync(
            x => x.SetProperty(y => y.DownloadStatus, DownloadStatus.Downloading),
            CancellationToken
        );
        return await dbContext
            .PlexServers.OrderBy(x => x.Id)
            .Select(x => x.MachineIdentifier)
            .ToArrayAsync(CancellationToken);
    }

    [Test]
    public async Task ShouldKeepTheLatestTimezone_WhenSettingsUpdatesOverlap()
    {
        // Arrange
        var settings = new UserSettings { DateTimeSettings = { TimeZone = "UTC" } };
        var firstDto = settings.ToDTO();
        firstDto.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        var secondDto = settings.ToDTO();
        secondDto.DateTimeSettings.TimeZone = "America/New_York";
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRescheduled = new TaskCompletionSource<DateTimeOffset?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var calls = new List<string>();
        var scheduler = new Mock<IScheduler>(MockBehavior.Strict);
        var jobKey = UpdateScheduledDownloadLimitsJob.GetJobKey();
        var triggerKey = UpdateScheduledDownloadLimitsJob.GetTriggerKey();
        scheduler
            .Setup(x =>
                x.RescheduleJob(
                    triggerKey,
                    It.Is<ITrigger>(trigger =>
                        trigger.Key.Equals(triggerKey) && trigger.JobKey.Equals(jobKey) && trigger is ICronTrigger
                    ),
                    CancellationToken.None
                )
            )
            .Returns<TriggerKey, ITrigger, CancellationToken>(
                (_, trigger, _) =>
                {
                    var zone = ((ICronTrigger)trigger).TimeZone.Id;
                    calls.Add("reschedule " + zone);
                    if (zone != "Asia/Kathmandu")
                        return new ValueTask<DateTimeOffset?>(DateTimeOffset.UnixEpoch);

                    firstEntered.TrySetResult();
                    return new ValueTask<DateTimeOffset?>(firstRescheduled.Task);
                }
            )
            .Verifiable(Times.Exactly(2));
        scheduler
            .Setup(x => x.TriggerJob(jobKey, null, CancellationToken.None))
            .Callback(() => calls.Add("trigger " + settings.DateTimeSettings.TimeZone))
            .Returns(ValueTask.CompletedTask)
            .Verifiable(Times.Exactly(2));

        // Act
        var first = TestEndpointHandleAsync(
            new UpdateUserSettingsEndpointRequest { SettingsModelDto = firstDto },
            services =>
            {
                services.AddSingleton<IUserSettings>(settings);
                services.AddSingleton(scheduler.Object);
            }
        );
        try
        {
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken);
            var second = TestEndpointHandleAsync(
                new UpdateUserSettingsEndpointRequest { SettingsModelDto = secondDto },
                services =>
                {
                    services.AddSingleton<IUserSettings>(settings);
                    services.AddSingleton(scheduler.Object);
                }
            );
            try
            {
                settings.DateTimeSettings.TimeZone.ShouldBe("Asia/Kathmandu");
                second.IsCompleted.ShouldBeFalse();
            }
            finally
            {
                firstRescheduled.TrySetResult(DateTimeOffset.UnixEpoch);
                await Task.WhenAll(first, second);
            }

            // Assert
            (await first).IsValid.ShouldBeTrue();
            (await first).ValidationErrors.Count.ShouldBe(0);
            (await first).StatusCode.ShouldBe(200);
            (await second).IsValid.ShouldBeTrue();
            (await second).ValidationErrors.Count.ShouldBe(0);
            (await second).StatusCode.ShouldBe(200);
            settings.DateTimeSettings.TimeZone.ShouldBe("America/New_York");
            calls.ShouldBe([
                "reschedule Asia/Kathmandu",
                "trigger Asia/Kathmandu",
                "reschedule America/New_York",
                "trigger America/New_York",
            ]);
            scheduler.Verify();
        }
        finally
        {
            firstRescheduled.TrySetResult(DateTimeOffset.UnixEpoch);
            await first;
        }
    }

    private sealed class ThrowingResponseStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("response failed");

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException(new IOException("response failed"));

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromException(new IOException("response failed"));
    }
}
