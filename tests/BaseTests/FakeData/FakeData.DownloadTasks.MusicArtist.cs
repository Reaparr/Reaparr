namespace Reaparr.BaseTests;

public static partial class FakeData
{
    private static readonly Faker<DownloadTaskMusicArtist> _downloadTaskMusicArtistFaker =
        new Faker<DownloadTaskMusicArtist>()
            .ApplyDownloadTaskParentBase(DownloadTaskType.MusicArtist)
            .Ignore(x => x.Children)
            .FinishWith(
                (_, artist) =>
                {
                    artist.FullTitle = artist.Title;

                    var albumIndex = 1;
                    foreach (var album in artist.Children)
                    {
                        album.Title = $"{album.Title} {albumIndex++}";
                        album.FullTitle = $"{artist.FullTitle}/{album.Title}";

                        foreach (var track in album.Children)
                        {
                            track.FullTitle = $"{album.FullTitle}/{track.Title}";
                            var fileIndex = 1;
                            foreach (var file in track.Children)
                            {
                                file.FullTitle = $"{track.FullTitle}/{fileIndex++}-{file.FileName}";
                                file.DirectoryMeta.MusicArtistFolder = artist.Title.SanitizeFolderName();
                                file.DirectoryMeta.MusicAlbumFolder = album.Title.SanitizeFolderName();
                            }
                        }
                    }
                }
            );

    public static Faker<DownloadTaskMusicArtist> GetDownloadTaskMusicArtist(
        Seed seed,
        Action<FakeDataConfig>? options = null
    ) => GetDownloadTaskMusicArtist(seed, FakeDataConfig.FromOptions(options));

    internal static Faker<DownloadTaskMusicArtist> GetDownloadTaskMusicArtist(Seed seed, FakeDataConfig config)
    {
        return _downloadTaskMusicArtistFaker
            .Clone() // Isolate per-call child rules and random seed across parallel tests.
            .RuleFor(
                x => x.Children,
                _ =>
                {
                    var faker = GetDownloadTaskMusicAlbum(seed, config);
                    return config.MusicAlbumDownloadTasksCount > 0
                        ? faker.Generate(config.MusicAlbumDownloadTasksCount)
                        : faker.GenerateBetween(1, 5);
                }
            )
            .RuleFor(x => x.DataTotal, (_, x) => x.Children.Sum(album => album.DataTotal))
            .UseSeed(seed.Next());
    }
}
