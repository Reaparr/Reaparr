namespace Reaparr.Application;

public sealed class DownloadJobListener : IJobListener
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IEventPublisher _eventPublisher;
    private readonly IMoveDownloadFileQueue _moveDownloadFileQueue;

    public DownloadJobListener(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IEventPublisher eventPublisher,
        IMoveDownloadFileQueue moveDownloadFileQueue
    )
    {
        _log = log.ForContext<DownloadJobListener>();
        _dbContextFactory = dbContextFactory;
        _eventPublisher = eventPublisher;
        _moveDownloadFileQueue = moveDownloadFileQueue;
    }

    public string Name => nameof(DownloadJobListener);

    public ValueTask JobExecutionVetoed(IJobExecutionContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public async ValueTask JobWasExecuted(
        IJobExecutionContext context,
        JobExecutionException? jobException,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var payload = context.MergedJobDataMap.GetPayload<DownloadJobPayload>()?.DownloadTaskKey;
            if (payload is null)
            {
                _log.Here().Error("Download job {JobKey} has no valid payload", context.JobDetail.Key);
                return;
            }

            var outcome = BackgroundJobTerminalOutcome.From(context, jobException);
            if (outcome.Status == JobStatus.Completed)
            {
                var moveQueueResult = await Result.Try(async Task<Result> () =>
                {
                    using var dbContext = await _dbContextFactory.CreateAsync();
                    var status = await dbContext.GetDownloadTaskStatusAsync(payload, cancellationToken);
                    if (status != DownloadStatus.DownloadFinished)
                        return Result.Ok();

                    _log.Here()
                        .Debug("DownloadTask with id {DownloadTaskId} finished; checking the move queue", payload.Id);
                    return await _moveDownloadFileQueue.CheckMoveDownloadFileJobQueue(cancellationToken);
                });
                moveQueueResult.LogIfFailed();
            }

            cancellationToken.ThrowIfCancellationRequested();
            _log.Here()
                .Debug(
                    "DownloadTask with id {DownloadTaskId} ended with job outcome {JobStatus}; checking the download queue",
                    payload.Id,
                    outcome.Status
                );
            await _eventPublisher.PublishAsync(new CheckDownloadQueueEvent(payload.PlexServerId), cancellationToken);
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _log.Here().Error(exception, "Download completion listener failed for {JobKey}", context.JobDetail.Key);
        }
    }
}
