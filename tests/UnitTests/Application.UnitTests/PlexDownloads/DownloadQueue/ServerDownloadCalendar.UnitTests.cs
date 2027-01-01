namespace Reaparr.Application.UnitTests;

public class ServerDownloadCalendarUnitTests : BaseUnitTest
{
    private ServerDownloadCalendar CreateCalendar(IUserSettings settings, TimeProvider clock) =>
        new(Log, settings, Mock.Container.Resolve<IReaparrDbContextFactory>(), clock, Mock.Mock<ITelemetry>().Object);

    [Test]
    public void ShouldBeValid_WhenScheduleIsNull()
    {
        // Act
        var isValid = ServerDownloadSchedule.IsValid(null);

        // Assert
        isValid.ShouldBeTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ShouldValidateEvenDisabledOverridesAndAcceptEmptyWeeks(bool enabled)
    {
        var schedule = new ServerDownloadSchedule { Enabled = enabled };
        ServerDownloadSchedule.IsValid(schedule).ShouldBeTrue();
        ServerDownloadSchedule.IsValid(schedule with { Days = null! }).ShouldBeFalse();
        ServerDownloadSchedule.IsValid(schedule with { Days = new() { ["Sunday"] = null! } }).ShouldBeFalse();
        ServerDownloadSchedule
            .IsValid(schedule with { Days = new() { ["Monday"] = new() { ["09:15"] = 1 } } })
            .ShouldBeFalse();
        ServerDownloadSchedule
            .IsValid(schedule with { Days = new() { ["Monday"] = new() { ["09:00"] = 0 } } })
            .ShouldBeFalse();
    }

    [Test]
    [Arguments("2026-01-12T21:59:00Z", false, "2026-01-12T22:00:00Z")]
    [Arguments("2026-01-12T22:00:00Z", true, "2026-01-13T05:00:00Z")]
    [Arguments("2026-01-13T02:00:00Z", true, "2026-01-13T05:00:00Z")]
    [Arguments("2026-01-13T05:00:00Z", false, "2026-01-13T22:00:00Z")]
    [Arguments("2026-01-11T22:00:00Z", true, "2026-01-12T05:00:00Z")]
    public void ShouldSkipUnchangedMidnightsAcrossOvernightAndWeekBoundaries(string nowUtc, bool allowed, string next)
    {
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = Enum.GetNames<DayOfWeek>()
                .ToDictionary(
                    day => day,
                    _ => new Dictionary<string, int?> { ["06:00"] = DownloadSchedule.Pause, ["23:00"] = null }
                ),
        };

        var status = ServerDownloadCalendar.Evaluate(schedule, "UTC", "Europe/Amsterdam", DateTimeOffset.Parse(nowUtc));

        status.TimeZone.ShouldBe("Europe/Amsterdam");
        status.IsAllowed.ShouldBe(allowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(next));
    }

    [Test]
    [Arguments("America/New_York", false, "America/New_York", false, false)]
    [Arguments("Europe/Amsterdam", false, "Europe/Amsterdam", false, true)]
    [Arguments("Asia/Tokyo", true, "UTC", false, true)]
    [Arguments(null, false, "UTC", true, true)]
    [Arguments("Not/AZone", false, "UTC", true, true)]
    public void ShouldEvaluateWallTimesOnChosenClock(
        string? detected,
        bool useReaparrTime,
        string zone,
        bool fallback,
        bool allowed
    )
    {
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            UseReaparrTime = useReaparrTime,
            Days = new()
            {
                ["Monday"] = new()
                {
                    ["00:00"] = DownloadSchedule.Pause,
                    ["09:00"] = 500,
                    ["12:00"] = null,
                },
            },
        };
        var now = DateTimeOffset.Parse("2026-01-12T09:00:00Z");

        var status = ServerDownloadCalendar.Evaluate(schedule, "UTC", detected, now);

