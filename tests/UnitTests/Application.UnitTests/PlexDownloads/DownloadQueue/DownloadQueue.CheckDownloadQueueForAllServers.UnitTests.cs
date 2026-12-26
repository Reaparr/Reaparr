using System.Collections.Concurrent;

namespace Reaparr.Application.UnitTests;

public class DownloadQueueCheckDownloadQueueForAllServersUnitTests : BaseUnitTest<DownloadQueue>
{
    public DownloadQueueCheckDownloadQueueForAllServersUnitTests() =>
        SetupDependencies(builder => builder.RegisterInstance(TimeProvider.System).As<TimeProvider>());

    [Test]
    public async Task ShouldKickQueueForConfiguredPlexServers_WhenCheckingAllServers()
    {
        // Arrange
        await SetupDatabase(58121, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        using var db = IDbContext;
        var roots = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        for (var i = 0; i < roots.Count; i++)
            new[] { roots[i] }.SetRelationshipIds(libraries[i].PlexServerId, libraries[i].Id);
        await db.SaveChangesAsync(CancellationToken);
        var expected = roots.Select(x => x.Children.Single().ToKey()).ToArray();
        expected.Select(x => x.PlexServerId).Distinct().Count().ShouldBe(2);
        using var shutdown = new CancellationTokenSource();
        var workerToken = shutdown.Token;
        var started = new ConcurrentQueue<DownloadTaskKey>();
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        foreach (var key in expected)
            scheduler
                .Setup(x => x.GetCurrentlyDownloadingKeysByServer(key.PlexServerId))
                .ReturnsAsync([])
                .Verifiable(Times.Once());
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), workerToken))
            .Returns(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    started.Enqueue(key);
                    if (started.Count == 2)
                        bothStarted.TrySetResult();
                    return Task.FromResult(Result.Ok());
                }
            )
            .Verifiable(Times.Exactly(2));
        var queue = Sut;
        var setup = queue.Setup(workerToken);
        setup.IsSuccess.ShouldBeTrue();
        setup.Errors.ShouldBeEmpty();

        // Act
        try
        {
            var result = await queue.CheckDownloadQueueForAllServers(CancellationToken);
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await shutdown.CancelAsync();
            await queue.WaitForShutdownAsync(CancellationToken);
        }

        // Assert
        started.OrderBy(x => x.PlexServerId).ShouldBe(expected);
        scheduler.Verify();
        scheduler.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldLeaveQueueEmpty_WhenNoServersAreConfigured()
    {
        await SetupDatabase(58133, config => config.PlexServerCount = 0);
        using var db = IDbContext;
        (await db.PlexServers.AnyAsync(CancellationToken)).ShouldBeFalse();
        var queue = Sut;

        var result = await queue.CheckDownloadQueueForAllServers(CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        queue.IsBusy.ShouldBeFalse();
        Mock.Mock<IDownloadTaskScheduler>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldContinueCheckingQueuedServers_WhenOneQueueCheckThrows()
    {
        // Arrange
        await SetupDatabase(58122, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 2;
            config.MovieDownloadTasksCount = 2;
        });
        var dbContext = IDbContext;
        var downloadTasks = await dbContext.GetAllDownloadTasksByServerAsync(
            asTracking: true,
            cancellationToken: CancellationToken
        );
        downloadTasks.SetDownloadStatus(DownloadStatus.Queued);
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedKeys = downloadTasks.SelectMany(x => x.Children).Select(x => x.ToKey()).ToArray();
        expectedKeys.Length.ShouldBe(2);

        using var workerCancellation = new CancellationTokenSource();
        var workerToken = workerCancellation.Token;
        var firstAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var schedulerCalls = 0;
        var startedKeys = new ConcurrentQueue<DownloadTaskKey>();
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), workerToken))
            .Returns(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    startedKeys.Enqueue(key);
                    if (Interlocked.Increment(ref schedulerCalls) == 1)
                    {
                        firstAttempt.SetResult();
                        return Task.FromException<Result>(new InvalidOperationException("first queue check failed"));
                    }

                    secondAttempt.SetResult();
                    return Task.FromResult(Result.Ok());
                }
            )
            .Verifiable(Times.Exactly(2));
        Mock.Mock<IDownloadTaskScheduler>()
            .Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>()))
            .ReturnsAsync([]);

        var queue = Sut;
        var setupResult = queue.Setup(workerToken);
        setupResult.IsSuccess.ShouldBeTrue();
        setupResult.Errors.Count.ShouldBe(0);

        // Act
        Result enqueueResult;
        try
        {
            enqueueResult = await queue.CheckDownloadQueue(
                [downloadTasks[0].PlexServerId, downloadTasks[0].PlexServerId],
                CancellationToken.None
            );
            await firstAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            await secondAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await workerCancellation.CancelAsync();
            await queue.WaitForShutdownAsync(CancellationToken);
        }

        // Assert
        enqueueResult.IsSuccess.ShouldBeTrue();
        enqueueResult.Errors.Count.ShouldBe(0);
        schedulerCalls.ShouldBe(2);
        startedKeys.ToArray().ShouldBe([expectedKeys[0], expectedKeys[0]]);
        Mock.Mock<IDownloadTaskScheduler>().Verify();
    }

    [Test]
    public async Task ShouldServeNextServerAndAcceptRequeue_WhenFirstScheduleIsCancelled()
    {
        // Arrange
        await SetupDatabase(58132, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 2;
        });
        var db = IDbContext;
        var roots = await db
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var other = await db.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.Movie && x.PlexServerId != roots[0].PlexServerId,
            CancellationToken
        );
        new List<DownloadTaskMovie> { roots[1] }.SetRelationshipIds(other.PlexServerId, other.Id);
        await db.SaveChangesAsync(CancellationToken);
        var first = roots[0].Children.Single().ToKey();
        var second = roots[1].Children.Single().ToKey();
        first.PlexServerId.ShouldNotBe(second.PlexServerId);
        using var shutdown = new CancellationTokenSource();
        var workerToken = shutdown.Token;
        var attempts = new ConcurrentQueue<DownloadTaskKey>();
        var retried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = Mock.Mock<IDownloadTaskScheduler>();
        scheduler.Setup(x => x.GetCurrentlyDownloadingKeysByServer(It.IsAny<int>())).ReturnsAsync([]);
        scheduler
            .Setup(x => x.StartDownloadTaskJob(It.IsAny<DownloadTaskKey>(), workerToken))
            .Returns(
                (DownloadTaskKey key, CancellationToken _) =>
                {
                    attempts.Enqueue(key);
                    if (attempts.Count == 1)
                        return Task.FromResult(
                            ResultExtensions.TaskIsCancelled(nameof(IDownloadTaskScheduler.StartDownloadTaskJob))
                        );
                    if (attempts.Count == 3)
                        retried.TrySetResult();
                    return Task.FromResult(Result.Ok());
                }
            )
            .Verifiable(Times.Exactly(3));
        var queue = Sut;
        var setup = queue.Setup(workerToken);
        setup.IsSuccess.ShouldBeTrue();
        setup.Errors.ShouldBeEmpty();

        // Act
        try
        {
            var queued = await queue.CheckDownloadQueue(
                [first.PlexServerId, second.PlexServerId, first.PlexServerId],
                CancellationToken
            );
            queued.IsSuccess.ShouldBeTrue();
            queued.Errors.ShouldBeEmpty();
            await retried.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            await shutdown.CancelAsync();
            await queue.WaitForShutdownAsync(CancellationToken);
        }

        // Assert
        attempts.ToArray().ShouldBe([first, second, first]);
        scheduler.Verify();
    }
}
