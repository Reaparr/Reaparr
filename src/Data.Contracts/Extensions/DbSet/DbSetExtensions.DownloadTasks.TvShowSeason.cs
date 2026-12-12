namespace Reaparr.Data.Contracts;

public static partial class DbSetExtensionsDownloadTasks
{
    public static IQueryable<DownloadTaskTvShowSeason> IncludeAll(
        this IQueryable<DownloadTaskTvShowSeason> downloadTasks
    ) =>
        downloadTasks
            // Include Episodes
            .Include(x => x.Children.OrderBy(y => y.CreatedAt))
                .ThenInclude(x => x.Children.OrderBy(y => y.CreatedAt))
                    .ThenInclude(x => x.PlexServer)
            .Include(x => x.Children.OrderBy(y => y.CreatedAt))
                .ThenInclude(x => x.Children.OrderBy(y => y.CreatedAt))
                    .ThenInclude(x => x.PlexLibrary)
            // Include Files
            .Include(x => x.Children)
                .ThenInclude(x => x.Children.OrderBy(y => y.CreatedAt))
                    .ThenInclude(x => x.PlexServer)
            .Include(x => x.Children)
                .ThenInclude(x => x.Children.OrderBy(y => y.CreatedAt))
                    .ThenInclude(x => x.PlexLibrary);
}
