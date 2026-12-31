namespace Reaparr.Application.UnitTests;

public class RefreshLibraryAccessAggregationUnitTests : BaseUnitTest<RefreshLibraryAccessHandler>
{
    [Test]
    public async Task ShouldReconcileSuccessfulEmptyServersAndPreserveFailedServers_WhenRefreshesCompleteWithMixedResults()
    {
        // Arrange
        var seed = await SetupDatabase(4601, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 5;
        });
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var servers = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(5);
        var libraries = FakeData
            .GetPlexLibrary(seed)
            .RuleFor(x => x.PlexServerId, servers[1].Id)
            .Generate(1)
            .ToApiLibraries(new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        var gates = MockPendingRefreshes(servers.Take(4));
        var reports = new List<PlexLibraryAccessRapport>
        {
            new PlexLibraryAccessRapport(account.DisplayName, servers[1].Id, servers[1].Name).AddGranted(
                42,
                libraries[0].Name
            ),
            new PlexLibraryAccessRapport(account.DisplayName, servers[2].Id, servers[2].Name).AddRevoked(
                43,
                "Previous library"
            ),
        };
        var firstTimeout = ResultExtensions
            .Create504GatewayTimeoutResult("First timeout")
            .ToResult<List<PlexLibrary>>();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<AddOrUpdatePlexLibrariesCommand>(command =>
                        command.PlexAccountId == account.Id
                        && command
                            .SuccessfulServerLibraries.Keys.Order()
                            .SequenceEqual(new[] { servers[1].Id, servers[2].Id }.Order())
                        && command
                            .SuccessfulServerLibraries[servers[1].Id]
                            .Select(library => library.PlexServerId)
                            .SequenceEqual(new[] { servers[1].Id })
                        && command.SuccessfulServerLibraries[servers[2].Id].Count == 0
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(reports))
            .Verifiable(Times.Once());

        // Act: all refreshes must start before any of them is released.
        var execution = Sut.ExecuteAsync(
            new RefreshLibraryAccessCommand(account.Id) { PendingInspectionIds = new HashSet<int> { servers[4].Id } },
            CancellationToken
        );
        await Task.WhenAll(gates.Values.Select(x => x.Started.Task)).WaitAsync(CancellationToken);
        gates[servers[1].Id].Completion.SetResult(Result.Ok(libraries));
        gates[servers[2].Id].Completion.SetResult(Result.Ok(new List<PlexLibrary>()));
        gates[servers[3].Id].Completion.SetResult(Result.Fail<List<PlexLibrary>>("Not a timeout"));
        gates[servers[0].Id].Completion.SetResult(firstTimeout);
        var result = await execution;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.OfflineServers.ShouldBe([servers[0].Id]);
        result.Value.FailedServers.ShouldBe([servers[3].Id]);
        result.Value.Reports.ShouldBe(reports);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<GetLibrarySectionsCommand>(c => c.PlexServerId == servers[4].Id),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldSkipSectionReadsAndReconciliation_WhenAllServersAwaitInspection()
    {
        await SetupDatabase(4605, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        using var db = IDbContext;
        var accountId = await db.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var pending = await db
            .PlexAccountServers.Where(x => x.PlexAccountId == accountId)
            .Select(x => x.PlexServerId)
            .ToHashSetAsync(CancellationToken);
        pending.Count.ShouldBe(2);

        var result = await Sut.ExecuteAsync(
            new RefreshLibraryAccessCommand(accountId) { PendingInspectionIds = pending },
            CancellationToken
        );

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Reports.ShouldBeEmpty();
        result.Value.OfflineServers.ShouldBeEmpty();
        result.Value.FailedServers.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReportOfflineServersOnlyForAccountRefresh_WhenAllServersAreOffline(bool specificServer)
    {
        await SetupDatabase(4603, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        var accountId = await IDbContext.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var ids = await IDbContext.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        ids.Count.ShouldBe(2);
        var executor = Mock.Mock<ICommandExecutor>();
        var offline = ResultExtensions
            .Create504GatewayTimeoutResult("No online connections")
            .ToResult<List<PlexLibrary>>();
        foreach (var id in ids)
            executor
                .Setup(x => x.Send(new GetLibrarySectionsCommand(id, accountId), CancellationToken))
                .ReturnsAsync(offline)
                .Verifiable(specificServer && id != ids[0] ? Times.Never() : Times.Once());
        var sink = new Mock<Serilog.Core.ILogEventSink>();
        await using var logger = new Serilog.LoggerConfiguration()
            .MinimumLevel.Warning()
            .WriteTo.Sink(sink.Object)
            .CreateLogger();
        var handler = new RefreshLibraryAccessHandler(logger, executor.Object, IDbContext, executor.Object);

        var result = await handler.ExecuteAsync(
            new RefreshLibraryAccessCommand(accountId, specificServer ? ids[0] : 0),
            CancellationToken
        );

        if (specificServer)
        {
            result.IsFailed.ShouldBeTrue();
            result.Errors.ShouldBe(offline.Errors);
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            result.Value.OfflineServers.ShouldBe(ids, ignoreOrder: true);
            result.Value.FailedServers.ShouldBeEmpty();
            result.Value.Reports.ShouldBeEmpty();
        }
        executor.Verify();
        executor.Verify(
            x => x.Send(It.IsAny<AddOrUpdatePlexLibrariesCommand>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
        sink.Verify(
            x => x.Emit(It.Is<Serilog.Events.LogEvent>(e => e.Level == Serilog.Events.LogEventLevel.Warning)),
            Times.Exactly(specificServer ? 1 : 2)
        );
        sink.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldSkipOutboundSectionRead_WhenDeadlineExpiredDuringLocalWork()
    {
        await SetupDatabase(76212, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var access = await IDbContext.PlexAccountLibraries.SingleAsync(CancellationToken);
        var command = new RefreshLibraryAccessCommand(access.PlexAccountId)
        {
            PlexRequestToken = new CancellationToken(true),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Single().Message.ShouldBe("The account refresh deadline was reached. Retry the refresh.");
        (await IDbContext.PlexAccountLibraries.SingleAsync(CancellationToken)).PlexLibraryId.ShouldBe(
            access.PlexLibraryId
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetLibrarySectionsCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<AddOrUpdatePlexLibrariesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldDistinguishCallerCancellationFromSectionTimeout_WhenNoSectionReadCompletes(
        bool cancelCaller
    )
    {
        // Arrange
        await SetupDatabase(4604, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        var accountId = await IDbContext.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var ids = await IDbContext.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        var plexToken = deadline.Token;
        var executor = Mock.Mock<ICommandExecutor>();
        var stalled = new TaskCompletionSource<Result<List<PlexLibrary>>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var cancelled = ResultExtensions.TaskIsCancelled("ToResponse").ToResult<List<PlexLibrary>>();
        await using var registration = plexToken.Register(() => stalled.SetResult(cancelled));
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(ids[0], accountId), plexToken))
            .ReturnsAsync(ResultExtensions.Create504GatewayTimeoutResult().ToResult<List<PlexLibrary>>())
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(ids[1], accountId), plexToken))
            .Returns(stalled.Task)
            .Verifiable(Times.Once());

        // Act
        var pending = Sut.ExecuteAsync(
            new RefreshLibraryAccessCommand(accountId) { PlexRequestToken = plexToken },
            caller.Token
        );
        await (cancelCaller ? caller : deadline).CancelAsync();
        var result = await pending;

        // Assert
        result.IsCancelled.ShouldBe(cancelCaller);
        if (cancelCaller)
        {
            result.Errors.ShouldBe(cancelled.Errors);
            result.ValueOrDefault.ShouldBeNull();
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            result.Value.Reports.ShouldBeEmpty();
            result.Value.OfflineServers.ShouldBe([ids[0]]);
            result.Value.FailedServers.ShouldBe([ids[1]]);
        }
        executor.Verify();
        executor.Verify(
            x => x.Send(It.IsAny<AddOrUpdatePlexLibrariesCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveFailureAndCancellationWithoutUpdatingLibraries_WhenNoRefreshSucceeds(bool cancelled)
    {
        // Arrange
        await SetupDatabase(4602, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });
        var servers = await IDbContext.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(2);
        var first = ResultExtensions.Create504GatewayTimeoutResult("Timed out").ToResult<List<PlexLibrary>>();
        var second = cancelled
            ? ResultExtensions.TaskIsCancelled(nameof(GetLibrarySectionsCommand)).ToResult<List<PlexLibrary>>()
            : Result.Fail<List<PlexLibrary>>("Different failure");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetLibrarySectionsCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (ICommand<Result<List<PlexLibrary>>> command, CancellationToken _) =>
                    Task.FromResult(((GetLibrarySectionsCommand)command).PlexServerId == servers[0].Id ? first : second)
            );

        // Act
        var result = await Sut.ExecuteAsync(new RefreshLibraryAccessCommand(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.IsCancelled.ShouldBe(cancelled);
        var expectedErrors = cancelled ? second.Errors.AsEnumerable() : first.Errors.Concat(second.Errors);
        result.Errors.ShouldBe(expectedErrors, ignoreOrder: true);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<AddOrUpdatePlexLibrariesCommand>(), It.IsAny<CancellationToken>()),
                Times.Never
            );
    }

    private Dictionary<
        int,
        (TaskCompletionSource Started, TaskCompletionSource<Result<List<PlexLibrary>>> Completion)
    > MockPendingRefreshes(IEnumerable<PlexServer> servers)
    {
        var gates = servers.ToDictionary(
            x => x.Id,
            _ =>
                (
                    Started: new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                    Completion: new TaskCompletionSource<Result<List<PlexLibrary>>>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    )
                )
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GetLibrarySectionsCommand>(), It.IsAny<CancellationToken>()))
            .Returns(
                (ICommand<Result<List<PlexLibrary>>> command, CancellationToken _) =>
                {
                    var gate = gates[((GetLibrarySectionsCommand)command).PlexServerId];
                    gate.Started.SetResult();
                    return gate.Completion.Task;
                }
            );
        return gates;
    }
}
