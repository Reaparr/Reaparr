using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class RefreshPlexServerAccountsAccessEndpointUnitTests
    : BaseEndpointUnitTest<
        RefreshPlexServerAccountsAccessEndpoint,
        RefreshPlexServerAccountsAccessEndpointRequest,
        ResultDTO<List<RefreshPlexAccountAccessRapportDTO>>
    >
{
    [Test]
    public async Task ShouldKeepCompletedAccountAndStopAtSharedDeadline_WhenServerRefreshRunsOutOfTime()
    {
        var clock = new Mock<TimeProvider>();
        long now = 0;
        clock.SetupGet(x => x.TimestampFrequency).Returns(TimeSpan.TicksPerSecond);
        clock.Setup(x => x.GetTimestamp()).Returns(() => now);
        SetupDependencies(builder => builder.RegisterInstance(clock.Object).As<TimeProvider>());
        await SetupDatabase(76213, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
        });
        var serverId = await IDbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var ids = await IDbContext.PlexAccountServers.Select(x => x.PlexAccountId).ToListAsync(CancellationToken);
        ids.Count.ShouldBe(2);
        var executor = Mock.Mock<ICommandExecutor>();
        var completed = 0;
        executor
            .Setup(x =>
                x.Send(
                    It.Is<RefreshPlexAccountAccessCommand>(c => ids.Contains(c.PlexAccountId) && c.BatchStartedAt == 0),
                    CancellationToken
                )
            )
            .Returns(
                (ICommand<Result<List<RefreshPlexAccountAccessRapportDTO>>> request, CancellationToken _) =>
                {
                    completed = ((RefreshPlexAccountAccessCommand)request).PlexAccountId;
                    now = TimeSpan.FromSeconds(24).Ticks;
                    return Task.FromResult(
                        Result.Ok(
                            new List<RefreshPlexAccountAccessRapportDTO> { new(completed, "Account") { Access = [] } }
                        )
                    );
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.PlexAccessRefreshRequested(
                    TelemetryScope.Server,
                    It.IsAny<Result<List<RefreshPlexAccountAccessRapportDTO>>>(),
                    null,
                    serverId,
                    2
                )
            )
            .Verifiable(Times.Once());

        var response = await TestEndpointHandleAsync(
            new RefreshPlexServerAccountsAccessEndpointRequest { PlexServerId = serverId },
            services => services.AddSingleton(clock.Object)
        );

        response.Response.ShouldNotBeNull().IsSuccess.ShouldBeFalse();
        response
            .Response.Errors.Single()
            .Message.ShouldBe("The account refresh deadline was reached. Retry the refresh.");
        response.Response.Value.ShouldNotBeNull().Single().PlexAccountId.ShouldBe(completed);
        executor.Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, false)]
    public async Task ShouldReportPartialFailureAndPreserveCancellation_WhenRefreshingServerAccounts(
        bool failed,
        bool cancelled,
        bool inspectionFailed
    )
    {
        // Arrange
        await SetupDatabase(77605, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = cancelled ? 1 : 2;
        });
        var dbContext = IDbContext;
        var serverId = await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetId = accounts[0].Id;
        var before = await dbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .Select(x => new { x.PlexAccountId, x.PlexServerId })
            .ToListAsync(CancellationToken);
        before.Select(x => x.PlexAccountId).ShouldBe(accounts.Select(x => x.Id));
        var startedAt = TimeProvider.System.GetTimestamp();
        var serverName = await dbContext.PlexServers.Select(x => x.Name).SingleAsync(CancellationToken);
        var reports = accounts
            .Select(a => new RefreshPlexAccountAccessRapportDTO(a.Id, a.DisplayName)
            {
                Access =
                [
                    new PlexServerAccessRapportDTO
                    {
                        PlexServerId = serverId,
                        PlexServerName = serverName,
                        State = a.Id == targetId ? PlexAccessState.Granted : PlexAccessState.Updated,
                        IsServerOffline = false,
                        LibraryAccess = [],
                    },
                ],
            })
            .ToList();
        var failure = new Error(inspectionFailed ? "Inspection scheduling failed" : "Account refresh failed");
        foreach (var report in reports)
        {
            var outcome = Result.Ok(new List<RefreshPlexAccountAccessRapportDTO> { report });
            if (failed && report.PlexAccountId == targetId)
            {
                if (cancelled)
                    outcome = ResultExtensions
                        .TaskIsCancelled("server-account-refresh")
                        .ToResult<List<RefreshPlexAccountAccessRapportDTO>>();
                else if (inspectionFailed)
                    outcome.WithError(failure);
                else
                    outcome = Result.Fail<List<RefreshPlexAccountAccessRapportDTO>>(failure);
            }
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<RefreshPlexAccountAccessCommand>(c =>
                            c.PlexAccountId == report.PlexAccountId && c.BatchStartedAt >= startedAt
                        ),
                        CancellationToken
                    )
                )
                .ReturnsAsync(outcome)
                .Verifiable(Times.Once());
        }

        Result<List<RefreshPlexAccountAccessRapportDTO>>? capturedResult = null;
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.PlexAccessRefreshRequested(
                    TelemetryScope.Server,
                    It.IsAny<Result<List<RefreshPlexAccountAccessRapportDTO>>>(),
                    null,
                    serverId,
                    accounts.Count
                )
            )
            .Callback<TelemetryScope, Result<List<RefreshPlexAccountAccessRapportDTO>>, int?, int?, int>(
                (_, result, _, _, _) => capturedResult = result
            )
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new RefreshPlexServerAccountsAccessEndpointRequest { PlexServerId = serverId },
            services => services.AddSingleton(TimeProvider.System)
        );

        // Assert
        response.ValidationResult!.IsValid.ShouldBeTrue();
        capturedResult.ShouldNotBeNull();
        capturedResult
            .Errors.OfType<ExceptionalError>()
            .Any(error => error.Exception is OperationCanceledException)
            .ShouldBe(cancelled);
        capturedResult.IsFailed.ShouldBe(failed);
        capturedResult.Errors.Count.ShouldBe(failed ? 1 : 0);
        response.Response.ShouldNotBeNull();
        response.Response.IsSuccess.ShouldBe(!failed);
        response.Response.Errors.Count.ShouldBe(failed ? 1 : 0);
        if (!cancelled)
        {
            var expected = reports.Where(x => !failed || inspectionFailed || x.PlexAccountId != targetId).ToList();
            response
                .Response.Value.ShouldNotBeNull()
                .OrderBy(x => x.PlexAccountId)
                .ToList()
                .ShouldBeEquivalentTo(expected);
            capturedResult.ValueOrDefault.ShouldNotBeNull().OrderBy(x => x.PlexAccountId).ShouldBe(expected);
            if (failed)
            {
                response.Response.Errors.Single().Message.ShouldBe(failure.Message);
                capturedResult.Errors.Single().ShouldBeSameAs(failure);
            }
        }
        (
            await dbContext
                .PlexAccountServers.OrderBy(x => x.PlexAccountId)
                .Select(x => new { x.PlexAccountId, x.PlexServerId })
                .ToListAsync(CancellationToken)
        ).ShouldBe(before);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }
}
