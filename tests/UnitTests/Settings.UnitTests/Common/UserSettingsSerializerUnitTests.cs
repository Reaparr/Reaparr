using System.Text.Json;
using System.Text.Json.Nodes;
using Reaparr.Settings.Contracts;

namespace Reaparr.Settings.UnitTests;

public class UserSettingsSerializerUnitTests : BaseUnitTest
{
    [Test]
    [Arguments("")]
    [Arguments("{}")]
    public void ShouldSetAllDefaultValues_WhenAnEmptyJSONStringIsGiven(string json)
    {
        // Act
        var result = UserSettingsSerializer.Deserialize(json);

        // Assert
        result.ShouldNotBeNull();

        var defaultSettings = new UserSettings();
        result.GeneralSettings.ShouldBeEquivalentTo(defaultSettings.GeneralSettings);
        result.ConfirmationSettings.ShouldBeEquivalentTo(defaultSettings.ConfirmationSettings);
        result.DateTimeSettings.ShouldBeEquivalentTo(defaultSettings.DateTimeSettings);
        result.DisplaySettings.ShouldBeEquivalentTo(defaultSettings.DisplaySettings);
        result.DownloadManagerSettings.ShouldBeEquivalentTo(defaultSettings.DownloadManagerSettings);
        result.LanguageSettings.ShouldBeEquivalentTo(defaultSettings.LanguageSettings);
        result.DebugSettings.ShouldBeEquivalentTo(defaultSettings.DebugSettings);
        result.DebugSettings.AliasServerNames.ShouldBeFalse();
        result.DebugSettings.AliasLibraryNames.ShouldBeFalse();
        result.DebugSettings.AliasAccountNames.ShouldBeFalse();
        result.ServerSettings.Data.ShouldBeEquivalentTo(defaultSettings.ServerSettings.Data);
    }

