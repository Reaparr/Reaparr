namespace Reaparr.Data.Contracts;

public static partial class DbSetExtensionsDownloadTasks
{
    public static IQueryable<DownloadTaskMusicArtist> IncludeAll(this IQueryable<DownloadTaskMusicArtist> tasks) =>
        tasks
            .Include(x => x.PlexServer)
            .Include(x => x.PlexLibrary)
            .Include(x => x.Children.OrderBy(y => y.CreatedAt))
                .ThenInclude(x => x.PlexServer)
            .Include(x => x.Children)
                .ThenInclude(x => x.PlexLibrary)
            .Include(x => x.Children)
                .ThenInclude(x => x.Children.OrderBy(y => y.CreatedAt))
                    .ThenInclude(x => x.PlexServer)
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.PlexLibrary)
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children.OrderBy(y => y.CreatedAt))
                        .ThenInclude(x => x.PlexServer)
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
                        .ThenInclude(x => x.PlexLibrary);
}
