using System.Diagnostics;
using PostHog;
using Reaparr.Identity.Contracts;

namespace Reaparr.Application.UnitTests;

public class RefreshPlexAccountAccessCommandUnitTests : BaseCommandUnitTest<RefreshPlexAccountAccessCommand>
{
    [Test]
    public async Task ShouldKeepHealthyServersAndContinueToNextAccount_WhenSectionReadExceedsDeadline()
    {
        // Arrange
        var clock = new RetryClock();
        SetupDependencies(builder => builder.RegisterInstance(clock).As<TimeProvider>());
        await SetupDatabase(77610, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });
        var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var servers = await db.PlexServers.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var stalledId = servers[1].Id;
        var before = await db
            .PlexAccountLibraries.OrderBy(x => x.PlexLibraryId)
            .ThenBy(x => x.PlexAccountId)
            .Select(x => new
            {
                x.PlexLibraryId,
                x.PlexAccountId,
                x.PlexServerId,
            })
            .ToListAsync(CancellationToken);
        before.Count.ShouldBe(4);
        var executor = Mock.Mock<ICommandExecutor>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var libraryHandler = Mock.Create<RefreshLibraryAccessHandler>();
        var notifications = Mock.Mock<INotificationIntegration>();
        foreach (var account in accounts)
        {
            var serverReport = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName);
            foreach (var server in servers)
                serverReport.AddUpdated(server.Id, server.Name);
            var expected = account == accounts[0] ? new[] { servers[0].Id } : servers.Select(x => x.Id).ToArray();
            executor
                .Setup(x =>
                    x.Send(
                        new ValidatePlexTokenCommand(account.GetAuthToken),
                        It.Is<CancellationToken>(ct => ct.CanBeCanceled && !ct.IsCancellationRequested)
                    )
                )
                .ReturnsAsync(
                    Result.Ok(
                        new ValidatePlexTokenCommandResult
                        {
                            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                            ClientId = account.ClientId,
                            Username = account.Username,
                            Email = account.Email,
                            Title = account.Title,
                            PlexId = account.PlexId,
                            Uuid = account.Uuid,
                            AuthenticationToken = account.GetAuthToken,
                            IsValidated = true,
                            ValidatedAt = account.ValidatedAt,
                            Is2Fa = account.Is2Fa,
                        }
                    )
                )
                .Verifiable(Times.Once());
            executor
                .Setup(x =>
                    x.Send(It.Is<RefreshPlexServerAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
                )
                .ReturnsAsync(Result.Ok(serverReport))
                .Verifiable(Times.Once());
            executor
                .Setup(x =>
                    x.Send(It.Is<RefreshLibraryAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
                )
                .Returns(
                    (ICommand<Result<PlexLibraryAccessRefreshResponse>> request, CancellationToken ct) =>
                        libraryHandler.ExecuteAsync((RefreshLibraryAccessCommand)request, ct)
                )
                .Verifiable(Times.Once());
            foreach (var id in expected)
                executor
                    .Setup(x =>
                        x.Send(
                            new GetLibrarySectionsCommand(id, account.Id),
                            It.Is<CancellationToken>(ct => ct.CanBeCanceled && !ct.IsCancellationRequested)
                        )
                    )
                    .ReturnsAsync(Result.Ok(new List<PlexLibrary>()))
                    .Verifiable(Times.Once());
            executor
                .Setup(x =>
                    x.Send(
                        It.Is<AddOrUpdatePlexLibrariesCommand>(c =>
                            c.PlexAccountId == account.Id
                            && c.SuccessfulServerLibraries.Keys.Order().SequenceEqual(expected)
                        ),
                        CancellationToken
                    )
                )
                .ReturnsAsync(Result.Ok(new List<PlexLibraryAccessRapport>()))
                .Verifiable(Times.Once());
            notifications
                .Setup(x => x.TrackPlexServerAccessChanged(serverReport, It.IsAny<PlexLibraryAccessRefreshResponse>()))
                .Verifiable(Times.Once());
            notifications
                .Setup(x =>
                    x.TrackPlexLibraryAccessChangedAsync(account.Id, It.IsAny<PlexLibraryAccessRefreshResponse>())
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        }
        executor
            .Setup(x => x.Send(new GetLibrarySectionsCommand(stalledId, accounts[0].Id), It.IsAny<CancellationToken>()))
            .Returns(
                async (ICommand<Result<List<PlexLibrary>>> _, CancellationToken ct) =>
                {
                    var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    await using var registration = ct.Register(() => stopped.SetResult());
                    started.SetResult();
                    await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
                    return ResultExtensions.TaskIsCancelled("ToResponse").ToResult<List<PlexLibrary>>();
                }
            )
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var pending = TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand()
        );
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var validationTimer = await clock.NextTimerAsync(CancellationToken);
        var timer = await clock.NextTimerAsync(CancellationToken);
        timer.DueTime.ShouldBeLessThanOrEqualTo(validationTimer.DueTime);
        timer.Advance(timer.DueTime - TimeSpan.FromMilliseconds(1));
        pending.IsCompleted.ShouldBeFalse();
        timer.Advance(TimeSpan.FromMilliseconds(1));
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Select(r => r.PlexAccountId).ShouldBe(accounts.Select(a => a.Id));
        result
            .Value.SelectMany(r =>
                r.Access.Select(s => (r.PlexAccountId, s.PlexServerId, s.IsServerOffline, s.LibraryRefreshFailed))
            )
            .ShouldBe([
                (accounts[0].Id, servers[0].Id, false, false),
                (accounts[0].Id, stalledId, false, true),
                (accounts[1].Id, servers[0].Id, false, false),
                (accounts[1].Id, stalledId, false, false),
            ]);
        (
            await db
                .PlexAccountLibraries.OrderBy(x => x.PlexLibraryId)
                .ThenBy(x => x.PlexAccountId)
                .Select(x => new
                {
                    x.PlexLibraryId,
                    x.PlexAccountId,
                    x.PlexServerId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(before);
        executor.Verify();
        notifications.Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreserveAccessAndReportTimeout_WhenPlexValidationOrDiscoveryStalls(bool validation)
    {
        // Arrange
        var clock = new RetryClock();
        SetupDependencies(builder => builder.RegisterInstance(clock).As<TimeProvider>());
        await SetupDatabase(77612, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        await IDbContext.PlexAccounts.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
            CancellationToken
        );
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var serverId = await IDbContext.PlexAccountServers.Select(x => x.PlexServerId).SingleAsync(CancellationToken);
        var libraryId = await IDbContext
            .PlexAccountLibraries.Select(x => x.PlexLibraryId)
            .SingleAsync(CancellationToken);
        var executor = Mock.Mock<ICommandExecutor>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<Result> Stall(CancellationToken ct)
        {
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var registration = ct.Register(() => stopped.SetResult());
            started.SetResult();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            return ResultExtensions.TaskIsCancelled("ToResponse");
        }
        executor
            .Setup(x => x.Send(new ValidatePlexTokenCommand(account.GetAuthToken), It.IsAny<CancellationToken>()))
            .Returns(
                async (ICommand<Result<ValidatePlexTokenCommandResult>> _, CancellationToken ct) =>
                    validation
                        ? (await Stall(ct)).ToResult<ValidatePlexTokenCommandResult>()
                        : Result.Ok(
                            new ValidatePlexTokenCommandResult
                            {
                                SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                                ClientId = account.ClientId,
                                Username = account.Username,
                                Email = account.Email,
                                Title = account.Title,
                                PlexId = account.PlexId,
                                Uuid = account.Uuid,
                                AuthenticationToken = account.GetAuthToken,
                                IsValidated = true,
                                ValidatedAt = account.ValidatedAt,
                                Is2Fa = account.Is2Fa,
                            }
                        )
            )
            .Verifiable(Times.Once());
        var discovery = Mock.Create<RefreshPlexServerAccessCommandHandler>();
        executor
            .Setup(x =>
                x.Send(It.Is<RefreshPlexServerAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
            )
            .Returns(
                (ICommand<Result<RefreshPlexServerAccessRapport>> request, CancellationToken ct) =>
                    discovery.ExecuteAsync((RefreshPlexServerAccessCommand)request, ct)
            )
            .Verifiable(validation ? Times.Never() : Times.Once());
        executor
            .Setup(x => x.Send(new GetAccessiblePlexServersCommand(account.Id), It.IsAny<CancellationToken>()))
            .Returns(
                async (ICommand<Result<PlexServerDiscoveryResult>> _, CancellationToken ct) =>
                    (await Stall(ct)).ToResult<PlexServerDiscoveryResult>()
            )
            .Verifiable(validation ? Times.Never() : Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var pending = TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand()
        );
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var timer = await clock.NextTimerAsync(CancellationToken);
        if (!validation)
            timer = await clock.NextTimerAsync(CancellationToken);
        timer.Advance(TimeSpan.FromSeconds(8));
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.GetStatusCode().ShouldBe(503);
        result.ValueOrDefault.ShouldNotBeNull().ShouldBeEmpty();
        result.Errors.Single().Message.ShouldBe("Plex did not respond in time. Retry the account refresh.");
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        saved.IsValidated.ShouldBeTrue();
        saved.SubscriptionStatus.ShouldBe(
            validation ? PlexSubscriptionStatus.PlexPass : PlexSubscriptionStatus.Unknown
        );
        (await IDbContext.PlexAccountServers.Select(x => x.PlexServerId).SingleAsync(CancellationToken)).ShouldBe(
            serverId
        );
        (await IDbContext.PlexAccountLibraries.Select(x => x.PlexLibraryId).SingleAsync(CancellationToken)).ShouldBe(
            libraryId
        );
        executor.Verify(
            x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        executor.Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldStopBeforeStartingAnotherAccount_WhenManualBatchBudgetExpires()
    {
        // Arrange
        var clock = new Mock<TimeProvider>(MockBehavior.Strict);
        clock.SetupGet(x => x.TimestampFrequency).Returns(TimeSpan.TicksPerSecond);
        clock.Setup(x => x.GetTimestamp()).Returns(TimeSpan.FromSeconds(24).Ticks);
        SetupDependencies(builder => builder.RegisterInstance(clock.Object).As<TimeProvider>());
        await SetupDatabase(77611, config => config.PlexAccountCount = 1);
        var before = await IDbContext
            .PlexAccounts.Select(x => new { x.Id, x.ValidatedAt })
            .SingleAsync(CancellationToken);
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(before.Id) { BatchStartedAt = 0 }
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.GetStatusCode().ShouldBe(503);
        result.ValueOrDefault.ShouldNotBeNull().ShouldBeEmpty();
        result.Errors.Single().Message.ShouldBe("The account refresh deadline was reached. Retry the refresh.");
        (
            await IDbContext.PlexAccounts.Select(x => new { x.Id, x.ValidatedAt }).SingleAsync(CancellationToken)
        ).ShouldBe(before);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    private sealed class AccessClock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;

        public List<TimeSpan> Deadlines { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Deadlines.Add(dueTime);
            return TimeProvider.System.CreateTimer(callback, state, dueTime, period);
        }
    }

    [Test]
    [Arguments(13, 5)]
    [Arguments(19, 2)]
    [Arguments(21, 0)]
    public async Task ShouldExcludeLocalReconciliationFromPlexTimeButNotBatchDeadline(
        int localSeconds,
        int remainingSeconds
    )
    {
        // Arrange
        var clock = new AccessClock();
        SetupDependencies(builder => builder.RegisterInstance(clock).As<TimeProvider>());
        await SetupDatabase(76211, config => config.PlexAccountCount = 1);
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new ValidatePlexTokenCommand(account.GetAuthToken), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                clock.Elapsed += TimeSpan.FromSeconds(1);
                return Task.FromResult(
                    Result.Ok(
                        new ValidatePlexTokenCommandResult
                        {
                            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                            ClientId = account.ClientId,
                            Username = account.Username,
                            Email = account.Email,
                            Title = account.Title,
                            PlexId = account.PlexId,
                            Uuid = account.Uuid,
                            AuthenticationToken = account.GetAuthToken,
                            IsValidated = true,
                            ValidatedAt = account.ValidatedAt,
                            Is2Fa = account.Is2Fa,
                        }
                    )
                );
            })
            .Verifiable(Times.Once());
        var report = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName);
        executor
            .Setup(x =>
                x.Send(It.Is<RefreshPlexServerAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
            )
            .Returns(
                async (ICommand<Result<RefreshPlexServerAccessRapport>> request, CancellationToken ct) =>
                {
                    var discovery = await ((RefreshPlexServerAccessCommand)request).ReadBudget!.ReadAsync(
                        token =>
                        {
                            token.IsCancellationRequested.ShouldBeFalse();
                            clock.Elapsed += TimeSpan.FromSeconds(2);
                            return Task.FromResult(Result.Ok(report));
                        },
                        ct
                    );
                    clock.Elapsed += TimeSpan.FromSeconds(localSeconds);
                    return discovery;
                }
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<RefreshLibraryAccessCommand>(c =>
                        c.PlexAccountId == account.Id
                        && c.PlexRequestToken.HasValue
                        && !c.PlexRequestToken.Value.IsCancellationRequested
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }))
            .Verifiable(remainingSeconds == 0 ? Times.Never() : Times.Once());
        if (remainingSeconds > 0)
        {
            Mock.Mock<INotificationIntegration>()
                .Setup(x => x.TrackPlexServerAccessChanged(report, It.IsAny<PlexLibraryAccessRefreshResponse>()))
                .Verifiable(Times.Once());
            Mock.Mock<INotificationIntegration>()
                .Setup(x =>
                    x.TrackPlexLibraryAccessChangedAsync(account.Id, It.IsAny<PlexLibraryAccessRefreshResponse>())
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        }
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id)
        );

        // Assert
        result.IsCancelled.ShouldBeFalse();
        result.IsSuccess.ShouldBe(remainingSeconds > 0);
        if (remainingSeconds == 0)
        {
            result.Errors.Single().Message.ShouldBe("The account refresh deadline was reached. Retry the refresh.");
            result.ValueOrDefault.ShouldNotBeNull().ShouldBeEmpty();
            clock.Deadlines.ShouldBe([TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(7)]);
        }
        else
        {
            result.Errors.ShouldBeEmpty();
            result.Value.Single().PlexAccountId.ShouldBe(account.Id);
            clock.Deadlines.ShouldBe([
                TimeSpan.FromSeconds(8),
                TimeSpan.FromSeconds(7),
                TimeSpan.FromSeconds(remainingSeconds),
            ]);
        }
        (await IDbContext.PlexAccounts.SingleAsync(CancellationToken)).IsValidated.ShouldBeTrue();
        executor.Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReportLocalContentionWithoutStartingDiscovery_WhenWriterOutlastsRefreshBudget()
    {
        // Arrange
        var clock = new AccessClock { Elapsed = TimeSpan.FromSeconds(23) };
        SetupDependencies(builder => builder.RegisterInstance(clock).As<TimeProvider>());
        await SetupDatabase(76210, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        await using var writer = (DbContext)IDbContext;
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var grant = await IDbContext.PlexAccountLibraries.SingleAsync(CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    new ValidatePlexTokenCommand(account.GetAuthToken),
                    It.Is<CancellationToken>(ct => !ct.IsCancellationRequested)
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                        ClientId = account.ClientId,
                        Username = account.Username,
                        Email = account.Email,
                        Title = account.Title,
                        PlexId = account.PlexId,
                        Uuid = account.Uuid,
                        AuthenticationToken = account.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = account.ValidatedAt,
                        Is2Fa = account.Is2Fa,
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        await using var competing = await writer.Database.BeginTransactionAsync(CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id) { BatchStartedAt = 0 }
        );
        await competing.RollbackAsync(CancellationToken);

        // Assert
        result.IsCancelled.ShouldBeFalse();
        result.GetStatusCode().ShouldBe(503);
        result.Errors.Single().Message.ShouldBe("The database was busy. Retry the account refresh.");
        result.ValueOrDefault.ShouldNotBeNull().ShouldBeEmpty();
        (await IDbContext.PlexAccounts.SingleAsync(CancellationToken)).ValidatedAt.ShouldBe(account.ValidatedAt);
        var retained = await IDbContext.PlexAccountLibraries.SingleAsync(CancellationToken);
        (retained.PlexAccountId, retained.PlexServerId, retained.PlexLibraryId).ShouldBe(
            (account.Id, grant.PlexServerId, grant.PlexLibraryId)
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<RefreshPlexServerAccessCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReportFailureAndPreserveAccess_WhenRevocationTransactionFails()
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77606, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        account.IsValidated.ShouldBeTrue();
        var beforeServers = await dbContext
            .PlexAccountServers.Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
            })
            .ToListAsync(CancellationToken);
        var beforeLibraries = await dbContext
            .PlexAccountLibraries.Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(CancellationToken);
        beforeServers.Single().PlexAccountId.ShouldBe(account.Id);
        beforeLibraries.Single().PlexAccountId.ShouldBe(account.Id);
        await ((DbContext)dbContext).Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectAccessRevocation BEFORE DELETE ON PlexAccountServers "
                + "BEGIN SELECT RAISE(ABORT, 'Injected revocation failure'); END;",
            CancellationToken
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                    It.Is<CancellationToken>(token => token.CanBeCanceled && !token.IsCancellationRequested)
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().ShouldBeOfType<ExceptionalError>();
        var unchanged = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (unchanged.IsValidated, unchanged.ValidatedAt).ShouldBe((true, account.ValidatedAt));
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        (
            await dbContext
                .PlexAccountServers.Select(x => new
                {
                    x.PlexAccountId,
                    x.PlexServerId,
                    x.AuthToken,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(beforeServers);
        (
            await dbContext
                .PlexAccountLibraries.Select(x => new
                {
                    x.PlexAccountId,
                    x.PlexServerId,
                    x.PlexLibraryId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(beforeLibraries);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationIntegration>()
            .Verify(
                x =>
                    x.TrackPlexServerAccessChanged(
                        It.IsAny<RefreshPlexServerAccessRapport>(),
                        It.IsAny<PlexLibraryAccessRefreshResponse>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<RefreshPlexServerAccessCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [Arguments(false, true)]
    public async Task ShouldDiscardValidation_WhenAccountIsReplacedOrDeleted(bool rejected, bool deleted)
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77609, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var server = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var library = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        var savedAt = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        DateTime? replacementTimestamp = rejected ? savedAt : null;
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                    It.Is<CancellationToken>(token => token.CanBeCanceled && !token.IsCancellationRequested)
                )
            )
            .Returns(async () =>
            {
                using var editor = IDbContext;
                var target = editor.PlexAccounts.Where(x => x.Id == account.Id);
                if (deleted)
                    (await target.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
                else
                    (
                        await target.ExecuteUpdateAsync(
                            p =>
                                p.SetProperty(x => x.Password, string.Empty)
                                    .SetProperty(x => x.CustomAuthenticationToken, "replacement-token")
                                    .SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.RemoteWatchPass)
                                    .SetProperty(x => x.IsValidated, rejected)
                                    .SetProperty(x => x.ValidatedAt, replacementTimestamp),
                            CancellationToken
                        )
                    ).ShouldBe(1);
                return rejected
                    ? Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError()
                    : Result.Ok(
                        new ValidatePlexTokenCommandResult
                        {
                            SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                            ClientId = account.ClientId,
                            Username = account.Username,
                            Email = account.Email,
                            Title = account.Title,
                            PlexId = account.PlexId,
                            Uuid = account.Uuid,
                            AuthenticationToken = account.GetAuthToken,
                            IsValidated = true,
                            ValidatedAt = savedAt,
                            Is2Fa = false,
                        }
                    );
            })
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand()).ReturnsAsync(Result.Ok());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBeEmpty();
        using var after = IDbContext;
        if (deleted)
        {
            (await after.PlexAccounts.ToListAsync(CancellationToken)).ShouldBeEmpty();
            (await after.PlexAccountServers.ToListAsync(CancellationToken)).ShouldBeEmpty();
            (await after.PlexAccountLibraries.ToListAsync(CancellationToken)).ShouldBeEmpty();
        }
        else
        {
            var current = await after.PlexAccounts.SingleAsync(CancellationToken);
            current.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.RemoteWatchPass);
            (current.Id, current.GetAuthToken, current.IsValidated, current.ValidatedAt).ShouldBe(
                (account.Id, "replacement-token", rejected, replacementTimestamp)
            );
            var retained = await after.PlexAccountServers.SingleAsync(CancellationToken);
            (retained.PlexAccountId, retained.PlexServerId, retained.AuthToken).ShouldBe(
                (account.Id, server.PlexServerId, server.AuthToken)
            );
            var link = await after.PlexAccountLibraries.SingleAsync(CancellationToken);
            (link.PlexAccountId, link.PlexServerId, link.PlexLibraryId).ShouldBe(
                (account.Id, server.PlexServerId, library.PlexLibraryId)
            );
        }
        executor.Verify();
        executor.Verify(
            x => x.Send(It.IsAny<RefreshPlexServerAccessCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        executor.Verify(
            x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        executor.Verify(
            x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<INotificationIntegration>()
            .Verify(
                x =>
                    x.TrackPlexServerAccessChanged(
                        It.IsAny<RefreshPlexServerAccessRapport>(),
                        It.IsAny<PlexLibraryAccessRefreshResponse>()
                    ),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldTrackOnlyCommittedServerRevocation_WhenLibraryLinkRemovalFails()
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77607, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        var serverLinks = dbContext.PlexAccountServers.Where(x => x.PlexAccountId == account.Id);
        (await serverLinks.Select(x => x.PlexServerId).ToListAsync(CancellationToken)).ShouldBe([server.Id]);
        var libraryLinks = dbContext
            .PlexAccountLibraries.IgnoreQueryFilters()
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            });
        var before = await libraryLinks.SingleAsync(CancellationToken);
        before.PlexAccountId.ShouldBe(account.Id);
        before.PlexServerId.ShouldBe(server.Id);

        // The server command has already committed its removal when it returns the report.
        await serverLinks.ExecuteDeleteAsync(CancellationToken);
        await ((DbContext)dbContext).Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectLibraryUnlink BEFORE DELETE ON PlexAccountLibraries "
                + "BEGIN SELECT RAISE(ABORT, 'Injected library unlink failure'); END;",
            CancellationToken
        );
        var report = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName);
        report.AddRevoked(server.Id, server.Name);
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                    It.Is<CancellationToken>(token => token.CanBeCanceled && !token.IsCancellationRequested)
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                        ClientId = account.ClientId,
                        Username = account.Username,
                        Email = account.Email,
                        Title = account.Title,
                        PlexId = account.PlexId,
                        Uuid = account.Uuid,
                        AuthenticationToken = account.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = account.Is2Fa,
                    }
                )
            )
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(It.Is<RefreshPlexServerAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(report))
            .Verifiable(Times.Once());
        Mock.SendRefreshNotification(isVerifiable: true);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var notifications = Mock.Mock<INotificationIntegration>();
        notifications
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.Is<RefreshPlexServerAccessRapport>(r =>
                        r.PlexAccountId == account.Id
                        && r.Access.Count == 1
                        && r.Access[0].PlexServerId == server.Id
                        && r.Access[0].State == PlexAccessState.Revoked
                    ),
                    It.Is<PlexLibraryAccessRefreshResponse>(r => r.Reports.Count == 0 && r.OfflineServers.Count == 0)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Single().ShouldBeOfType<ExceptionalError>();
        (await serverLinks.Select(x => x.PlexServerId).ToListAsync(CancellationToken)).ShouldBeEmpty();
        (await libraryLinks.ToListAsync(CancellationToken)).ShouldBe([before]);
        (await dbContext.PlexLibraryAccessHistoryEvents.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccessRefreshFinished(
                        account.Id,
                        TelemetryTrigger.Manual,
                        It.Is<ResultBase>(r => r.Errors.Count == 1 && r.Errors[0] == result.Errors[0]),
                        null
                    ),
                Times.Once()
            );
        Mock.Mock<INotificationHubService>().Verify();
        executor.Verify();
        notifications.Verify();
        notifications.Verify(
            x => x.TrackPlexLibraryAccessChangedAsync(It.IsAny<int>(), It.IsAny<PlexLibraryAccessRefreshResponse>()),
            Times.Never()
        );
        executor.Verify(
            x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    public async Task ShouldKeepEarlierFailuresAndStopBeforeNextAccount_WhenValidationIsCancelled()
    {
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77605, config => config.PlexAccountCount = 3);
        var accounts = await IDbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var first = Result.Fail<ValidatePlexTokenCommandResult>("Plex unavailable");
        var second = ResultExtensions.TaskIsCancelled("validation").ToResult<ValidatePlexTokenCommandResult>();
        var attempts = new List<string>();
        var commands = Mock.Mock<ICommandExecutor>();
        commands
            .Setup(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                (ICommand<Result<ValidatePlexTokenCommandResult>> command, CancellationToken _) =>
                {
                    attempts.Add(((ValidatePlexTokenCommand)command).AuthenticationToken);
                    return attempts.Count == 1 ? first : second;
                }
            );

        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand()
        );

        result.IsCancelled.ShouldBeTrue();
        result.ValueOrDefault.ShouldBeNull();
        result.Errors.ShouldBe([first.Errors.Single(), second.Errors.Single()]);
        attempts.ShouldBe([accounts[0].GetAuthToken, accounts[1].GetAuthToken]);
        commands.Verify(
            x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2)
        );
        commands.VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("validation", false, false)]
    [Arguments("server", false, false)]
    [Arguments("library", false, false)]
    [Arguments("validation", true, false)]
    [Arguments("server", true, false)]
    [Arguments("library", true, false)]
    [Arguments("validation", false, true)]
    [Arguments("server", false, true)]
    [Arguments("library", false, true)]
    [Arguments("validation", true, true)]
    [Arguments("server", true, true)]
    [Arguments("library", true, true)]
    [Arguments("committed-server", true, true)]
    [Arguments("committed-server", false, true)]
    public async Task ShouldPreserveStageFailureAndSuccessfulAccountWork_WhenRefreshCannotFullyComplete(
        string failingStage,
        bool includeSuccessfulAccount,
        bool cancelled
    )
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77604, config =>
        {
            config.PlexAccountCount = includeSuccessfulAccount ? 2 : 1;
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 0;
        });
        var dbContext = IDbContext;
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        await dbContext.PlexAccounts.ExecuteUpdateAsync(
            x => x.SetProperty(a => a.IsValidated, false).SetProperty(a => a.ValidatedAt, (DateTime?)null),
            CancellationToken
        );
        var accounts = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var targetId = (cancelled && includeSuccessfulAccount ? accounts[1] : accounts[0]).Id;
        var successfulId = includeSuccessfulAccount ? accounts.Single(x => x.Id != targetId).Id : 0;
        accounts.Select(x => x.GetAuthToken).Distinct().Count().ShouldBe(accounts.Count);
        var before = await dbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexServerId)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.AuthToken,
            })
            .ToListAsync(CancellationToken);
        var failureResult = cancelled
            ? ResultExtensions.TaskIsCancelled("refresh-stage")
            : Result.Fail(new Error("Refresh stage failed").WithMetadata("Stage", failingStage));
        var failure = failureResult.Errors.Single();
        var committed = failingStage == "committed-server";
        foreach (var account in accounts)
        {
            var isTarget = account.Id == targetId;
            var report = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName);
            if (isTarget && committed)
                report.AddGranted(server.Id, server.Name);
            else
                report.AddUpdated(server.Id, server.Name);
            var validation = new ValidatePlexTokenCommandResult
            {
                SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                ClientId = account.ClientId,
                Username = account.Username,
                Email = account.Email,
                Title = account.Title,
                PlexId = account.PlexId,
                Uuid = account.Uuid,
                AuthenticationToken = account.GetAuthToken,
                IsValidated = true,
                ValidatedAt = DateTime.UtcNow,
                Is2Fa = account.Is2Fa,
            };
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == account.GetAuthToken),
                        It.Is<CancellationToken>(token => token.CanBeCanceled && !token.IsCancellationRequested)
                    )
                )
                .ReturnsAsync(
                    isTarget && failingStage == "validation"
                        ? failureResult.ToResult<ValidatePlexTokenCommandResult>()
                        : Result.Ok(validation)
                )
                .Verifiable(Times.Once());
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(It.Is<RefreshPlexServerAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
                )
                .ReturnsAsync(
                    isTarget && committed ? Result.Ok(report).WithError(failure)
                    : isTarget && failingStage == "server" ? failureResult.ToResult<RefreshPlexServerAccessRapport>()
                    : Result.Ok(report)
                )
                .Verifiable(isTarget && failingStage == "validation" ? Times.Never() : Times.Once());
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(It.Is<RefreshLibraryAccessCommand>(c => c.PlexAccountId == account.Id), CancellationToken)
                )
                .ReturnsAsync(
                    isTarget && failingStage == "library"
                        ? failureResult.ToResult<PlexLibraryAccessRefreshResponse>()
                        : Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] })
                )
                .Verifiable(isTarget && failingStage != "library" ? Times.Never() : Times.Once());
        }
        Mock.Mock<INotificationHubService>()
            .Setup(x =>
                x.SendRefreshNotificationAsync(
                    It.Is<List<RefreshDataType>>(types =>
                        types.SequenceEqual(
                            new[]
                            {
                                RefreshDataType.PlexAccount,
                                RefreshDataType.PlexServer,
                                RefreshDataType.PlexServerConnection,
                                RefreshDataType.PlexLibrary,
                            }
                        )
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(cancelled ? Times.Never() : Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(cancelled ? Times.Never() : Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.PlexAccessRefreshValidationFinished(
                    targetId,
                    TelemetryTrigger.Manual,
                    It.Is<ResultBase>(validation => validation.Errors.Count == 1 && validation.Errors[0] == failure)
                )
            )
            .Verifiable(failingStage == "validation" ? Times.Once() : Times.Never());

        var published = new List<(RefreshPlexServerAccessRapport Server, PlexLibraryAccessRefreshResponse Library)>();
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.IsAny<RefreshPlexServerAccessRapport>(),
                    It.IsAny<PlexLibraryAccessRefreshResponse>()
                )
            )
            .Callback<RefreshPlexServerAccessRapport, PlexLibraryAccessRefreshResponse>(
                (serverReport, library) => published.Add((serverReport, library))
            )
            .Verifiable(Times.Exactly((includeSuccessfulAccount ? 1 : 0) + (committed ? 1 : 0)));
        if (includeSuccessfulAccount)
            Mock.Mock<INotificationIntegration>()
                .Setup(x =>
                    x.TrackPlexLibraryAccessChangedAsync(
                        successfulId,
                        It.Is<PlexLibraryAccessRefreshResponse>(r =>
                            r.Reports.Count == 0 && r.OfflineServers.Count == 0
                        )
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());
        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand()
        );

        // Assert
        result.IsCancelled.ShouldBe(cancelled);
        if (!cancelled)
            result.IsFailed.ShouldBeTrue();
        if (cancelled && !includeSuccessfulAccount)
            result.ValueOrDefault.ShouldBeNull();
        else
        {
            var reports = result.ValueOrDefault.ShouldNotBeNull();
            if (includeSuccessfulAccount)
            {
                var success = accounts.Single(x => x.Id == successfulId);
                var report = reports.Single();
                (report.PlexAccountId, report.PlexAccountName).ShouldBe((success.Id, success.DisplayName));
                var row = report.Access.Single();
                (row.PlexServerId, row.PlexServerName, row.State).ShouldBe(
                    (server.Id, server.Name, PlexAccessState.Updated)
                );
                row.LibraryAccess.ShouldBeEmpty();
                row.LibraryRefreshFailed.ShouldBeFalse();
                row.IsServerOffline.ShouldBeFalse();
            }
            else
                reports.ShouldBeEmpty();
        }
        result.Errors.ShouldBe([failure]);
        var after = await dbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        after.Select(x => x.Id).ShouldBe(accounts.Select(x => x.Id));
        after.Single(x => x.Id == targetId).IsValidated.ShouldBe(failingStage != "validation");
        if (includeSuccessfulAccount)
        {
            after.Single(x => x.Id != targetId).IsValidated.ShouldBeTrue();
            after.Single(x => x.Id != targetId).ValidatedAt.ShouldNotBeNull();
        }
        (
            await dbContext
                .PlexAccountServers.OrderBy(x => x.PlexAccountId)
                .ThenBy(x => x.PlexServerId)
                .Select(x => new
                {
                    x.PlexAccountId,
                    x.PlexServerId,
                    x.AuthToken,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(before);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        if (committed)
        {
            var notification = published.Last();
            notification.Server.PlexAccountId.ShouldBe(targetId);
            notification
                .Server.Access.Select(x => (x.State, x.PlexServerId, x.PlexServerName))
                .ShouldBe([(PlexAccessState.Granted, server.Id, server.Name)]);
            notification.Library.Reports.ShouldBeEmpty();
            notification.Library.OfflineServers.ShouldBeEmpty();
        }
        published
            .Where(x => x.Server.PlexAccountId != targetId)
            .Select(x => x.Server.PlexAccountId)
            .ShouldBe(includeSuccessfulAccount ? [successfulId] : []);
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(TelemetryTrigger.Manual, false)]
    [Arguments(TelemetryTrigger.Scheduled, false)]
    [Arguments(TelemetryTrigger.Scheduled, true)]
    public async Task ShouldValidateAndRefreshServerAndLibraryAccess_WhenTokenIsValid(
        TelemetryTrigger trigger,
        bool tokenOnly
    )
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77601, config => config.PlexAccountCount = 1);
        if (tokenOnly)
            await IDbContext.PlexAccounts.ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Username, string.Empty)
                        .SetProperty(x => x.Password, string.Empty)
                        .SetProperty(x => x.AuthenticationToken, string.Empty)
                        .SetProperty(x => x.CustomAuthenticationToken, "custom-token"),
                CancellationToken
            );
        var plexAccount = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var expectedToken = tokenOnly ? "custom-token" : plexAccount.AuthenticationToken;
        var serverRapport = new RefreshPlexServerAccessRapport(plexAccount.Id, plexAccount.DisplayName);
        serverRapport.Access.Add(new RefreshPlexServerAccessRapportRow(PlexAccessState.Updated, 1, "Server"));
        Mock.SetupCommand(It.IsAny<ValidatePlexTokenCommand>)
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        SubscriptionStatus = PlexSubscriptionStatus.PlexPass,
                        ClientId = plexAccount.ClientId,
                        Username = plexAccount.Username,
                        Email = plexAccount.Email,
                        Title = plexAccount.Title,
                        PlexId = plexAccount.PlexId,
                        Uuid = plexAccount.Uuid,
                        AuthenticationToken = plexAccount.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = plexAccount.Is2Fa,
                    }
                )
            );
        Mock.SetupCommand(It.IsAny<RefreshPlexServerAccessCommand>).ReturnsAsync(Result.Ok(serverRapport));
        Mock.SetupCommand(It.IsAny<RefreshLibraryAccessCommand>)
            .ReturnsAsync(Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] }));
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexLibraryAccessChangedAsync(
                    plexAccount.Id,
                    It.Is<PlexLibraryAccessRefreshResponse>(r => r.Reports.Count == 0 && r.OfflineServers.Count == 0)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        RefreshPlexServerAccessRapport? publishedServer = null;
        PlexLibraryAccessRefreshResponse? publishedLibrary = null;
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.IsAny<RefreshPlexServerAccessRapport>(),
                    It.IsAny<PlexLibraryAccessRefreshResponse>()
                )
            )
            .Callback<RefreshPlexServerAccessRapport, PlexLibraryAccessRefreshResponse>(
                (server, library) =>
                {
                    publishedServer = server;
                    publishedLibrary = library;
                }
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(Trigger: trigger)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Count.ShouldBe(1);
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        saved.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
        (publishedServer!.PlexAccountId, publishedServer.PlexAccountName).ShouldBe(
            (plexAccount.Id, plexAccount.DisplayName)
        );
        publishedServer
            .Access.Select(x => (x.State, x.PlexServerId, x.PlexServerName))
            .ShouldBe([(PlexAccessState.Updated, 1, "Server")]);
        publishedLibrary!.Reports.ShouldBeEmpty();
        publishedLibrary.OfflineServers.ShouldBeEmpty();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>()
            .Verify(
                x =>
                    x.TrackPlexLibraryAccessChangedAsync(
                        plexAccount.Id,
                        It.Is<PlexLibraryAccessRefreshResponse>(r =>
                            r.Reports.Count == 0 && r.OfflineServers.Count == 0
                        )
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<ValidatePlexTokenCommand>(c => c.AuthenticationToken == expectedToken),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<RefreshPlexServerAccessCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<RefreshLibraryAccessCommand>(c =>
                            c.PlexAccountId == plexAccount.Id
                            && c.PlexRequestToken.HasValue == (trigger == TelemetryTrigger.Manual)
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldReportPartial_WhenSomeLibrariesAreOffline()
    {
        // Arrange
        SetAppBuildInfo(build =>
        {
            build.TelemetryHost = "https://telemetry.example.test";
            build.TelemetryProjectToken = "phc_test";
        });
        await SetupDatabase(77607, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
        });

        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var servers = await IDbContext.PlexServers.OrderBy(x => x.Id).Take(2).ToListAsync(CancellationToken);
        var serverRapport = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName);
        serverRapport.AddUpdated(servers[0].Id, servers[0].Name);
        serverRapport.AddUpdated(servers[1].Id, servers[1].Name);
        const string identity = "a4eb5051-3c16-4b94-81a9-470b34b376a9";
        var user = new Mock<IUserService>(MockBehavior.Strict);
        var client = new Mock<IPostHogClient>(MockBehavior.Strict);
        SetupDependencies(builder =>
        {
            builder.RegisterInstance(TimeProvider.System).As<TimeProvider>();
            builder
                .Register(_ => new ActivitySource(TelemetryProtocol.ActivitySourceName))
                .As<ActivitySource>()
                .SingleInstance();
            builder
                .Register(ctx => new Telemetry(
                    client.Object,
                    ctx.Resolve<IAppBuildInfo>(),
                    ctx.Resolve<IAppRuntimeInfo>(),
                    user.Object,
                    ctx.Resolve<ActivitySource>(),
                    new UserSettings()
                ))
                .As<ITelemetry>()
                .SingleInstance();
        });
        var telemetry = Mock.Container.Resolve<ITelemetry>();
        Dictionary<string, object>? capturedProperties = null;

        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(identity).Verifiable(Times.Once());
        client
            .Setup(x =>
                x.Capture(
                    identity,
                    TelemetryProtocol.ProfileEvent,
                    It.IsAny<Dictionary<string, object>>(),
                    null,
                    null,
                    null
                )
            )
            .Returns(true)
            .Verifiable(Times.Once());
        client
            .Setup(x =>
                x.Capture(
                    identity,
                    nameof(TelemetryEvent.PlexAccessRefreshFinished),
                    It.IsAny<Dictionary<string, object>>(),
                    null,
                    null,
                    null
                )
            )
            .Callback<string, string, Dictionary<string, object>?, GroupCollection?, object?, DateTimeOffset?>(
                (_, _, properties, _, _, _) => capturedProperties = properties
            )
            .Returns(true)
            .Verifiable(Times.Once());

        Mock.SetupCommand(() => It.IsAny<ValidatePlexTokenCommand>())
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                        ClientId = account.ClientId,
                        Username = account.Username,
                        Email = account.Email,
                        Title = account.Title,
                        PlexId = account.PlexId,
                        Uuid = account.Uuid,
                        AuthenticationToken = account.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = account.Is2Fa,
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => It.IsAny<RefreshPlexServerAccessCommand>())
            .ReturnsAsync(Result.Ok(serverRapport))
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => It.IsAny<RefreshLibraryAccessCommand>())
            .ReturnsAsync(
                Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [servers[1].Id] })
            )
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.Is<RefreshPlexServerAccessRapport>(r =>
                        r.PlexAccountId == account.Id && r.PlexAccountName == account.DisplayName
                    ),
                    It.Is<PlexLibraryAccessRefreshResponse>(r =>
                        r.OfflineServers.SequenceEqual(new[] { servers[1].Id }) && r.Reports.Count == 0
                    )
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexLibraryAccessChangedAsync(
                    account.Id,
                    It.Is<PlexLibraryAccessRefreshResponse>(r =>
                        r.OfflineServers.SequenceEqual(new[] { servers[1].Id }) && r.Reports.Count == 0
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        await telemetry.InitializeAsync();

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var report = result.Value.ShouldHaveSingleItem();
        report.PlexAccountId.ShouldBe(account.Id);
        report.PlexAccountName.ShouldBe(account.DisplayName);
        report
            .Access.Select(x => (x.PlexServerId, x.IsServerOffline))
            .OrderBy(x => x.PlexServerId)
            .ShouldBe([(servers[0].Id, false), (servers[1].Id, true)]);
        capturedProperties.ShouldNotBeNull();
        capturedProperties[TelemetryProperty.Outcome].ShouldBe(nameof(TelemetryOutcome.Partial));
        capturedProperties.ShouldNotContainKey(TelemetryProperty.AccountId);
        capturedProperties[TelemetryProperty.Trigger].ShouldBe(nameof(TelemetryTrigger.Manual));
        capturedProperties[TelemetryProperty.Accounts.AccessCount].ShouldBe(2);
        user.Verify();
        client.Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    public async Task ShouldReportLibraryRefreshFailureSeparatelyFromOffline_WhenRefreshHasMixedServerOutcomes()
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77608, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 3;
        });
        var account = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var servers = await IDbContext.PlexServers.OrderBy(x => x.Id).Take(3).ToListAsync(CancellationToken);
        servers.Count.ShouldBe(3);
        var serverRapport = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName);
        foreach (var server in servers)
            serverRapport.AddUpdated(server.Id, server.Name);
        Mock.SetupCommand(() => It.IsAny<ValidatePlexTokenCommand>())
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                        ClientId = account.ClientId,
                        Username = account.Username,
                        Email = account.Email,
                        Title = account.Title,
                        PlexId = account.PlexId,
                        Uuid = account.Uuid,
                        AuthenticationToken = account.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = account.Is2Fa,
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => It.IsAny<RefreshPlexServerAccessCommand>())
            .ReturnsAsync(Result.Ok(serverRapport))
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => It.IsAny<RefreshLibraryAccessCommand>())
            .ReturnsAsync(
                Result.Ok(
                    new PlexLibraryAccessRefreshResponse
                    {
                        Reports = [],
                        OfflineServers = [servers[0].Id],
                        FailedServers = [servers[1].Id],
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackPlexServerAccessChanged(serverRapport, It.IsAny<PlexLibraryAccessRefreshResponse>()));
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackPlexLibraryAccessChangedAsync(account.Id, It.IsAny<PlexLibraryAccessRefreshResponse>()))
            .Returns(Task.CompletedTask);
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var report = result.Value.ShouldHaveSingleItem();
        report
            .Access.Select(x => (x.PlexServerId, x.IsServerOffline, x.LibraryRefreshFailed))
            .OrderBy(x => x.PlexServerId)
            .ShouldBe([(servers[0].Id, true, false), (servers[1].Id, false, true), (servers[2].Id, false, false)]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldPreserveRevokedLibrarySync_WhenAnotherEnabledAccountRetainsAccess(
        bool libraryRefreshFails,
        bool rebuildFails
    )
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77603, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
        });

        var plexAccounts = await IDbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var plexAccount = plexAccounts[0];
        var otherAccount = plexAccounts[1];
        var plexServers = await IDbContext.PlexServers.OrderBy(x => x.Id).Take(2).ToListAsync(CancellationToken);
        var retainedServer = plexServers[0];
        var revokedServer = plexServers[1];
        var revokedLibrary = await IDbContext
            .PlexLibraries.IgnoreQueryFilters()
            .FirstAsync(x => x.PlexServerId == revokedServer.Id, CancellationToken);
        var retainedAccessBefore = await IDbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == otherAccount.Id && x.PlexLibraryId == revokedLibrary.Id)
            .Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(CancellationToken);
        retainedAccessBefore.ShouldBe([
            new
            {
                PlexAccountId = otherAccount.Id,
                PlexServerId = revokedServer.Id,
                PlexLibraryId = revokedLibrary.Id,
            },
        ]);

        using var db = IDbContext;
        var lostGrant = db.PlexAccountServers.Where(x =>
            x.PlexAccountId == plexAccount.Id && x.PlexServerId == revokedServer.Id
        );
        (await lostGrant.CountAsync(CancellationToken)).ShouldBe(1);
        (
            await db.PlexAccountLibraries.CountAsync(x => x.PlexLibraryId == revokedLibrary.Id, CancellationToken)
        ).ShouldBe(2);
        var serverRapport = new RefreshPlexServerAccessRapport(plexAccount.Id, plexAccount.DisplayName);
        serverRapport.ObservedServerIdentifiers = new HashSet<string> { retainedServer.MachineIdentifier };
        serverRapport.AddUpdated(retainedServer.Id, retainedServer.Name);
        serverRapport.AddRevoked(revokedServer.Id, revokedServer.Name);

        Mock.SetupCommand<Result<ValidatePlexTokenCommandResult>>(x => x is ValidatePlexTokenCommand)
            .ReturnsAsync(
                Result.Ok(
                    new ValidatePlexTokenCommandResult
                    {
                        SubscriptionStatus = PlexSubscriptionStatus.Unknown,
                        ClientId = plexAccount.ClientId,
                        Username = plexAccount.Username,
                        Email = plexAccount.Email,
                        Title = plexAccount.Title,
                        PlexId = plexAccount.PlexId,
                        Uuid = plexAccount.Uuid,
                        AuthenticationToken = plexAccount.GetAuthToken,
                        IsValidated = true,
                        ValidatedAt = DateTime.UtcNow,
                        Is2Fa = plexAccount.Is2Fa,
                    }
                )
            );
        var serverResult = Result.Ok(serverRapport);
        if (rebuildFails)
            serverResult.WithError("Rebuild failed");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<RefreshPlexServerAccessCommand>(c => c.PlexAccountId == plexAccount.Id), CancellationToken)
            )
            .Returns(async () =>
            {
                (await lostGrant.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
                return serverResult;
            })
            .Verifiable(Times.Once());
        Mock.SetupCommand<Result<PlexLibraryAccessRefreshResponse>>(x => x is RefreshLibraryAccessCommand)
            .ReturnsAsync(
                libraryRefreshFails
                    ? ResultExtensions
                        .Create504GatewayTimeoutResult("Library refresh timed out")
                        .ToResult<PlexLibraryAccessRefreshResponse>()
                    : Result.Ok(new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] })
            )
            .Verifiable(rebuildFails ? Times.Never() : Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask);
        var commandExecutor = Mock.Mock<ICommandExecutor>();
        commandExecutor
            .Setup(x =>
                x.Send(
                    It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == revokedLibrary.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexLibraryAccessChangedAsync(
                    plexAccount.Id,
                    It.Is<PlexLibraryAccessRefreshResponse>(r =>
                        r.Reports.Count == 1
                        && r.Reports[0].PlexServerId == revokedServer.Id
                        && r.Reports[0]
                            .GetRevoked.Select(row => row.PlexLibraryId)
                            .SequenceEqual(new[] { revokedLibrary.Id })
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.Is<RefreshPlexServerAccessRapport>(r =>
                        r.PlexAccountId == plexAccount.Id
                        && r.PlexAccountName == plexAccount.DisplayName
                        && r.Access.Any(a => a.PlexServerId == revokedServer.Id && a.State == PlexAccessState.Revoked)
                    ),
                    It.Is<PlexLibraryAccessRefreshResponse>(r =>
                        r.Reports.Count == 1
                        && r.Reports[0]
                            .GetRevoked.Select(row => row.PlexLibraryId)
                            .SequenceEqual(new[] { revokedLibrary.Id })
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(plexAccount.Id)
        );

        // Assert
        var failed = libraryRefreshFails || rebuildFails;
        result.IsSuccess.ShouldBe(!failed);
        result.Errors.Count.ShouldBe(failed ? 1 : 0);
        if (rebuildFails)
        {
            result.Errors.Single().ShouldBeSameAs(serverResult.Errors.Single());
            Mock.Mock<ITelemetry>()
                .Verify(
                    x => x.PlexAccessRefreshFinished(plexAccount.Id, TelemetryTrigger.Manual, serverResult, null),
                    Times.Once()
                );
        }
        if (libraryRefreshFails)
            result.Has504GatewayTimeoutError().ShouldBeTrue();
        (await lostGrant.CountAsync(CancellationToken)).ShouldBe(0);
        var accessAfter = await IDbContext
            .PlexAccountLibraries.Where(x => x.PlexLibraryId == revokedLibrary.Id)
            .OrderBy(x => x.PlexAccountId)
            .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        accessAfter.ShouldBe([new { PlexAccountId = otherAccount.Id, PlexLibraryId = revokedLibrary.Id }]);
        var transitions = await IDbContext
            .PlexLibraryAccessHistoryEvents.Where(x => x.State == PlexAccessState.Revoked)
            .Select(x => new { x.PlexAccountId, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        transitions.ShouldBe([new { PlexAccountId = plexAccount.Id, PlexLibraryId = (int?)revokedLibrary.Id }]);
        if (!failed)
            result
                .Value.Single()
                .Access.Single(x => x.PlexServerId == revokedServer.Id)
                .State.ShouldBe(PlexAccessState.Revoked);
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        commandExecutor.Verify();
        commandExecutor.Verify(
            x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), It.IsAny<CancellationToken>()),
            Times.Never()
        );
    }

    [Test]
    public async Task ShouldKeepLibraryGrant_WhenServerAccessWasRestoredBeforeCleanup()
    {
        // Arrange
        await SetupDatabase(77609, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var link = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        (link.PlexAccountId, link.PlexServerId).ShouldBe((account.Id, server.Id));
        var stale = new RefreshPlexServerAccessRapport(account.Id, account.DisplayName)
        {
            ObservedServerIdentifiers = new HashSet<string>(),
        };
        stale.AddRevoked(server.Id, server.Name);
        (
            await db.PlexAccountServers.ExecuteUpdateAsync(
                s => s.SetProperty(x => x.AuthToken, "restored"),
                CancellationToken
            )
        ).ShouldBe(1);

        // Act
        var result = await RevokeServerLibraryLinks.ExecuteAsync(
            Mock.Container.Resolve<IReaparrDbContextFactory>(),
            stale,
            [server.Id],
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldBeEmpty();
        var access = await db.PlexAccountLibraries.SingleAsync(CancellationToken);
        (access.PlexAccountId, access.PlexServerId, access.PlexLibraryId).ShouldBe(
            (account.Id, server.Id, link.PlexLibraryId)
        );
        (await db.PlexAccountServers.SingleAsync(CancellationToken)).AuthToken.ShouldBe("restored");
        (await db.PlexLibraryAccessHistoryEvents.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRetainSyncErrorsAfterRevocation_WhenAnotherCancellationFailsOrIsCancelled(bool cancelled)
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77613, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 3;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        account.IsValidated.ShouldBeTrue();
        var server = await db.PlexServers.SingleAsync(CancellationToken);
        var grant = await db.PlexAccountServers.SingleAsync(CancellationToken);
        (grant.PlexAccountId, grant.PlexServerId).ShouldBe((account.Id, server.Id));
        var ids = await db.PlexLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        ids.Count.ShouldBe(3);
        var links = await db.PlexAccountLibraries.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        links
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(ids.Select(id => (account.Id, server.Id, id)));
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new ValidatePlexTokenCommand(account.GetAuthToken), CancellationToken))
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());
        var first = Result.Fail("Scheduler could not interrupt the first job");
        var second = cancelled ? ResultExtensions.TaskIsCancelled("Cancel sync") : Result.Fail("Second job timed out");
        var attempted = new List<int>();
        executor
            .Setup(x => x.Send(It.IsAny<CancelLibrarySyncJobCommand>(), CancellationToken))
            .ReturnsAsync(
                (ICommand<Result> request, CancellationToken _) =>
                {
                    attempted.Add(((CancelLibrarySyncJobCommand)request).PlexLibraryId);
                    return attempted.Count switch
                    {
                        1 => first,
                        2 => second,
                        _ => Result.Ok(),
                    };
                }
            )
            .Verifiable(Times.Exactly(cancelled ? 2 : 3));
        executor
            .Setup(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken))
            .ReturnsAsync(Result.Ok())
            .Verifiable(cancelled ? Times.Never() : Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(cancelled ? Times.Never() : Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    new PlexAccountInvalidatedNotification(account.Id, account.DisplayName),
                    Mode.WaitForAll,
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.Is<RefreshPlexServerAccessRapport>(r =>
                        r.PlexAccountId == account.Id
                        && r.Access.Count == 1
                        && r.Access[0].PlexServerId == server.Id
                        && r.Access[0].State == PlexAccessState.Revoked
                    ),
                    It.Is<PlexLibraryAccessRefreshResponse>(r =>
                        r.Reports.SelectMany(l => l.GetRevoked)
                            .Select(row => row.PlexLibraryId)
                            .Order()
                            .SequenceEqual(ids)
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand(account.Id, TelemetryTrigger.Scheduled)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldBe([first.Errors.Single(), second.Errors.Single()]);
        if (cancelled)
        {
            result.ValueOrDefault.ShouldBeNull();
            attempted.Distinct().Count().ShouldBe(2);
            attempted.Except(ids).ShouldBeEmpty();
        }
        else
        {
            result.ValueOrDefault.ShouldNotBeNull().ShouldBeEmpty();
            attempted.Order().ShouldBe(ids);
        }
        using var after = IDbContext;
        (await after.PlexAccounts.SingleAsync(CancellationToken)).IsValidated.ShouldBeFalse();
        (await after.PlexAccountServers.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.PlexAccountLibraries.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.PlexLibraryAccessHistoryEvents.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.PlexLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken)).ShouldBe(ids);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccessRefreshFinished(
                        account.Id,
                        TelemetryTrigger.Scheduled,
                        It.Is<Result<PlexLibraryAccessRefreshResponse>>(r => r.Errors.SequenceEqual(result.Errors)),
                        null
                    ),
                Times.Once()
            );
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<INotificationHubService>().Verify();
    }

    [Test]
    [Arguments(true, false, false)]
    [Arguments(false, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    public async Task ShouldRevokeLibraryAndCancelSync_WhenTokenIsUnauthorized(
        bool previouslyValidated,
        bool disabled,
        bool orphaned
    )
    {
        // Arrange
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());
        await SetupDatabase(77602, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var plexAccount = await dbContext.PlexAccounts.AsTracking().SingleAsync(CancellationToken);
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var beforeAccess = await dbContext
            .PlexAccountLibraries.Select(x => new
            {
                x.PlexAccountId,
                x.PlexServerId,
                x.PlexLibraryId,
            })
            .ToListAsync(CancellationToken);
        beforeAccess.ShouldBe([
            new
            {
                PlexAccountId = plexAccount.Id,
                PlexServerId = library.PlexServerId,
                PlexLibraryId = library.Id,
            },
        ]);
        plexAccount.IsValidated = previouslyValidated;
        plexAccount.SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass;
        plexAccount.ValidatedAt = previouslyValidated ? DateTime.UtcNow : null;
        await dbContext.SaveChangesAsync(CancellationToken);
        var server = await dbContext.PlexServers.SingleAsync(CancellationToken);
        server.Id.ShouldBe(library.PlexServerId);
        if (disabled)
            (
                await dbContext.PlexServers.ExecuteUpdateAsync(
                    p => p.SetProperty(x => x.IsEnabled, false),
                    CancellationToken
                )
            ).ShouldBe(1);
        if (orphaned)
            (await dbContext.PlexAccountServers.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);

        var commandExecutor = Mock.Mock<ICommandExecutor>();
        commandExecutor
            .Setup(x =>
                x.Send(
                    It.Is<CancelLibrarySyncJobCommand>(command => command.PlexLibraryId == library.Id),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ValidatePlexTokenCommand>(command => command.AuthenticationToken == plexAccount.GetAuthToken),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<ValidatePlexTokenCommandResult>("Unauthorized").AddPlex401UnauthorizedError())
            .Verifiable(Times.Once());
        Mock.Mock<INotificationHubService>()
            .Setup(x => x.SendRefreshNotificationAsync(It.IsAny<List<RefreshDataType>>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand())
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<PlexAccountInvalidatedNotification>(e =>
                        e.PlexAccountId == plexAccount.Id && e.PlexAccountDisplayName == plexAccount.DisplayName
                    ),
                    Mode.WaitForAll,
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback<IEvent, Mode, CancellationToken>(
                (_, _, _) =>
                {
                    IDbContext
                        .PlexAccounts.AsNoTracking()
                        .Single(x => x.Id == plexAccount.Id)
                        .IsValidated.ShouldBeFalse();
                    IDbContext.PlexAccountServers.Any(x => x.PlexAccountId == plexAccount.Id).ShouldBeFalse();
                    IDbContext.PlexAccountLibraries.Any(x => x.PlexAccountId == plexAccount.Id).ShouldBeFalse();
                }
            )
            .Returns(Task.CompletedTask)
            .Verifiable(previouslyValidated ? Times.Once() : Times.Never());

        RefreshPlexServerAccessRapport? publishedServer = null;
        PlexLibraryAccessRefreshResponse? publishedLibrary = null;
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexServerAccessChanged(
                    It.Is<RefreshPlexServerAccessRapport>(report =>
                        report.PlexAccountId == plexAccount.Id
                        && report.Access.Count == 1
                        && report.Access[0].State == PlexAccessState.Revoked
                    ),
                    It.IsAny<PlexLibraryAccessRefreshResponse>()
                )
            )
            .Callback<RefreshPlexServerAccessRapport, PlexLibraryAccessRefreshResponse>(
                (serverReportPayload, libraryReport) =>
                {
                    publishedServer = serverReportPayload;
                    publishedLibrary = libraryReport;
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x =>
                x.TrackPlexLibraryAccessChangedAsync(plexAccount.Id, It.IsAny<PlexLibraryAccessRefreshResponse>())
            )
            .Verifiable(Times.Never());
        // Act
        var result = await TestHandlerExecuteAsync<List<RefreshPlexAccountAccessRapportDTO>>(
            new RefreshPlexAccountAccessCommand()
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        IDbContext.ClearChangeTracker();
        var updatedAccount = await IDbContext.PlexAccounts.AsNoTracking().SingleAsync(CancellationToken);
        updatedAccount.IsValidated.ShouldBeFalse();
        updatedAccount.ValidatedAt.ShouldBeNull();
        updatedAccount.IsEnabled.ShouldBeTrue();
        updatedAccount.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.Unknown);
        (
            await IDbContext
                .PlexAccountLibraries.Select(x => new
                {
                    x.PlexAccountId,
                    x.PlexServerId,
                    x.PlexLibraryId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBeEmpty();
        (await dbContext.PlexLibraryAccessHistoryEvents.CountAsync(CancellationToken)).ShouldBe(0);
        (await dbContext.PlexServers.IgnoreQueryFilters().SingleAsync(CancellationToken)).IsEnabled.ShouldBe(!disabled);
        (await dbContext.PlexLibraries.IgnoreQueryFilters().SingleAsync(CancellationToken)).Id.ShouldBe(library.Id);
        var accountReport = result.Value.Single();
        (accountReport.PlexAccountId, accountReport.PlexAccountName).ShouldBe(
            (plexAccount.Id, plexAccount.DisplayName)
        );
        var serverReport = accountReport.Access.Single();
        (
            serverReport.PlexServerId,
            serverReport.PlexServerName,
            serverReport.State,
            serverReport.IsServerOffline
        ).ShouldBe((library.PlexServerId, server.Name, PlexAccessState.Revoked, false));
        var libraryReport = serverReport.LibraryAccess.Single();
        (
            libraryReport.PlexLibraryId,
            libraryReport.PlexServerId,
            libraryReport.PlexLibraryName,
            libraryReport.State
        ).ShouldBe((library.Id, library.PlexServerId, library.Name, PlexAccessState.Revoked));
        Mock.Mock<INotificationHubService>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>()
            .Verify(
                x =>
                    x.PublishAsync(
                        It.IsAny<PlexAccountInvalidatedNotification>(),
                        Mode.WaitForAll,
                        It.IsAny<CancellationToken>()
                    ),
                previouslyValidated ? Times.Once() : Times.Never()
            );
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>()
            .Verify(
                x =>
                    x.TrackPlexServerAccessChanged(
                        It.IsAny<RefreshPlexServerAccessRapport>(),
                        It.IsAny<PlexLibraryAccessRefreshResponse>()
                    ),
                Times.Once()
            );
        (
            await IDbContext.PlexAccountServers.AnyAsync(x => x.PlexAccountId == plexAccount.Id, CancellationToken)
        ).ShouldBeFalse();
        var publishedReport = result.Value.Single();
        (publishedReport.PlexAccountId, publishedReport.PlexAccountName).ShouldBe(
            (plexAccount.Id, plexAccount.DisplayName)
        );
        (publishedServer!.PlexAccountId, publishedServer.PlexAccountName).ShouldBe(
            (plexAccount.Id, plexAccount.DisplayName)
        );
        publishedServer.Access.Single().State.ShouldBe(PlexAccessState.Revoked);
        publishedLibrary!
            .Reports.SelectMany(x => x.Data)
            .Select(x => (x.PlexServerId, x.PlexLibraryId, x.PlexLibraryName, x.State))
            .ShouldBe([(library.PlexServerId, library.Id, library.Name, PlexAccessState.Revoked)]);
        publishedLibrary.OfflineServers.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<RefreshPlexServerAccessCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<RefreshLibraryAccessCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