    [Test]
    public void ShouldHaveCorrectSettingsValuesParsed_WhenAValidJSONStringHasBeenGiven()
    {
        // Arrange
        var settingsJson =
            "{\"GeneralSettings\":{\"FirstTimeSetup\":false,\"ActiveAccountId\":0,\"DebugMode\":false,\"DisableAnimatedBackground\":false},\"ConfirmationSettings\":{\"AskDownloadMovieConfirmation\":false,\"AskDownloadTvShowConfirmation\":false,\"AskDownloadSeasonConfirmation\":true,\"AskDownloadEpisodeConfirmation\":true},\"DateTimeSettings\":{\"ShortDateFormat\":\"dd/MM/yyyy\",\"LongDateFormat\":\"EEEE, dd MMMM yyyy\",\"TimeFormat\":\"HH:mm:ss\",\"TimeZone\":\"UTC\",\"ShowRelativeDates\":true},\"DisplaySettings\":{\"TvShowViewMode\":\"Poster\",\"MovieViewMode\":\"Poster\"},\"DownloadManagerSettings\":{\"DownloadSegments\":4},\"LanguageSettings\":{\"Language\":\"nl-NL\"},\"ServerSettings\":{\"Data\":[{\"PlexServerName\":\"\",\"MachineIdentifier\":\"70799fbb07f8a4268bc2b443ac63e6e0ca6b81c8\",\"DownloadSpeedLimit\":0,\"Hidden\":false},{\"PlexServerName\":\"\",\"MachineIdentifier\":\"e9439c968d0b9f6ad634369d7bb90f3cf87b1b5\",\"DownloadSpeedLimit\":0,\"Hidden\":false},{\"PlexServerName\":\"\",\"MachineIdentifier\":\"f43caadf1346a7134e138ec89ed4e721c4033033\",\"DownloadSpeedLimit\":0,\"Hidden\":true},{\"PlexServerName\":\"\",\"MachineIdentifier\":\"94c791bac4a4a0f7dc3e98c91f14f42e03207bb1\",\"DownloadSpeedLimit\":0,\"Hidden\":false}]},\"DebugSettings\":{\"DebugModeEnabled\":false,\"MaskServerNames\":false,\"MaskLibraryNames\":false}}";

        // Act
        var sut = UserSettingsSerializer.Deserialize(settingsJson);

        // Assert
        sut.GeneralSettings.FirstTimeSetup.ShouldBeFalse();
        sut.GeneralSettings.ActiveAccountId.ShouldBe(0);
        sut.GeneralSettings.DisableAnimatedBackground.ShouldBeFalse();

        sut.ConfirmationSettings.AskDownloadMovieConfirmation.ShouldBeFalse();
        sut.ConfirmationSettings.AskDownloadTvShowConfirmation.ShouldBeFalse();
        sut.ConfirmationSettings.AskDownloadSeasonConfirmation.ShouldBeTrue();
        sut.ConfirmationSettings.AskDownloadEpisodeConfirmation.ShouldBeTrue();

        sut.DateTimeSettings.ShortDateFormat.ShouldBe("dd/MM/yyyy");
        sut.DateTimeSettings.LongDateFormat.ShouldBe("EEEE, dd MMMM yyyy");
        sut.DateTimeSettings.TimeFormat.ShouldBe("HH:mm:ss");
        sut.DateTimeSettings.TimeZone.ShouldBe("UTC");

        sut.DisplaySettings.TvShowViewMode.ShouldBe(ViewMode.Poster);
        sut.DisplaySettings.MovieViewMode.ShouldBe(ViewMode.Poster);

        sut.DownloadManagerSettings.DownloadSegments.ShouldBe(4);

        sut.LanguageSettings.Language.ShouldBe("nl-NL");

        sut.ServerSettings.Data.Count.ShouldBe(4);
        sut.ServerSettings.Data[0].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[0].MachineIdentifier.ShouldBe("70799fbb07f8a4268bc2b443ac63e6e0ca6b81c8");
        sut.ServerSettings.Data[1].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[1].MachineIdentifier.ShouldBe("e9439c968d0b9f6ad634369d7bb90f3cf87b1b5");
        sut.ServerSettings.Data[2].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[2].MachineIdentifier.ShouldBe("f43caadf1346a7134e138ec89ed4e721c4033033");
        sut.ServerSettings.Data[3].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[3].MachineIdentifier.ShouldBe("94c791bac4a4a0f7dc3e98c91f14f42e03207bb1");
    }

