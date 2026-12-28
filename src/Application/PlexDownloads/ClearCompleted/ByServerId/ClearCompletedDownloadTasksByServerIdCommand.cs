namespace Reaparr.Application;

public class ClearCompletedDownloadTasksByServerIdCommandValidator
    : Validator<ClearCompletedDownloadTasksByServerIdCommand>
{
    public ClearCompletedDownloadTasksByServerIdCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
    }
}

public class ClearCompletedDownloadTasksByServerIdCommandHandler
    : ICommandHandler<ClearCompletedDownloadTasksByServerIdCommand, Result<int>>
{
    private readonly IReaparrDbContext _dbContext;

    public ClearCompletedDownloadTasksByServerIdCommandHandler(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Result<int>> ExecuteAsync(
        ClearCompletedDownloadTasksByServerIdCommand request,
        CancellationToken ct
    )
    {
        var result = await _dbContext.ExecuteTransactionAsync(
            (_, token) => ClearAsync(request.PlexServerId, token),
            ct
        );
        return result.LogIfFailed();
    }

    private async Task<int> ClearAsync(int plexServerId, CancellationToken ct)
    {
        if (!await _dbContext.PlexServers.IgnoreIsEnabledFilter().AnyAsync(x => x.Id == plexServerId, ct))
            return 0;

        var totalRowsDeleted = 0;

        totalRowsDeleted += await _dbContext
            .DownloadTaskMovie.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(f => f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskMovieFile.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed && x.PlexServerId == plexServerId
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskTvShow.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(s =>
                    s.PlexServerId != plexServerId
                    || s.DownloadStatus != DownloadStatus.Completed
                    || s.Children.Any(e =>
                        e.PlexServerId != plexServerId
                        || e.DownloadStatus != DownloadStatus.Completed
                        || e.Children.Any(f =>
                            f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed
                        )
                    )
                )
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskTvShowSeason.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(e =>
                    e.PlexServerId != plexServerId
                    || e.DownloadStatus != DownloadStatus.Completed
                    || e.Children.Any(f =>
                        f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed
                    )
                )
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskTvShowEpisode.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(f => f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed)
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed && x.PlexServerId == plexServerId
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskPhotoFolders.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any()
                && !x.Files.Any(f => f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await _dbContext
            .DownloadTaskPhotoImageFiles.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed && x.PlexServerId == plexServerId
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext
            .DownloadTaskMusicArtists.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(a =>
                    a.PlexServerId != plexServerId
                    || a.DownloadStatus != DownloadStatus.Completed
                    || a.Children.Any(t =>
                        t.PlexServerId != plexServerId
                        || t.DownloadStatus != DownloadStatus.Completed
                        || t.Children.Any(f =>
                            f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed
                        )
                    )
                )
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await _dbContext
            .DownloadTaskMusicAlbums.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(t =>
                    t.PlexServerId != plexServerId
                    || t.DownloadStatus != DownloadStatus.Completed
                    || t.Children.Any(f =>
                        f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed
                    )
                )
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await _dbContext
            .DownloadTaskMusicTracks.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(f => f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await _dbContext
            .DownloadTaskMusicTrackFiles.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed && x.PlexServerId == plexServerId
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await _dbContext
            .DownloadTaskOtherVideos.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed
                && x.PlexServerId == plexServerId
                && !x.Children.Any(f => f.PlexServerId != plexServerId || f.DownloadStatus != DownloadStatus.Completed)
            )
            .ExecuteDeleteAsync(ct);
        totalRowsDeleted += await _dbContext
            .DownloadTaskOtherVideoFiles.Where(x =>
                x.DownloadStatus == DownloadStatus.Completed && x.PlexServerId == plexServerId
            )
            .ExecuteDeleteAsync(ct);

        totalRowsDeleted += await _dbContext.DeleteOrphanedParentTasksByServerIdAsync(plexServerId, ct);

        return totalRowsDeleted;
    }
}
