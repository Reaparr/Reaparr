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
    // Generators check for existing tasks before inserting. Concurrent requests must see the previous commit.
    private static readonly SemaphoreSlim _admissionGate = new(1, 1);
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
        var report = new DownloadTaskCreationReport();
        Result<DownloadTaskCreationReport>? failure = null;
        await _admissionGate.WaitAsync(cancellationToken);
        try
        {
            foreach (var generator in GetGenerators(command.Request))
            {
                var result = await _commandExecutor.Send(generator, cancellationToken);
                if (result.IsCancelledOrFailed)
                {
                    failure = result.LogIfFailed();
                    break;
                }
                report += result.Value;
            }
        }
        finally
        {
            _admissionGate.Release();
        }

        if (report.Total > 0)
        {
            var servers = command.Request.DownloadMedias.Select(x => x.PlexServerId).Distinct().ToList();
            await _eventPublisher.PublishAsync(
                new CheckDownloadQueueEvent(servers),
                cancellationToken.IsCancellationRequested ? CancellationToken.None : cancellationToken
            );
            await _notificationHubService.SendRefreshNotificationAsync([RefreshDataType.DownloadTasks]);
        }

        return failure ?? Result.Ok(report);
    }

    private static IEnumerable<ICommand<Result<DownloadTaskCreationReport>>> GetGenerators(
        CreateDownloadTasksRequest request
    )
    {
        var downloadMedias = request.DownloadMedias;
        if (downloadMedias.Any(x => x.Type == PlexMediaType.Movie))
            yield return new GenerateDownloadTaskMoviesCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.TvShow))
            yield return new GenerateDownloadTaskTvShowsCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.Season))
            yield return new GenerateDownloadTaskTvShowSeasonsCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.Episode))
            yield return new GenerateDownloadTaskTvShowEpisodesCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.MusicArtist))
            yield return new GenerateDownloadTaskMusicArtistsCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.MusicAlbum))
            yield return new GenerateDownloadTaskMusicAlbumsCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.MusicTrack))
            yield return new GenerateDownloadTaskMusicTracksCommand(request);
        if (downloadMedias.Any(x => x.Type is PlexMediaType.PhotoAlbum or PlexMediaType.PhotoImage))
            yield return new GenerateDownloadTaskPhotoImagesCommand(request);
        if (downloadMedias.Any(x => x.Type == PlexMediaType.OtherVideos))
            yield return new GenerateDownloadTaskOtherVideosCommand(request);
    }
}
