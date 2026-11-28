namespace Reaparr.Application;

public class CreateDownloadTasksCommandValidator : AbstractValidator<CreateDownloadTasksCommand>
{
    public CreateDownloadTasksCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Request)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.Request.DownloadMedias).NotEmpty();
                RuleForEach(x => x.Request.DownloadMedias).NotNull().SetValidator(new DownloadMediaDTOValidator());
                RuleForEach(x => x.Request.DownloadMedias)
                    .Must(x =>
                        x is null
                        || x.Type
                            is PlexMediaType.Movie
                                or PlexMediaType.TvShow
                                or PlexMediaType.Season
                                or PlexMediaType.Episode
                    )
                    .When(x => x.Request.Integration is not null)
                    .WithMessage("Integration downloads support only movie and TV selections.");
                RuleForEach(x => x.Request.DownloadMedias)
                    .Must(x =>
                        x is null
                        || x.Type is not (PlexMediaType.PhotoAlbum or PlexMediaType.PhotoImage)
                        || x.Qualities is { Count: 0 }
                    )
                    .WithMessage("Photo selections must not include quality or part selectors.");
            });
    }
}

public class CreateDownloadTasksCommandHandler
    : ICommandHandler<CreateDownloadTasksCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ICommandExecutor _commandExecutor;
    private readonly IEventPublisher _eventPublisher;
    private readonly INotificationHubService _notificationHubService;

    public CreateDownloadTasksCommandHandler(
        ICommandExecutor commandExecutor,
        IEventPublisher eventPublisher,
        INotificationHubService notificationHubService
    )
    {
        _commandExecutor = commandExecutor;
        _eventPublisher = eventPublisher;
        _notificationHubService = notificationHubService;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        CreateDownloadTasksCommand command,
        CancellationToken cancellationToken
    )
    {
        var request = command.Request;
        var downloadMedias = command.Request.DownloadMedias;
        var report = new DownloadTaskCreationReport();

        if (downloadMedias.Any(x => x.Type == PlexMediaType.Movie))
        {
            var result = await _commandExecutor.Send(new GenerateDownloadTaskMoviesCommand(request), cancellationToken);
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.TvShow))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskTvShowsCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.Season))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskTvShowSeasonsCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.Episode))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskTvShowEpisodesCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.MusicArtist))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskMusicArtistsCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.MusicAlbum))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskMusicAlbumsCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.MusicTrack))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskMusicTracksCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type is PlexMediaType.PhotoAlbum or PlexMediaType.PhotoImage))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskPhotoImagesCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (downloadMedias.Any(x => x.Type == PlexMediaType.OtherVideos))
        {
            var result = await _commandExecutor.Send(
                new GenerateDownloadTaskOtherVideosCommand(request),
                cancellationToken
            );
            if (result.IsFailed)
                return result.LogIfFailed();
            report += result.Value;
        }

        if (report.Total > 0)
        {
            var uniquePlexServers = downloadMedias.Select(x => x.PlexServerId).Distinct().ToList();

            await _eventPublisher.PublishAsync(new CheckDownloadQueueEvent(uniquePlexServers), cancellationToken);

            await _notificationHubService.SendRefreshNotificationAsync([RefreshDataType.DownloadTasks]);
        }

        return Result.Ok(report);
    }
}
