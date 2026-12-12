namespace Reaparr.Data.Contracts;

public static partial class DbSetExtensionsDownloadTasks
{
    public static IQueryable<DownloadTaskTvShowEpisode> IncludeAll(
        this IQueryable<DownloadTaskTvShowEpisode> downloadTasks
    ) =>
        downloadTasks
            // Include Files
            .Include(x => x.Children.OrderBy(y => y.CreatedAt))
                .ThenInclude(x => x.PlexServer)
            .Include(x => x.Children.OrderBy(y => y.CreatedAt))
                .ThenInclude(x => x.PlexLibrary);
}
