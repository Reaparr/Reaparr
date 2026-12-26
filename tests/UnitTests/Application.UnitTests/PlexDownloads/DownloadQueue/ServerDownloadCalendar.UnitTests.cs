namespace Reaparr.Application.UnitTests;

public class ServerDownloadCalendarUnitTests
{
    [Test]
    public void ShouldBeValid_WhenScheduleIsNull()
    {
        // Act
        var isValid = ServerDownloadCalendar.IsValid(null);

        // Assert
        isValid.ShouldBeTrue();
    }

    [Test]
    public void ShouldBeValid_WhenDisabledWithNoWindows()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = false,
            TimeZone = null,
            Windows = [],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeTrue();
    }

    [Test]
    public void ShouldBeValid_WhenDisabledWithValidWindows()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = false,
            TimeZone = "Europe/Amsterdam",
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 7],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
            ],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeTrue();
    }

    [Test]
    public void ShouldBeInvalid_WhenWindowsListIsNull()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows = null!,
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    public void ShouldBeInvalid_WhenWindowItemIsNull()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows = [null!],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ShouldBeInvalid_WhenDaysAreNullOrEmpty(bool missing)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = missing ? null! : [],
                    FromMinute = 0,
                    UntilMinute = 60,
                },
            ],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(8)]
    public void ShouldBeInvalid_WhenIsoDayIsOutOfRange(int day)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [day],
                    FromMinute = 0,
                    UntilMinute = 60,
                },
            ],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    [Arguments(-1, 60)]
    [Arguments(0, 1441)]
    [Arguments(60, 60)]
    [Arguments(1440, 1440)]
    [Arguments(0, 0)]
    public void ShouldBeInvalid_WhenTimesAreMalformed(int fromMinute, int untilMinute)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = fromMinute,
                    UntilMinute = untilMinute,
                },
            ],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    public void ShouldBeInvalid_WhenEnabledWithNoWindows()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows = [],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    public void ShouldBeInvalid_WhenOverrideZoneIsUnknown()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = "Not/AZone",
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 0,
                    UntilMinute = 60,
                },
            ],
        };

        // Act
        var isValid = ServerDownloadCalendar.IsValid(schedule);

        // Assert
        isValid.ShouldBeFalse();
    }

    [Test]
    public void ShouldEvaluateToNull_WhenScheduleIsNull()
    {
        // Act
        var status = ServerDownloadCalendar.Evaluate(
            null,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T22:00:00Z")
        );

        // Assert
        status.ShouldBeNull();
    }

    [Test]
    public void ShouldEvaluateToNull_WhenScheduleIsDisabled()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = false,
            TimeZone = null,
            Windows = [],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T22:00:00Z")
        );

        // Assert
        status.ShouldBeNull();
    }

    [Test]
    [Arguments("2026-01-12T21:59:00Z", false, "2026-01-12T22:00:00Z")]
    [Arguments("2026-01-12T22:00:00Z", true, "2026-01-13T05:00:00Z")]
    [Arguments("2026-01-13T02:00:00Z", true, "2026-01-13T05:00:00Z")]
    [Arguments("2026-01-13T05:00:00Z", false, "2026-01-13T22:00:00Z")]
    public void ShouldEvaluateOvernightWindowInEuropeAmsterdam(
        string nowUtc,
        bool expectedAllowed,
        string expectedNextChangeUtc
    )
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(schedule, "Europe/Amsterdam", DateTimeOffset.Parse(nowUtc));

        // Assert
        status.ShouldNotBeNull();
        status.TimeZone.ShouldBe("Europe/Amsterdam");
        status.IsAllowed.ShouldBe(expectedAllowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(expectedNextChangeUtc));
    }

    [Test]
    [Arguments("Europe/Amsterdam", true, "2026-01-16T05:00:00Z")]
    [Arguments("America/New_York", false, "2026-01-16T04:00:00Z")]
    public void ShouldEvaluateInEachServersZone_WhenDetectedZonesDiffer(
        string detectedTimeZone,
        bool expectedAllowed,
        string expectedNextChangeUtc
    )
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            detectedTimeZone,
            DateTimeOffset.Parse("2026-01-15T22:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.TimeZone.ShouldBe(detectedTimeZone);
        status.IsAllowed.ShouldBe(expectedAllowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(expectedNextChangeUtc));
    }

    [Test]
    public void ShouldUseOverrideZone_InsteadOfDetectedZone()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = "America/New_York",
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-15T22:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.TimeZone.ShouldBe("America/New_York");
        status.IsAllowed.ShouldBeFalse();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-16T04:00:00Z"));
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("Not/AZone")]
    public void ShouldDenyWithoutZone_WhenNoUsableDetectedZone(string? detectedTimeZone)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 0,
                    UntilMinute = 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            detectedTimeZone,
            DateTimeOffset.Parse("2026-01-12T00:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.TimeZone.ShouldBeNull();
        status.IsAllowed.ShouldBeFalse();
        status.NextChangeAt.ShouldBeNull();
    }

    [Test]
    public void ShouldDenyWithoutZone_WhenActiveOverrideZoneIsInvalid()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = "Not/AZone",
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 0,
                    UntilMinute = 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T00:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.TimeZone.ShouldBeNull();
        status.IsAllowed.ShouldBeFalse();
        status.NextChangeAt.ShouldBeNull();
    }

    [Test]
    public void ShouldDeny_WhenActiveScheduleFailsValidation()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = "Europe/Amsterdam",
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [],
                    FromMinute = 0,
                    UntilMinute = 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T00:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.TimeZone.ShouldBeNull();
        status.IsAllowed.ShouldBeFalse();
        status.NextChangeAt.ShouldBeNull();
    }

    [Test]
    [Arguments("2026-01-13T02:00:00Z", true, "2026-01-13T05:00:00Z")]
    [Arguments("2026-01-13T05:00:00Z", false, "2026-01-19T22:00:00Z")]
    public void ShouldRollOverWeek_WhenWindowBelongsToMonday(
        string nowUtc,
        bool expectedAllowed,
        string expectedNextChangeUtc
    )
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(schedule, "Europe/Amsterdam", DateTimeOffset.Parse(nowUtc));

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBe(expectedAllowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(expectedNextChangeUtc));
    }

    [Test]
    public void ShouldEvaluateSundayOvernightWindow_WhenSpillingIntoMonday()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T00:00:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-12T05:00:00Z"));
    }

    [Test]
    [Arguments(1440)]
    [Arguments(0)]
    public void ShouldTreatUntilMidnightAsNextDayEnd_WhenUntilIs1440OrZero(int untilMinute)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 22 * 60,
                    UntilMinute = untilMinute,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T22:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-12T23:00:00Z"));
    }

    [Test]
    [Arguments("2026-01-11T23:30:00Z", false, "2026-01-12T00:00:00Z")]
    [Arguments("2026-01-12T01:00:00Z", true, "2026-01-12T02:00:00Z")]
    [Arguments("2026-01-12T03:00:00Z", false, "2026-01-12T04:00:00Z")]
    [Arguments("2026-01-12T05:00:00Z", true, "2026-01-12T06:00:00Z")]
    [Arguments("2026-01-12T07:00:00Z", false, "2026-01-19T00:00:00Z")]
    public void ShouldEvaluateTwoDailyRanges(string nowUtc, bool expectedAllowed, string expectedNextChangeUtc)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 60,
                    UntilMinute = 180,
                },
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 300,
                    UntilMinute = 420,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(schedule, "Europe/Amsterdam", DateTimeOffset.Parse(nowUtc));

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBe(expectedAllowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(expectedNextChangeUtc));
    }

    [Test]
    [Arguments("2026-01-12T01:00:00Z")]
    [Arguments("2026-01-12T03:00:00Z")]
    public void ShouldUnionOverlappingRanges_WhenNextCloseIsAfterBothRanges(string nowUtc)
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 60,
                    UntilMinute = 300,
                },
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 180,
                    UntilMinute = 420,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(schedule, "Europe/Amsterdam", DateTimeOffset.Parse(nowUtc));

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-12T06:00:00Z"));
    }

    [Test]
    public void ShouldUnionOverlappingRanges_AcrossDays()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 23 * 60,
                    UntilMinute = 6 * 60,
                },
                new ServerDownloadWindow
                {
                    Days = [2],
                    FromMinute = 60,
                    UntilMinute = 240,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-13T02:00:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-13T05:00:00Z"));
    }

    [Test]
    public void ShouldNotReportChangeAtAdjacentBoundary_WhenRangesTouch()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 60,
                    UntilMinute = 120,
                },
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 120,
                    UntilMinute = 180,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T00:30:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-12T02:00:00Z"));
    }

    [Test]
    public void ShouldUseAdjacentSundayAndMondayWindows_AcrossWeekBoundary()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 23 * 60,
                    UntilMinute = 1440,
                },
                new ServerDownloadWindow
                {
                    Days = [1],
                    FromMinute = 0,
                    UntilMinute = 120,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T00:00:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-01-12T01:00:00Z"));
    }

    [Test]
    public void ShouldHaveNoNextChange_WhenSingleWindowCoversWholeWeek()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 0,
                    UntilMinute = 1440,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-03-29T01:00:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBeNull();
    }

    [Test]
    public void ShouldHaveNoNextChange_WhenAdjacentWindowsCoverWholeWeek()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 0,
                    UntilMinute = 720,
                },
                new ServerDownloadWindow
                {
                    Days = [1, 2, 3, 4, 5, 6, 7],
                    FromMinute = 720,
                    UntilMinute = 1440,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-01-12T12:00:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBeNull();
    }

    [Test]
    public void ShouldSkipWholeWeeklyWindow_WhenSpringForwardGapContainsIt()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 2 * 60 + 10,
                    UntilMinute = 2 * 60 + 50,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-03-29T01:00:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeFalse();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-04-05T00:10:00Z"));
    }

    [Test]
    public void ShouldCloseAtGapTransition_WhenWindowEndsInSkippedHour()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 90,
                    UntilMinute = 150,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-03-29T00:45:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-03-29T01:00:00Z"));
    }

    [Test]
    public void ShouldOpenAtGapTransition_WhenWindowStartsInSkippedHour()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 150,
                    UntilMinute = 240,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-03-29T00:45:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeFalse();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-03-29T01:00:00Z"));
    }

    [Test]
    public void ShouldStayOpenAcrossGap_WhenWindowSpansSkippedHour()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 90,
                    UntilMinute = 240,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-03-29T00:45:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-03-29T02:00:00Z"));
    }

    [Test]
    [Arguments("2026-10-25T00:30:00Z", true, "2026-10-25T00:50:00Z")]
    [Arguments("2026-10-25T00:55:00Z", false, "2026-10-25T01:10:00Z")]
    [Arguments("2026-10-25T01:30:00Z", true, "2026-10-25T01:50:00Z")]
    [Arguments("2026-10-25T01:55:00Z", false, "2026-11-01T01:10:00Z")]
    public void ShouldFollowWallClockAcrossBothOccurrences_WhenWindowRepeatsDuringFallBack(
        string nowUtc,
        bool expectedAllowed,
        string expectedNextChangeUtc
    )
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 2 * 60 + 10,
                    UntilMinute = 2 * 60 + 50,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(schedule, "Europe/Amsterdam", DateTimeOffset.Parse(nowUtc));

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBe(expectedAllowed);
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse(expectedNextChangeUtc));
    }

    [Test]
    public void ShouldStayOpenAcrossRepeatedHour_WhenWindowSpansFallBack()
    {
        // Arrange
        var schedule = new ServerDownloadSchedule
        {
            Enabled = true,
            TimeZone = null,
            Windows =
            [
                new ServerDownloadWindow
                {
                    Days = [7],
                    FromMinute = 90,
                    UntilMinute = 210,
                },
            ],
        };

        // Act
        var status = ServerDownloadCalendar.Evaluate(
            schedule,
            "Europe/Amsterdam",
            DateTimeOffset.Parse("2026-10-25T00:45:00Z")
        );

        // Assert
        status.ShouldNotBeNull();
        status.IsAllowed.ShouldBeTrue();
        status.NextChangeAt.ShouldBe(DateTimeOffset.Parse("2026-10-25T02:30:00Z"));
    }
}
