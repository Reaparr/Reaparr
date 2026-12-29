namespace Reaparr.Application;

public class SendNotificationResultHandler : IEventHandler<SendNotificationResult>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly INotificationHubService _notificationHubService;

    public SendNotificationResultHandler(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        INotificationHubService notificationHubService
    )
    {
        _log = log.ForContext<SendNotificationResultHandler>();
        _dbContextFactory = dbContextFactory;
        _notificationHubService = notificationHubService;
    }

    public async Task HandleAsync(SendNotificationResult notification, CancellationToken cancellationToken)
    {
        if (notification.DownloadTask is { } task)
        {
            await HandleDownloadAsync(task, notification, cancellationToken);
            return;
        }

        if (notification.Result.HasError<Error>())
        {
            // Create a new DbContext for this operation to avoid threading issues
            using var dbContext = await _dbContextFactory.CreateAsync();
            var createdNotifications = new List<Notification>();
            foreach (var error in notification.Result.Errors.DistinctBy(x => x.Message))
            {
                var createdNotification = new Notification(error);
                await dbContext.Notifications.AddAsync(createdNotification, cancellationToken);
                createdNotifications.Add(createdNotification);
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            foreach (var createdNotification in createdNotifications)
            {
                await _notificationHubService.SendNotificationAsync(createdNotification);
            }
        }
        else
            _log.Here().Warning("No errors to send as notifications from Result: {ResultObject}", notification.Result);
    }

    private async Task HandleDownloadAsync(
        DownloadTaskKey task,
        SendNotificationResult notification,
        CancellationToken ct
    )
    {
        var status = notification.FailureStatus;
        var transient =
            status is DownloadStatus.ServerUnreachable or DownloadStatus.DownloadClientError or DownloadStatus.Error;
        if (transient && !notification.IsRetry)
            return;

        using var db = await _dbContextFactory.CreateAsync();
        var serverId = task.PlexServerId;
        if (status is null && !await db.Notifications.AnyAsync(x => x.PlexServerId == serverId, ct))
            return;

        var changes = await db.ExecuteTransactionAsync<List<Notification>>(
            async (context, token) =>
            {
                var open = await context
                    .Notifications.AsTracking()
                    .Where(x => x.PlexServerId == serverId)
                    .ToListAsync(token);
                var updates = new List<Notification>();
                if (status is { } failure)
                {
                    if (
                        open.Any(x => x.FailureStatus == failure)
                        || await context.GetDownloadTaskStatusAsync(task, token) != failure
                    )
                        return updates;

                    var server = await context.GetPlexServerNameById(serverId);
                    var detail = string.Join("; ", notification.Result.Errors.Select(x => x.Message).Distinct());
                    var alert = new Notification
                    {
                        Level = NotificationLevel.Error,
                        PlexServerId = serverId,
                        FailureStatus = failure,
                        Message = transient
                            ? $"Downloads from {server} keep failing. Reaparr will retry. {detail}"
                            : $"Download failed on {server}: {detail}",
                    };
                    context.Notifications.Add(alert);
                    updates.Add(alert);
                }
                else if (open.Count > 0)
                {
                    var statuses = open.Select(x => x.FailureStatus!.Value).ToArray();
                    var remaining = await Failures(context.DownloadTaskMovieFile)
                        .Concat(Failures(context.DownloadTaskTvShowEpisodeFile))
                        .Concat(Failures(context.DownloadTaskMusicTrackFiles))
                        .Concat(Failures(context.DownloadTaskPhotoImageFiles))
                        .Concat(Failures(context.DownloadTaskOtherVideoFiles))
                        .Distinct()
                        .ToListAsync(token);
                    foreach (var alert in open)
                    {
                        if (remaining.Contains(alert.FailureStatus!.Value))
                            continue;
                        alert.PlexServerId = null;
                        alert.FailureStatus = null;
                        if (!alert.Hidden)
                        {
                            alert.Hidden = true;
                            updates.Add(alert);
                        }
                    }

                    IQueryable<DownloadStatus> Failures<T>(IQueryable<T> files)
                        where T : DownloadTaskFileBase =>
                        files
                            .Where(x => x.PlexServerId == serverId && statuses.Contains(x.DownloadStatus))
                            .Select(x => x.DownloadStatus);
                }
                await context.SaveChangesAsync(token);
                return updates;
            },
            ct
        );
        if (changes.IsCancelledOrFailed)
        {
            changes.LogIfFailed();
            return;
        }
        foreach (var update in changes.Value)
            await _notificationHubService.SendNotificationAsync(update);
    }
}
