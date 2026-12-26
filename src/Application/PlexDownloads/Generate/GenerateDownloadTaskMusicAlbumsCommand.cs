namespace Reaparr.Application;

public record GenerateDownloadTaskMusicAlbumsCommand(CreateDownloadTasksRequest Request)
    : ICommand<Result<DownloadTaskCreationReport>>
{
    internal PlexMediaType SelectionType { get; init; } = PlexMediaType.MusicAlbum;
}

public class GenerateDownloadTaskMusicAlbumsCommandValidator : AbstractValidator<GenerateDownloadTaskMusicAlbumsCommand>
{
    public GenerateDownloadTaskMusicAlbumsCommandValidator()
    {
        RuleFor(x => x.Request)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.Request.DownloadMedias).NotNull().NotEmpty();
                RuleForEach(x => x.Request.DownloadMedias).SetValidator(new DownloadMediaDTOValidator());
            });
    }
}

public class GenerateDownloadTaskMusicAlbumsCommandHandler
    : ICommandHandler<GenerateDownloadTaskMusicAlbumsCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GenerateDownloadTaskMusicAlbumsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor
    )
    {
        _log = log.ForContext<GenerateDownloadTaskMusicAlbumsCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskMusicAlbumsCommand command,
        CancellationToken cancellationToken
    )
    {
        var request = command.Request;
        var downloadMedias = request.DownloadMedias.MergeMusicSelections();
        var albumSelections = downloadMedias.FindAll(x => x.Type == PlexMediaType.MusicAlbum);
        if (albumSelections.Count == 0)
            return ResultExtensions.IsEmpty(nameof(albumSelections)).LogWarning();
        if (request.Integration is not null)
            return ResultExtensions
                .Create400BadRequestResult("Music downloads do not support Sonarr or Radarr integrations.")
                .LogError();
        var scope = await MusicDownloadScope.ValidateChildrenAsync(
            _dbContext,
            downloadMedias,
            PlexMediaType.MusicAlbum,
            cancellationToken
        );
        if (scope.IsCancelledOrFailed)
            return scope.LogIfFailed();

        _log.Here()
            .Debug("Creating {AlbumCount} Music album download tasks", albumSelections.Sum(x => x.MediaIds.Count));
        var trackSelections = new List<DownloadMediaDTO>();
        foreach (var selection in albumSelections)
        {
            var library = await _dbContext.PlexLibraries.GetAsync(selection.PlexLibraryId, cancellationToken);
            if (
                library is null
                || library.PlexServerId != selection.PlexServerId
                || library.Type != PlexMediaType.MusicArtist
            )
                return ResultExtensions
                    .Create400BadRequestResult(
                        "The selected Music library does not match the requested server or media type."
                    )
                    .LogError();

            var albumIds = selection.MediaIds.Distinct().ToList();
            var albums = await _dbContext
                .PlexMusicAlbums.Include(x => x.PlexArtist)
                .Include(x => x.Tracks.Where(track => track.MediaDataList.Any()))
                .Where(x =>
                    albumIds.Contains(x.Id)
                    && x.PlexLibraryId == selection.PlexLibraryId
                    && x.PlexServerId == selection.PlexServerId
                )
                .ToListAsync(cancellationToken);
            if (
                albums.Count != albumIds.Count
                || albums.Any(x =>
                    x.PlexArtist is null
                    || x.PlexArtist.PlexServerId != x.PlexServerId
                    || x.Tracks.Any(track => track.PlexServerId != x.PlexServerId)
                )
            )
                return ResultExtensions
                    .Create400BadRequestResult(
                        "Every selected Music album must belong to the requested library and server."
                    )
                    .LogError();

            foreach (var album in albums)
            {
                if (album.Tracks.Count == 0)
                    continue;

                foreach (var track in album.Tracks)
                {
                    var directTrack = downloadMedias.FirstOrDefault(x =>
                        x.Type == PlexMediaType.MusicTrack
                        && x.PlexServerId == track.PlexServerId
                        && x.PlexLibraryId == track.PlexLibraryId
                        && x.MediaIds.Contains(track.Id)
                    );
                    trackSelections.Add(
                        new DownloadMediaDTO
                        {
                            Type = PlexMediaType.MusicTrack,
                            SelectionKind = null,
                            PlexServerId = track.PlexServerId,
                            PlexLibraryId = track.PlexLibraryId,
                            MediaIds = [track.Id],
                            Qualities = directTrack?.Qualities.FirstOrDefault(x => x.MediaId == track.Id) is { } quality
                                ? [quality]
                                : [],
                            KeepCompletedInDownloadFolder = directTrack?.KeepCompletedInDownloadFolder
                                ?? selection.KeepCompletedInDownloadFolder,
                        }
                    );
                }
            }
        }

        if (trackSelections.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport());

        return await _commandExecutor.Send(
            new GenerateDownloadTaskMusicTracksCommand(request with { DownloadMedias = trackSelections })
            {
                SelectionType = command.SelectionType,
            },
            cancellationToken
        );
    }
}
