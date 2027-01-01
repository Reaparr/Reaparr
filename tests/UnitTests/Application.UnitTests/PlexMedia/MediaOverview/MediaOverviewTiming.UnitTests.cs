using FlexQuery.NET.Models;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class MediaOverviewTimingUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(249, 199, LogEventLevel.Verbose)]
    [Arguments(249, 200, LogEventLevel.Debug)]
    [Arguments(250, 150, LogEventLevel.Debug)]
    [Arguments(999, 300, LogEventLevel.Debug)]
    [Arguments(1000, 300, LogEventLevel.Warning)]
    public void ShouldEscalateSlowQueriesOrPhases(int totalMs, int phaseMs, LogEventLevel expected) =>
        MediaOverviewTiming
            .QueryLevel(TimeSpan.FromMilliseconds(totalMs), TimeSpan.FromMilliseconds(phaseMs))
            .ShouldBe(expected);

    [Test]
    [Arguments(1999, LogEventLevel.Verbose)]
    [Arguments(2000, LogEventLevel.Debug)]
    [Arguments(9999, LogEventLevel.Debug)]
    [Arguments(10000, LogEventLevel.Warning)]
    public void ShouldEscalateSlowRebuilds(int totalMs, LogEventLevel expected) =>
        MediaOverviewTiming.RebuildLevel(TimeSpan.FromMilliseconds(totalMs)).ShouldBe(expected);

    [Test]
    [Arguments("private", true)]
    [Arguments("x", false)]
    public void ShouldTagTheRequestWithoutSearchText_WhenQueryLoggingIsDisabled(string term, bool hasQuery)
    {
        using var request = new System.Diagnostics.Activity("request").Start();
        using var logger = new LoggerConfiguration().MinimumLevel.Fatal().CreateLogger();
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = 1,
            FilterOwnedMedia = false,
            FilterOfflineMedia = false,
            SearchTerms = [term],
            Parameters = new FlexQueryParameters { Page = 1, PageSize = 10 },
        };
        using (var timing = new MediaOverviewTiming(logger, filter))
            timing.RecordSnapshotPath("canonical", "snapshot_missing");

        request.GetTagItem(TelemetryProperty.Libraries.SnapshotPath).ShouldBe("canonical");
        request.GetTagItem(TelemetryProperty.Libraries.FallbackReason).ShouldBe("snapshot_missing");
        request
            .GetTagItem(TelemetryProperty.Libraries.QueryDurationMs)
            .ShouldBeOfType<double>()
            .ShouldBeGreaterThanOrEqualTo(0);
        request.GetTagItem(TelemetryProperty.HasQuery).ShouldBe(hasQuery);
        request.GetTagItem(TelemetryProperty.MediaType).ShouldBe("Movie");
        request.Tags.ShouldNotContain(tag => tag.Value == term);
    }

    [Test]
    public void ShouldKeepPageRowCountAcrossLaterQueryPhases()
    {
        using var capture = TestCorrelator.CreateContext();
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.TestCorrelator().CreateLogger();
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = 1,
            FilterOwnedMedia = false,
            FilterOfflineMedia = false,
            Parameters = new FlexQueryParameters
            {
                Page = 2,
                PageSize = 10,
                Sort = "year:desc",
            },
        };

        using (var timing = new MediaOverviewTiming(logger, filter))
        {
            timing.RecordPhase("Items", 7);
            timing.RecordPhase("ApplyComparison");
        }

        var summary = TestCorrelator.GetLogEventsFromContextId(capture.Id).ShouldHaveSingleItem();
        summary.GetIntProperty("RowCount").ShouldBe(7);
        summary.GetIntProperty("Page").ShouldBe(2);
        summary.GetIntProperty("PageSize").ShouldBe(10);
        summary.GetStringProperty("Sort").ShouldBe("year:desc");
    }

    [Test]
    public void ShouldSurfaceSlowLeaseWaitSeparatelyFromRebuildWork()
    {
        using var capture = TestCorrelator.CreateContext();
        using var logger = new LoggerConfiguration().MinimumLevel.Warning().WriteTo.TestCorrelator().CreateLogger();
        using (var timing = new MediaOverviewTiming(logger, [PlexMediaType.Movie], TimeSpan.FromMinutes(5)))
        {
            timing.StartRebuild(PlexMediaType.Movie);
            timing.RecordPhase("Load", 3);
        }

        var summary = TestCorrelator.GetLogEventsFromContextId(capture.Id).ShouldHaveSingleItem();
        summary.GetIntProperty("LeaseWaitMs").ShouldBe(300000);
        summary.GetIntProperty("RowCount").ShouldBe(3);
        summary.GetStringProperty("SlowestPhase").ShouldBe("Load");
    }

    [Test]
    public async Task ShouldReportReplacedRowsOnceForTheRebuiltSnapshot()
    {
        await SetupDatabase(84002, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 3;
        });
        var movieIds = await IDbContext.PlexMovies.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        movieIds.Count.ShouldBe(3);
        await using var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.TestCorrelator()
            .CreateLogger();
        var handler = Mock.Create<RebuildMediaOverviewCommandHandler>(
            new NamedParameter("coordinator", new MediaOverviewRebuildCoordinator()),
            new NamedParameter("log", logger)
        );
        using var capture = TestCorrelator.CreateContext();

        var result = await handler.ExecuteAsync(
            new RebuildMediaOverviewCommand([PlexMediaType.Movie]),
            CancellationToken
        );

        result.IsSuccess.ShouldBeTrue();
        var snapshotIds = await IDbContext
            .MediaOverviewMovieSnapshots.OrderBy(x => x.PlexMovieId)
            .Select(x => x.PlexMovieId)
            .ToListAsync(CancellationToken);
        snapshotIds.ShouldBe(movieIds);
        var summary = TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Single(e => e.Properties.ContainsKey("SlowestPhase"));
        summary.GetIntProperty("RowCount").ShouldBe(movieIds.Count);
        summary.GetStringProperty("SlowestMediaType").ShouldBe(nameof(PlexMediaType.Movie));
        summary.GetStringProperty("SlowestPhase").ShouldBeOneOf("Load", "Rank", "Replace");
    }
}