    [Test]
    public void ShouldHaveCorrectSettingsValuesParsed_WhenAInValidJSONStringHasBeenGiven()
    {
        // Arrange
        var settingsJson =
            "{\"GeneralSettings\":{\"FirstTimeSetup\":false,\"ActiveAccountId\":0,\"DisableAnimatedBackground\":false},\"ConfirmationSettings\":{\"AskDownloadTvShowConfirmation\":false,\"AskDownloadSeasonConfirmation\":true},\"DateTimeSettings\":{\"ShortDateFormat\":\"dd/MM/yyyy\",\"TimeFormat\":\"HH:mm:ss\",\"TimeZone\":\"UTC\"},\"DisplaySettings\":{\"MovieViewMode\":\"Poster\"},\"DownloadManagerSettings\":{\"DownloadSegments\":4},\"ServerSettings\":{\"Data\":[{\"PlexServerName\":\"\",\"MachineIdentifier\":\"70799fbb07f8a4268bc2b443ac63e6e0ca6b81c8\"},{\"PlexServerName\":\"\",\"MachineIdentifier\":\"e9439c968d0b9f6ad634369d7bb90f3cf87b1b5\",\"Hidden\":false},{\"PlexServerName\":\"\",\"MachineIdentifier\":\"f43caadf1346a7134e138ec89ed4e721c4033033\",\"Hidden\":true}]}}";

        // Act
        var sut = UserSettingsSerializer.Deserialize(settingsJson);

        // Assert
        sut.GeneralSettings.FirstTimeSetup.ShouldBeFalse();
        sut.GeneralSettings.ActiveAccountId.ShouldBe(0);
        sut.GeneralSettings.DisableAnimatedBackground.ShouldBeFalse();

        sut.ConfirmationSettings.AskDownloadMovieConfirmation.ShouldBeTrue();
        sut.ConfirmationSettings.AskDownloadTvShowConfirmation.ShouldBeFalse();
        sut.ConfirmationSettings.AskDownloadSeasonConfirmation.ShouldBeTrue();
        sut.ConfirmationSettings.AskDownloadEpisodeConfirmation.ShouldBeTrue();

        sut.DateTimeSettings.ShortDateFormat.ShouldBe("dd/MM/yyyy");
        sut.DateTimeSettings.LongDateFormat.ShouldBe("EEEE, dd MMMM yyyy");
        sut.DateTimeSettings.TimeFormat.ShouldBe("HH:mm:ss");
        sut.DateTimeSettings.TimeZone.ShouldBe("UTC");

        sut.DisplaySettings.TvShowViewMode.ShouldBe(ViewMode.Poster);
        sut.DisplaySettings.MovieViewMode.ShouldBe(ViewMode.Poster);

        sut.DownloadManagerSettings.DownloadSegments.ShouldBe(4);

        sut.LanguageSettings.Language.ShouldBe("en-US");

        sut.ServerSettings.Data.Count.ShouldBe(3);
        sut.ServerSettings.Data[0].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[0].MachineIdentifier.ShouldBe("70799fbb07f8a4268bc2b443ac63e6e0ca6b81c8");
        sut.ServerSettings.Data[1].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[1].MachineIdentifier.ShouldBe("e9439c968d0b9f6ad634369d7bb90f3cf87b1b5");
        sut.ServerSettings.Data[2].PlexServerName.ShouldBeEmpty();
        sut.ServerSettings.Data[2].MachineIdentifier.ShouldBe("f43caadf1346a7134e138ec89ed4e721c4033033");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ShouldRejectNullServerEntries_BeforeInstallingUnusableSettings(bool nullFirst)
    {
        // Arrange
        const string server =
            """{"MachineIdentifier":"office","PlexServerName":"Office","AllowStreamDownloader":true}""";
        var entries = nullFirst ? $"null,{server}" : $"{server},null";
        var json = $$$"""{"ServerSettings":{"Data":[{{{entries}}}]}}""";

        // Act
        var error = Should.Throw<System.Text.Json.JsonException>(() => UserSettingsSerializer.Deserialize(json));

        // Assert
        error.Message.ShouldContain("ServerSettings.Data");
    }

    [Test]
    public void ShouldKeepDailyChangePoints_WhenSettingsAreReloaded()
    {
        // Arrange
        var settings = new UserSettings();
        settings.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["09:00"] = 123, ["17:30"] = null },
                ["Sunday"] = new() { ["23:30"] = int.MaxValue },
            },
        };

        // Act
        var restored = UserSettingsSerializer.Deserialize(UserSettingsSerializer.Serialize(settings));

        // Assert
        restored.DateTimeSettings.TimeZone.ShouldBe("Asia/Kathmandu");
        restored.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        var days = restored.DownloadManagerSettings.DownloadSchedule.Days;
        days.Keys.ShouldBe(settings.DownloadManagerSettings.DownloadSchedule.Days.Keys, ignoreOrder: true);
        foreach (var (day, points) in settings.DownloadManagerSettings.DownloadSchedule.Days)
            days[day].ShouldBe(points, ignoreOrder: true);
    }

    [Test]
    public void ShouldDiscardAndOmitLegacyNonZeroSpeedLimitWithoutCreatingScheduleOrChangingOtherSettings_WhenSettingsAreReloaded()
    {
        // Arrange
        var globalSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Tuesday"] = new() { ["00:00"] = 320, ["06:00"] = null },
            },
        };
        var customSchedule = new ServerDownloadSchedule
        {
            Enabled = true,
            UseReaparrTime = true,
            NeedsReview = false,
            Days = new()
            {
                ["Monday"] = new() { ["09:00"] = 200, ["17:00"] = null },
            },
        };
        var settings = new UserSettings();
        settings.DownloadManagerSettings.DownloadSchedule = globalSchedule;
        settings.LanguageSettings.Language = "nl-NL";
        settings.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        settings.GeneralSettings.DisableAnimatedBackground = true;
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Legacy Server", "legacy-server") with
            {
                AllowStreamDownloader = true,
            }
        );
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Custom Server", "custom-server") with
            {
                DownloadSchedule = customSchedule,
            }
        );
        var legacyDocument = JsonNode.Parse(UserSettingsSerializer.Serialize(settings))!.AsObject();
        var legacyServers = legacyDocument["ServerSettings"]!["Data"]!.AsArray();
        legacyServers[0]!["DownloadSpeedLimit"] = 250;
        legacyServers[1]!["downloadSpeedLimit"] = 750;

        // Act
        var restored = UserSettingsSerializer.Deserialize(legacyDocument.ToJsonString());
        var savedDocument = JsonNode.Parse(UserSettingsSerializer.Serialize(restored))!.AsObject();

        // Assert
        restored.ServerSettings.Data.Count.ShouldBe(2);
        restored.ServerSettings.Data[0].PlexServerName.ShouldBe("Legacy Server");
        restored.ServerSettings.Data[0].MachineIdentifier.ShouldBe("legacy-server");
        restored.ServerSettings.Data[0].AllowStreamDownloader.ShouldBeTrue();
        restored.ServerSettings.Data[0].DownloadSchedule.ShouldBeNull();
        restored.ServerSettings.GetDownloadSchedule("legacy-server").ShouldBeNull();
        restored.ServerSettings.Data[1].PlexServerName.ShouldBe("Custom Server");
        restored.ServerSettings.Data[1].MachineIdentifier.ShouldBe("custom-server");
        restored.ServerSettings.Data[1].AllowStreamDownloader.ShouldBeFalse();
        restored.ServerSettings.GetDownloadSchedule("custom-server").ShouldBe(customSchedule);
        restored.DownloadManagerSettings.DownloadSchedule.ShouldBe(globalSchedule);
        restored.LanguageSettings.Language.ShouldBe("nl-NL");
        restored.DateTimeSettings.TimeZone.ShouldBe("Asia/Kathmandu");
        restored.GeneralSettings.DisableAnimatedBackground.ShouldBeTrue();

        var savedServers = savedDocument["ServerSettings"]!["Data"]!.AsArray();
        savedServers.Count.ShouldBe(2);
        foreach (var savedServer in savedServers)
        {
            savedServer!
                .AsObject()
                .Any(property => string.Equals(property.Key, "DownloadSpeedLimit", StringComparison.OrdinalIgnoreCase))
                .ShouldBeFalse();
        }
        savedServers[0]!["DownloadSchedule"].ShouldBeNull();
        savedServers[1]!["DownloadSchedule"].ShouldNotBeNull();
        savedDocument["DownloadManagerSettings"]!["DownloadSchedule"].ShouldNotBeNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ShouldMigrateLegacyServerWindowsToDailySchedule_WhenSettingsAreLoaded(bool enabled)
    {
        // Arrange
        var json = CreateLegacySettingsJson(
            CreateLegacyScheduleJson(
                enabled,
                "Europe/Amsterdam",
                """[{"Days":[1],"FromMinute":360,"UntilMinute":480}]"""
            )
        );

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        var expectedDays = CreateAllPausedDays();
        expectedDays["Monday"] = new()
        {
            ["00:00"] = DownloadSchedule.Pause,
            ["06:00"] = null,
            ["08:00"] = DownloadSchedule.Pause,
        };
        ShouldHaveMigratedSchedule(restored, enabled, expectedDays);
        restored.LanguageSettings.Language.ShouldBe("fr-FR");
        restored.DateTimeSettings.TimeZone.ShouldBe("Asia/Kathmandu");
        restored.DownloadManagerSettings.DownloadSchedule.Enabled.ShouldBeTrue();
        restored
            .DownloadManagerSettings.DownloadSchedule.Days["Monday"]
            .ShouldBe(new Dictionary<string, int?> { ["09:00"] = 123, ["17:30"] = null }, ignoreOrder: true);

        var server = restored.ServerSettings.Data.Single();
        server.PlexServerName.ShouldBe("Legacy Server");
        server.AllowStreamDownloader.ShouldBeTrue();
    }

    [Test]
    public void ShouldMergeLegacyWindowsBeforeKeepingFullyCoveredHalfHours_WhenConverting()
    {
        // Arrange
        var json = CreateLegacySettingsJson(
            CreateLegacyScheduleJson(
                true,
                null,
                """
                [
                    {"Days":[1],"FromMinute":360,"UntilMinute":375},
                    {"Days":[1],"FromMinute":375,"UntilMinute":390},
                    {"Days":[1],"FromMinute":420,"UntilMinute":440},
                    {"Days":[1],"FromMinute":430,"UntilMinute":450},
                    {"Days":[1],"FromMinute":490,"UntilMinute":520}
                ]
                """
            )
        );

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        var expectedDays = CreateAllPausedDays();
        expectedDays["Monday"] = new()
        {
            ["00:00"] = DownloadSchedule.Pause,
            ["06:00"] = null,
            ["06:30"] = DownloadSchedule.Pause,
            ["07:00"] = null,
            ["07:30"] = DownloadSchedule.Pause,
        };
        ShouldHaveMigratedSchedule(restored, true, expectedDays);
    }

    [Test]
    public void ShouldWrapOvernightWindowAcrossWeekBoundary_WhenConverting()
    {
        // Arrange
        var json = CreateLegacySettingsJson(
            CreateLegacyScheduleJson(true, "Europe/Amsterdam", """[{"Days":[7],"FromMinute":1380,"UntilMinute":360}]""")
        );

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        var expectedDays = CreateAllPausedDays();
        expectedDays["Monday"] = new() { ["06:00"] = DownloadSchedule.Pause };
        expectedDays["Sunday"] = new() { ["00:00"] = DownloadSchedule.Pause, ["23:00"] = null };
        ShouldHaveMigratedSchedule(restored, true, expectedDays);
    }

    [Test]
    public void ShouldConvertFullDayLegacyWindowToEmptyDays_WhenConverting()
    {
        // Arrange
        var json = CreateLegacySettingsJson(
            CreateLegacyScheduleJson(true, null, """[{"Days":[1,2,3,4,5,6,7],"FromMinute":0,"UntilMinute":1440}]""")
        );

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        ShouldHaveMigratedSchedule(restored, true, new Dictionary<string, Dictionary<string, int?>>());
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ShouldConvertEmptyLegacyWindowsToAllPausedDays_WhenEnabledOrDisabled(bool enabled)
    {
        // Arrange
        var json = CreateLegacySettingsJson(CreateLegacyScheduleJson(enabled, null, "[]"));

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        ShouldHaveMigratedSchedule(restored, enabled, CreateAllPausedDays());
    }

    [Test]
    [Arguments("null")]
    [Arguments("\"broken\"")]
    [Arguments("{}")]
    [Arguments("[null]")]
    [Arguments("""[{"Days":[],"FromMinute":0,"UntilMinute":60}]""")]
    [Arguments("""[{"Days":[0],"FromMinute":0,"UntilMinute":60}]""")]
    [Arguments("""[{"Days":[8],"FromMinute":0,"UntilMinute":60}]""")]
    [Arguments("""[{"Days":[1],"FromMinute":60,"UntilMinute":60}]""")]
    [Arguments("""[{"Days":[1],"FromMinute":-1,"UntilMinute":60}]""")]
    [Arguments("""[{"Days":[1],"FromMinute":0,"UntilMinute":1441}]""")]
    [Arguments("""[{"Days":[1],"FromMinute":"0","UntilMinute":60}]""")]
    [Arguments("""[{"Days":[1],"FromMinute":360,"UntilMinute":420},null]""")]
    public void ShouldFailClosedToAllPausedDays_WhenLegacyWindowsAreMalformed(string windowsJson)
    {
        // Arrange
        var json = CreateLegacySettingsJson(CreateLegacyScheduleJson(true, "Europe/Amsterdam", windowsJson));

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        ShouldHaveMigratedSchedule(restored, true, CreateAllPausedDays());
    }

    [Test]
    public void ShouldMigrateLegacyServerScheduleCaseInsensitively_WhenSettingsUseCamelCase()
    {
        // Arrange
        var json = """
            {
                "languageSettings": { "language": "en-US" },
                "serverSettings": {
                    "data": [
                        {
                            "plexServerName": "Camel Server",
                            "machineIdentifier": "server-1",
                            "downloadSpeedLimit": 150,
                            "allowStreamDownloader": true,
                            "downloadSchedule": {
                                "enabled": true,
                                "timeZone": "Europe/Amsterdam",
                                "windows": [
                                    { "days": [1], "fromMinute": 360, "untilMinute": 480 }
                                ]
                            }
                        }
                    ]
                }
            }
            """;

        // Act
        var restored = UserSettingsSerializer.Deserialize(json);

        // Assert
        var expectedDays = CreateAllPausedDays();
        expectedDays["Monday"] = new()
        {
            ["00:00"] = DownloadSchedule.Pause,
            ["06:00"] = null,
            ["08:00"] = DownloadSchedule.Pause,
        };
        ShouldHaveMigratedSchedule(restored, true, expectedDays);
        restored.LanguageSettings.Language.ShouldBe("en-US");
        var server = restored.ServerSettings.Data.Single();
        server.PlexServerName.ShouldBe("Camel Server");
        server.AllowStreamDownloader.ShouldBeTrue();
    }

    [Test]
    public void ShouldNotReconvertSchedule_WhenMigratedOrNewScheduleIsRoundTripped()
    {
        // Arrange
        var legacyJson = CreateLegacySettingsJson(
            CreateLegacyScheduleJson(true, "Europe/Amsterdam", """[{"Days":[1],"FromMinute":360,"UntilMinute":480}]""")
        );
        var migrated = UserSettingsSerializer.Deserialize(legacyJson);

        // Act
        var serialized = UserSettingsSerializer.Serialize(migrated);

        // Assert
        var document = JsonNode.Parse(serialized)!.AsObject();
        var scheduleNode = document["ServerSettings"]!["Data"]!.AsArray()[0]!["DownloadSchedule"]!.AsObject();
        scheduleNode.ContainsKey("TimeZone").ShouldBeFalse();
        scheduleNode
            .Any(property => string.Equals(property.Key, "Windows", StringComparison.OrdinalIgnoreCase))
            .ShouldBeFalse();

        var restored = UserSettingsSerializer.Deserialize(serialized);
        var expectedDays = CreateAllPausedDays();
        expectedDays["Monday"] = new()
        {
            ["00:00"] = DownloadSchedule.Pause,
            ["06:00"] = null,
            ["08:00"] = DownloadSchedule.Pause,
        };
        ShouldHaveMigratedSchedule(restored, true, expectedDays);

        scheduleNode["UseReaparrTime"] = true;
        scheduleNode["NeedsReview"] = false;
        scheduleNode["Days"] = JsonNode.Parse("""{"Monday":{"09:00":200,"17:00":null}}""");
        var newFormat = UserSettingsSerializer.Deserialize(document.ToJsonString());

        var newSchedule = newFormat.ServerSettings.Data.Single().DownloadSchedule.ShouldNotBeNull();
        newSchedule.Enabled.ShouldBeTrue();
        newSchedule.UseReaparrTime.ShouldBeTrue();
        newSchedule.NeedsReview.ShouldBeFalse();
        newSchedule.Days.Count.ShouldBe(1);
        newSchedule.Days.ContainsKey("Monday").ShouldBeTrue();
        newSchedule
            .Days["Monday"]
            .ShouldBe(new Dictionary<string, int?> { ["09:00"] = 200, ["17:00"] = null }, ignoreOrder: true);
    }

    [Test]
    public void ShouldPropagateJsonErrors_WhenSettingsJsonIsMalformed()
    {
        // Act & Assert
        Should.Throw<JsonException>(() => UserSettingsSerializer.Deserialize("{\"ServerSettings\":"));
    }

    private static string CreateLegacySettingsJson(string legacyScheduleJson)
    {
        var settings = new UserSettings();
        settings.LanguageSettings.Language = "fr-FR";
        settings.DateTimeSettings.TimeZone = "Asia/Kathmandu";
        settings.DownloadManagerSettings.DownloadSchedule = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["09:00"] = 123, ["17:30"] = null },
            },
        };
        settings.ServerSettings.Data.Add(
            PlexServerSettingItemModule.Create("Legacy Server", "server-1") with
            {
                AllowStreamDownloader = true,
            }
        );

        var document = JsonNode.Parse(UserSettingsSerializer.Serialize(settings))!.AsObject();
        var server = document["ServerSettings"]!["Data"]!.AsArray()[0]!.AsObject();
        server["PlexServerName"] = "Legacy Server";
        server["AllowStreamDownloader"] = true;
        server["DownloadSpeedLimit"] = 200;
        server["DownloadSchedule"] = JsonNode.Parse(legacyScheduleJson);
        return document.ToJsonString();
    }

    private static string CreateLegacyScheduleJson(bool enabled, string? timeZone, string windowsJson) =>
        new JsonObject
        {
            ["Enabled"] = enabled,
            ["TimeZone"] = timeZone,
            ["Windows"] = JsonNode.Parse(windowsJson),
        }.ToJsonString();

    private static Dictionary<string, Dictionary<string, int?>> CreateAllPausedDays() =>
        new()
        {
            ["Monday"] = new() { ["00:00"] = DownloadSchedule.Pause },
            ["Tuesday"] = new() { ["00:00"] = DownloadSchedule.Pause },
            ["Wednesday"] = new() { ["00:00"] = DownloadSchedule.Pause },
            ["Thursday"] = new() { ["00:00"] = DownloadSchedule.Pause },
            ["Friday"] = new() { ["00:00"] = DownloadSchedule.Pause },
            ["Saturday"] = new() { ["00:00"] = DownloadSchedule.Pause },
            ["Sunday"] = new() { ["00:00"] = DownloadSchedule.Pause },
        };

    private static ServerDownloadSchedule ShouldHaveMigratedSchedule(
        UserSettings settings,
        bool enabled,
        Dictionary<string, Dictionary<string, int?>> expectedDays
    )
    {
        var schedule = settings.ServerSettings.Data.Single().DownloadSchedule.ShouldNotBeNull();
        schedule.Enabled.ShouldBe(enabled);
        schedule.UseReaparrTime.ShouldBeFalse();
        schedule.NeedsReview.ShouldBeTrue();
        schedule.Days.Count.ShouldBe(expectedDays.Count);
        foreach (var (day, points) in expectedDays)
        {
            schedule.Days.ContainsKey(day).ShouldBeTrue();
            schedule.Days[day].ShouldBe(points, ignoreOrder: true);
        }

        return schedule;
    }
}
