namespace Reaparr.Application;

public record GenerateDownloadTaskMusicArtistsCommand : ICommand<Result<DownloadTaskCreationReport>>
{
    public GenerateDownloadTaskMusicArtistsCommand(CreateDownloadTasksRequest request) => Request = request;

    public GenerateDownloadTaskMusicArtistsCommand(List<DownloadMediaDTO> downloadMediaDtos) =>
        Request = new CreateDownloadTasksRequest(downloadMediaDtos);

    public CreateDownloadTasksRequest Request { get; }
}

public class GenerateDownloadTaskMusicArtistsCommandValidator
    : AbstractValidator<GenerateDownloadTaskMusicArtistsCommand>
{
    public GenerateDownloadTaskMusicArtistsCommandValidator()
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

public class GenerateDownloadTaskMusicArtistsCommandHandler
    : ICommandHandler<GenerateDownloadTaskMusicArtistsCommand, Result<DownloadTaskCreationReport>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;

    public GenerateDownloadTaskMusicArtistsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor
    )
    {
        _log = log.ForContext<GenerateDownloadTaskMusicArtistsCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
    }

    public async Task<Result<DownloadTaskCreationReport>> ExecuteAsync(
        GenerateDownloadTaskMusicArtistsCommand command,
        CancellationToken cancellationToken
    )
    {
        var request = command.Request;
        var downloadMedias = request.DownloadMedias.MergeMusicSelections();
        var artistSelections = downloadMedias.FindAll(x => x.Type == PlexMediaType.MusicArtist);
        if (artistSelections.Count == 0)
            return ResultExtensions.IsEmpty(nameof(artistSelections)).LogWarning();
        if (request.Integration is not null)
            return ResultExtensions
                .Create400BadRequestResult("Music downloads do not support Sonarr or Radarr integrations.")
                .LogError();

        var scope = await MusicDownloadScope.ValidateChildrenAsync(
            _dbContext,
            downloadMedias,
            PlexMediaType.MusicArtist,
            cancellationToken
        );
        if (scope.IsCancelledOrFailed)
            return scope.LogIfFailed();

        _log.Here()
            .Debug("Creating {ArtistCount} Music artist download tasks", artistSelections.Sum(x => x.MediaIds.Count));
        var existingRootIds = new List<Guid>();
        var albumSelections = new List<DownloadMediaDTO>();
        foreach (var selection in artistSelections)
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

            var artistIds = selection.MediaIds.Distinct().ToList();
            var artists = await _dbContext
                .PlexMusicArtists.Include(x => x.Albums.Where(album => album.Tracks.Any(t => t.MediaDataList.Any())))
                    .ThenInclude(x => x.Tracks.Where(track => track.MediaDataList.Any()))
                .Where(x =>
                    artistIds.Contains(x.Id)
                    && x.PlexLibraryId == selection.PlexLibraryId
                    && x.PlexServerId == selection.PlexServerId
                )
                .ToListAsync(cancellationToken);
            if (
                artists.Count != artistIds.Count
                || artists.Any(artist =>
                    artist.Albums.Any(album =>
                        album.PlexServerId != artist.PlexServerId
                        || album.Tracks.Any(track => track.PlexServerId != artist.PlexServerId)
                    )
                )
            )
                return ResultExtensions
                    .Create400BadRequestResult(
                        "Every selected Music artist must belong to the requested library and server."
                    )
                    .LogError();

            // No track command will see an artist with no downloadable albums.
            var emptyKeys = artists.Where(x => x.Albums.Count == 0).Select(x => x.PlexApiRatingKey).ToArray();
            if (emptyKeys.Length > 0)
                existingRootIds.AddRange(
                    await _dbContext
                        .DownloadTaskMusicArtists.WhereIntegrationOwnershipMatches(null)
                        .Where(x =>
                            x.PlexServerId == selection.PlexServerId
                            && x.PlexLibraryId == selection.PlexLibraryId
                            && emptyKeys.Contains(x.PlexApiRatingKey)
                        )
                        .Select(x => x.Id)
                        .ToListAsync(cancellationToken)
                );

            foreach (var artist in artists)
            {
                foreach (var album in artist.Albums)
                {
                    var directAlbum = downloadMedias.FirstOrDefault(x =>
                        x.Type == PlexMediaType.MusicAlbum
                        && x.PlexServerId == album.PlexServerId
                        && x.PlexLibraryId == album.PlexLibraryId
                        && x.MediaIds.Contains(album.Id)
                    );
                    albumSelections.Add(
                        new DownloadMediaDTO
                        {
                            Type = PlexMediaType.MusicAlbum,
                            SelectionKind = null,
                            PlexServerId = album.PlexServerId,
                            PlexLibraryId = album.PlexLibraryId,
                            MediaIds = [album.Id],
                            Qualities = directAlbum?.Qualities ?? [],
                            KeepCompletedInDownloadFolder = directAlbum?.KeepCompletedInDownloadFolder
                                ?? selection.KeepCompletedInDownloadFolder,
                        }
                    );
                }
                var trackIds = artist.Albums.SelectMany(x => x.Tracks).Select(x => x.Id).ToHashSet();
                albumSelections.AddRange(
                    downloadMedias
                        .Where(x =>
                            x.Type == PlexMediaType.MusicTrack
                            && x.PlexServerId == artist.PlexServerId
                            && x.PlexLibraryId == artist.PlexLibraryId
                            && x.MediaIds.Any(trackIds.Contains)
                        )
                        .Select(x => x with { MediaIds = x.MediaIds.Where(trackIds.Contains).ToList() })
                );
            }
        }

        if (albumSelections.Count == 0)
            return Result.Ok(new DownloadTaskCreationReport { RootTaskIds = existingRootIds.ToArray() });

        var albumsResult = await _commandExecutor.Send(
            new GenerateDownloadTaskMusicAlbumsCommand(request with { DownloadMedias = albumSelections })
            {
                SelectionType = PlexMediaType.MusicArtist,
            },
            cancellationToken
        );
        if (albumsResult.IsCancelledOrFailed || existingRootIds.Count == 0)
            return albumsResult;

        return Result.Ok(
            new DownloadTaskCreationReport { RootTaskIds = existingRootIds.ToArray() } + albumsResult.Value
        );
    }
}
