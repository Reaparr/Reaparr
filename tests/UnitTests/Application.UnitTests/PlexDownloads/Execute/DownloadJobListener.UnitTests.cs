using Quartz;

namespace Reaparr.Application.UnitTests;

public class DownloadJobListenerUnitTests : BaseUnitTest<DownloadJobListener>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCheckDownloadQueue_WhenDownloadFinishesEvenIfMoveCheckThrows(bool moveCheckThrows)
    {
        // Arrange
        await SetupDatabase(39397, config => config.MovieDownloadTasksCount = 1);
        var downloadTask = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        await IDbContext.SetDownloadStatus(downloadTask.ToKey(), DownloadStatus.DownloadFinished);
        (await IDbContext.GetDownloadStatusAsync(downloadTask.ToKey())).ShouldBe(DownloadStatus.DownloadFinished);

        var jobDetail = new Mock<IJobDetail>();
        jobDetail.SetupGet(x => x.Key).Returns(DownloadJob.GetJobKey(downloadTask.Id));
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail).Returns(jobDetail.Object);
        context.SetupGet(x => x.MergedJobDataMap).Returns(new DownloadJobPayload(downloadTask.ToKey()).ToJobDataMap());

        var moveCheck = Mock.Mock<IMoveDownloadFileQueue>()
            .Setup(x => x.CheckMoveDownloadFileJobQueue(CancellationToken));
        if (moveCheckThrows)
            moveCheck.ThrowsAsync(new InvalidOperationException("Move queue unavailable")).Verifiable(Times.Once());
        else
            moveCheck.ReturnsAsync(Result.Ok()).Verifiable(Times.Once());
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(eventData =>
                        eventData.PlexServerIds.SequenceEqual(new[] { downloadTask.PlexServerId })
                    ),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.JobWasExecuted(context.Object, null, CancellationToken);

        // Assert
        Mock.Mock<IMoveDownloadFileQueue>().Verify();
        Mock.Mock<IMoveDownloadFileQueue>().VerifyNoOtherCalls();
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        (await IDbContext.GetDownloadStatusAsync(downloadTask.ToKey())).ShouldBe(DownloadStatus.DownloadFinished);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldOnlyStopQueueContinuationForListenerCancellation_WhenMoveCheckIsCancelled(
        bool cancelListener
    )
    {
        // Arrange
        await SetupDatabase(39399, config => config.MovieDownloadTasksCount = 1);
        var key = (await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken)).ToKey();
        await IDbContext.SetDownloadStatus(key, DownloadStatus.DownloadFinished);
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.DownloadFinished);
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail.Key).Returns(DownloadJob.GetJobKey(key.Id));
        context.SetupGet(x => x.MergedJobDataMap).Returns(new DownloadJobPayload(key).ToJobDataMap());
        context.SetupGet(x => x.Result).Returns(new BackgroundJobResult(JobStatus.Completed));
        using var listener = new CancellationTokenSource();
        var token = listener.Token;
        var moves = Mock.Mock<IMoveDownloadFileQueue>();
        var check = moves.Setup(x => x.CheckMoveDownloadFileJobQueue(token));
        if (cancelListener)
            check.Callback(listener.Cancel);
        check.ReturnsAsync(ResultExtensions.TaskIsCancelled("Move check")).Verifiable(Times.Once());
        var publisher = Mock.Mock<IEventPublisher>();
        if (!cancelListener)
            publisher
                .Setup(x =>
                    x.PublishAsync(
                        It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                        token
                    )
                )
                .Returns(Task.CompletedTask)
                .Verifiable(Times.Once());

        // Act
        if (cancelListener)
        {
            var exception = await Should.ThrowAsync<OperationCanceledException>(() =>
                Sut.JobWasExecuted(context.Object, null, token).AsTask()
            );
            exception.CancellationToken.ShouldBe(token);
        }
        else
            await Sut.JobWasExecuted(context.Object, null, token);

        // Assert
        moves.Verify();
        moves.VerifyNoOtherCalls();
        publisher.Verify();
        publisher.VerifyNoOtherCalls();
        (await IDbContext.GetDownloadStatusAsync(key)).ShouldBe(DownloadStatus.DownloadFinished);
    }

    [Test]
    [Arguments(DownloadStatus.DownloadFinished, JobStatus.Failed, false)]
    [Arguments(DownloadStatus.ServerUnreachable, JobStatus.Failed, false)]
    [Arguments(DownloadStatus.DownloadFinished, JobStatus.Cancelled, false)]
    [Arguments(DownloadStatus.DownloadFinished, JobStatus.Failed, true)]
    [Arguments(DownloadStatus.DownloadFinished, JobStatus.Cancelled, true)]
    [Arguments(DownloadStatus.Paused, JobStatus.Completed, false)]
    [Arguments(DownloadStatus.StorageError, JobStatus.Completed, false)]
    [Arguments(DownloadStatus.DownloadClientError, JobStatus.Completed, false)]
    [Arguments(DownloadStatus.Completed, JobStatus.Completed, false)]
    public async Task ShouldOnlyAdvanceDownloadQueue_WhenJobOrPersistedFileIsNotReadyToMove(
        DownloadStatus status,
        JobStatus outcome,
        bool unhandled
    )
    {
        // Arrange
        await SetupDatabase(39398, config => config.MovieDownloadTasksCount = 1);
        var task = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = task.ToKey();
        await IDbContext.SetDownloadStatus(key, status);
        (await IDbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(status);
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.JobDetail.Key).Returns(DownloadJob.GetJobKey(task.Id));
        context.SetupGet(x => x.MergedJobDataMap).Returns(new DownloadJobPayload(key).ToJobDataMap());
        JobExecutionException? exception = null;
        if (unhandled)
            exception = new JobExecutionException(
                outcome == JobStatus.Cancelled ? new OperationCanceledException() : new InvalidOperationException()
            );
        else
            context.SetupGet(x => x.Result).Returns(new BackgroundJobResult(outcome));
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<CheckDownloadQueueEvent>(e => e.PlexServerIds.SequenceEqual(new[] { key.PlexServerId })),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        await Sut.JobWasExecuted(context.Object, exception, CancellationToken);

        // Assert
        Mock.Mock<IMoveDownloadFileQueue>()
            .Verify(x => x.CheckMoveDownloadFileJobQueue(It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<IEventPublisher>().Verify();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        (await IDbContext.GetDownloadTaskStatusAsync(key, CancellationToken)).ShouldBe(status);
    }
}