        status.IsCustom.ShouldBeTrue();
        status.TimeZone.ShouldBe(zone);
        status.UsesFallbackTimeZone.ShouldBe(fallback);
        status.IsAllowed.ShouldBe(allowed);
        status.LimitKb.ShouldBe(allowed ? 500 : null);
        ServerDownloadCalendar
            .GetCurrentPoint(schedule, "UTC", detected, now)
            .ShouldBe(allowed ? 500 : DownloadSchedule.Pause);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ShouldUseOneInstantForInheritedAndCustomClocks_WhenListingAcrossAPauseBoundary(bool globalEnabled)
    {
        // Arrange
        var servers = FakeData.GetPlexServer(new Seed(77931)).Generate(17);
        servers[1].IsDownloadsPausedByUser = true;
        servers[1].LocationTimeZone = "Asia/Tokyo";
        servers[2].LocationTimeZone = "Asia/Tokyo";
        var settings = new UserSettings();
        settings.DateTimeSettings.TimeZone = "UTC";
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = globalEnabled,
            Days = new() { ["Monday"] = new() { ["09:00"] = DownloadSchedule.Pause } },
        };
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("", servers[1].MachineIdentifier) with
            {
                DownloadSchedule = new ServerDownloadSchedule { Enabled = false },
            }
        );
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("", servers[2].MachineIdentifier) with
            {
                DownloadSchedule = new ServerDownloadSchedule
                {
                    Enabled = true,
                    Days = new()
                    {
                        ["Monday"] = new() { ["17:30"] = 800, ["18:00"] = null },
                    },
                },
            }
        );
        var boundary = DateTimeOffset.Parse("2026-01-12T09:00:00Z");
        var clock = new Mock<TimeProvider>();
        clock.SetupSequence(x => x.GetUtcNow()).Returns(boundary.AddSeconds(-1)).Returns(boundary);

        // Act
        using var calendar = CreateCalendar(settings, clock.Object);
        var result = servers.ToDTO(calendar.GetStatuses(servers));

        // Assert
        result.Select(x => x.MachineIdentifier).ShouldBe(servers.Select(x => x.MachineIdentifier));
        result[1].IsDownloadsPausedByUser.ShouldBeTrue();
        var inherited = globalEnabled
            ? new ServerDownloadScheduleStatusDTO("UTC", true, boundary, null, false, false)
            : null;
        foreach (var server in result.Where(x => x.MachineIdentifier != servers[2].MachineIdentifier))
            server.DownloadScheduleStatus.ShouldBe(inherited);
        result[2]
            .DownloadScheduleStatus.ShouldBe(
                new ServerDownloadScheduleStatusDTO("Asia/Tokyo", true, boundary, 800, false, true)
            );
        clock.Verify(x => x.GetUtcNow(), Times.Once());
    }

    [Test]
    public void ShouldIgnoreRateOnlyWeeksButFailClosedOnInvalidData_WhenPlanningQueueChecks()
    {
        var settings = new UserSettings();
        settings.DateTimeSettings.TimeZone = "UTC";
        var schedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Thursday"] = new() { ["00:30"] = 500, ["01:30"] = null },
            },
        };
        settings.DownloadManagerSettings.DownloadSchedule = schedule;
        var clock = new Mock<TimeProvider>();
        clock.Setup(x => x.GetUtcNow()).Returns(DateTimeOffset.UnixEpoch);

        using var calendar = CreateCalendar(settings, clock.Object);
        var queue = calendar.GetQueueState("server", null);
        queue.IsPaused.ShouldBeFalse();
        queue.NextChangeAt.ShouldBeNull();
        calendar.GetStatus("server", null)!.NextChangeAt.ShouldBe(DateTimeOffset.UnixEpoch.AddMinutes(30));

        schedule.Days["Thursday"]["00:30"] = 0;
        var invalid = calendar.GetQueueState("server", null);
        invalid.IsPaused.ShouldBeTrue();
        invalid.NextChangeAt.ShouldBeNull();
    }

    [Test]
    public void ShouldReplaceTheWholeGlobalWeekOnlyWhileTheOverrideIsEnabled()
    {
        var settings = new UserSettings();
        settings.DateTimeSettings.TimeZone = "UTC";
        using var calendar = CreateCalendar(settings, TimeProvider.System);
        calendar.GetStatus("server", "Asia/Tokyo").ShouldBeNull();
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = Enum.GetNames<DayOfWeek>()
                .ToDictionary(day => day, _ => new Dictionary<string, int?> { ["00:00"] = DownloadSchedule.Pause }),
        };
        var row = PlexServerSettingItemModule.Create("", "server");
        settings.ServerSettings.Data.Add(row with { DownloadSchedule = new ServerDownloadSchedule { Enabled = true } });

        var unlimited = calendar.GetStatus("server", "Asia/Tokyo");
        unlimited.ShouldNotBeNull().IsAllowed.ShouldBeTrue();
        unlimited.TimeZone.ShouldBe("Asia/Tokyo");
        unlimited.NextChangeAt.ShouldBeNull();
        settings.ServerSettings.Data[0] = row with
        {
            DownloadSchedule = new ServerDownloadSchedule { Enabled = false },
        };
        var paused = calendar.GetStatus("server", "Asia/Tokyo");
        paused.ShouldNotBeNull().IsAllowed.ShouldBeFalse();
        paused.IsCustom.ShouldBeFalse();
        paused.TimeZone.ShouldBe("UTC");
        paused.NextChangeAt.ShouldBeNull();
    }

    [Test]
    [Arguments("2026-01-11T23:59:59Z", null, "2026-01-12T00:00:00Z")]
    [Arguments("2026-01-12T00:00:00Z", 250, "2026-01-12T06:00:00Z")]
    [Arguments("2026-01-12T06:00:00Z", 800, "2026-01-12T08:30:00Z")]
    [Arguments("2026-01-12T08:30:00Z", null, "2026-01-12T23:30:00Z")]
    [Arguments("2026-01-12T23:30:00Z", 500, "2026-01-13T00:00:00Z")]
    public void ShouldReportOnlyEffectiveChangesAndResetAtMidnight(string now, int? limit, string next)
    {
        var schedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new()
                {
                    ["06:00"] = 800,
                    ["08:00"] = 800,
                    ["08:30"] = null,
                    ["00:00"] = 250,
                    ["23:30"] = 500,
                },
            },
        };
        var status = ServerDownloadCalendar.Evaluate(schedule, "UTC", "Asia/Tokyo", DateTimeOffset.Parse(now));
        status.LimitKb.ShouldBe(limit);
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(next));
    }

    [Test]
    [Arguments("02:00", "02:30", "2026-03-29T00:45:00Z", false, "2026-04-05T00:00:00Z")]
    [Arguments("01:30", "02:30", "2026-03-29T00:45:00Z", true, "2026-03-29T01:00:00Z")]
    [Arguments("02:30", "03:30", "2026-03-29T00:45:00Z", false, "2026-03-29T01:00:00Z")]
    [Arguments("01:30", "04:00", "2026-03-29T00:45:00Z", true, "2026-03-29T02:00:00Z")]
    [Arguments("02:00", "02:30", "2026-10-25T00:15:00Z", true, "2026-10-25T00:30:00Z")]
    [Arguments("02:00", "02:30", "2026-10-25T00:55:00Z", false, "2026-10-25T01:00:00Z")]
    [Arguments("02:00", "02:30", "2026-10-25T01:15:00Z", true, "2026-10-25T01:30:00Z")]
    [Arguments("02:00", "02:30", "2026-10-25T01:55:00Z", false, "2026-11-01T01:00:00Z")]
    [Arguments("01:30", "03:30", "2026-10-25T00:45:00Z", true, "2026-10-25T02:30:00Z")]
    public void ShouldFollowSkippedAndRepeatedLocalSlots(
        string from,
        string until,
        string now,
        bool allowed,
        string next
    )
    {
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            Days = Enum.GetNames<DayOfWeek>()
                .ToDictionary(day => day, _ => new Dictionary<string, int?> { ["00:00"] = DownloadSchedule.Pause }),
        };
        schedule.Days["Sunday"][from] = null;
        schedule.Days["Sunday"][until] = DownloadSchedule.Pause;

        var status = ServerDownloadCalendar.Evaluate(schedule, "UTC", "Europe/Amsterdam", DateTimeOffset.Parse(now));

        status.IsAllowed.ShouldBe(allowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(next));
    }
}
