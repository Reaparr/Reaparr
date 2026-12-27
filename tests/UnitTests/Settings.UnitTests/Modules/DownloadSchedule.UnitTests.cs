using Reaparr.Settings.Contracts;

namespace Reaparr.Settings.UnitTests;

public class DownloadScheduleUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldCompareEquivalentSchedulesByValue_WhenDictionaryOrderDiffers()
    {
        // Arrange
        var left = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["09:00"] = 100, ["17:00"] = null },
                ["Tuesday"] = new() { ["12:00"] = 200 },
            },
        };
        var right = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Tuesday"] = new() { ["12:00"] = 200 },
                ["Monday"] = new() { ["17:00"] = null, ["09:00"] = 100 },
            },
        };
        var schedules = new HashSet<DownloadSchedule> { left };

        // Act
        var equal = left == right;
        var found = schedules.Contains(right);

        // Assert
        equal.ShouldBeTrue();
        found.ShouldBeTrue();
    }

    [Test]
    [Arguments("enabled")]
    [Arguments("day")]
    [Arguments("time")]
    [Arguments("limit")]
    [Arguments("unlimited")]
    [Arguments("added-point")]
    [Arguments("removed-point")]
    [Arguments("added-day")]
    [Arguments("removed-day")]
    public void ShouldCompareSchedulesAsDifferent_WhenTheirContentsChange(string change)
    {
        // Arrange
        var left = new DownloadSchedule
        {
            Enabled = true,
            Days = new()
            {
                ["Monday"] = new() { ["09:00"] = 100, ["17:00"] = null },
            },
        };
        var right = left with { Days = new() { ["Monday"] = new(left.Days["Monday"]) } };
        switch (change)
        {
            case "enabled":
                right = right with { Enabled = false };
                break;
            case "day":
                right = right with { Days = new() { ["Tuesday"] = right.Days["Monday"] } };
                break;
            case "time":
                right.Days["Monday"] = new() { ["09:30"] = 100, ["17:00"] = null };
                break;
            case "limit":
                right.Days["Monday"]["09:00"] = 200;
                break;
            case "unlimited":
                right.Days["Monday"]["09:00"] = null;
                break;
            case "added-point":
                right.Days["Monday"]["10:00"] = 300;
                break;
            case "removed-point":
                right.Days["Monday"].Remove("17:00");
                break;
            case "added-day":
                right.Days["Tuesday"] = new() { ["08:00"] = 400 };
                break;
            case "removed-day":
                right.Days.Clear();
                break;
        }

        // Act
        var equal = left == right;
        var equalInReverse = right == left;

        // Assert
        equal.ShouldBeFalse();
        equalInReverse.ShouldBeFalse();
    }

    [Test]
    public void ShouldCompareEmptySchedulesByValue_AndTreatNullAsDifferent()
    {
        // Arrange
        var left = new DownloadSchedule();
        var right = new DownloadSchedule();

        // Act
        var equal = left == right;
        var equalToNull = left.Equals(null);

        // Assert
        equal.ShouldBeTrue();
        equalToNull.ShouldBeFalse();
    }

    [Test]
    public void ShouldReturnTrue_WhenDaysAreEmpty()
    {
        // Act
        var result = DownloadSchedule.IsValidDays(new Dictionary<string, Dictionary<string, int?>>());

        // Assert
        result.ShouldBeTrue();
    }

    [Test]
    public void ShouldReturnFalse_WhenDaysAreNull()
    {
        // Act
        var result = DownloadSchedule.IsValidDays(null);

        // Assert
        result.ShouldBeFalse();
    }

    [Test]
    [Arguments("Funday")]
    [Arguments("")]
    [Arguments("monday")]
    public void ShouldReturnFalse_WhenDayNameIsNotAnExactDayOfWeek(string day)
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>> { [day] = new() { ["09:00"] = 100 } };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeFalse();
    }

    [Test]
    public void ShouldReturnFalse_WhenPointsAreNull()
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = null! };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeFalse();
    }

    [Test]
    [Arguments("9:00")]
    [Arguments("09:0")]
    [Arguments("09:00:00")]
    [Arguments("2X:00")]
    [Arguments("24:00")]
    [Arguments("30:00")]
    [Arguments("0a:00")]
    [Arguments("09:15")]
    [Arguments("09:45")]
    [Arguments("09:10")]
    [Arguments("09:01")]
    [Arguments("09:60")]
    [Arguments("23:31")]
    [Arguments("24:30")]
    [Arguments("09-30")]
    public void ShouldReturnFalse_WhenTimeIsMalformed(string time)
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { [time] = 100 } };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-2)]
    [Arguments(-100)]
    public void ShouldReturnFalse_WhenLimitIsNeitherPositiveNorPause(int limit)
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["09:00"] = limit } };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeFalse();
    }

    [Test]
    [Arguments("00:00")]
    [Arguments("00:30")]
    [Arguments("23:00")]
    [Arguments("23:30")]
    public void ShouldReturnTrue_WhenTimeIsAtHalfHourDayBoundary(string time)
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>> { ["Sunday"] = new() { [time] = 100 } };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeTrue();
    }

    [Test]
    [Arguments(1)]
    [Arguments(int.MaxValue)]
    public void ShouldReturnTrue_WhenLimitIsAtPositiveBoundary(int limit)
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>> { ["Monday"] = new() { ["09:00"] = limit } };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeTrue();
    }

    [Test]
    [Arguments("23:30", 0)]
    [Arguments("23:45", 100)]
    public void ShouldRejectEntireSchedule_WhenOnlyLastPointIsInvalid(string time, int limit)
    {
        var days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Monday"] = new() { ["09:00"] = 100 },
            ["Sunday"] = new() { ["00:00"] = null, [time] = limit },
        };

        DownloadSchedule.IsValidDays(days).ShouldBeFalse();
    }

    [Test]
    public void ShouldReturnTrue_WhenValidScheduleContainsLimitedPausedAndUnlimitedPoints()
    {
        // Arrange
        var days = new Dictionary<string, Dictionary<string, int?>>
        {
            ["Monday"] = new() { ["09:00"] = 100, ["17:30"] = null },
            ["Sunday"] = new() { ["23:00"] = 300, ["23:30"] = DownloadSchedule.Pause },
        };

        // Act
        var result = DownloadSchedule.IsValidDays(days);

        // Assert
        result.ShouldBeTrue();
    }
}
