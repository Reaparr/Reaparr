namespace Reaparr.Data;

public sealed partial class ReaparrDbContext
{
    #region Plex accounts, servers and libraries

    public DbSet<PlexAccount> PlexAccounts { get; set; }

    public DbSet<PlexAccountServer> PlexAccountServers { get; set; }

    public DbSet<PlexAccountLibrary> PlexAccountLibraries { get; set; }

    public DbSet<PlexServer> PlexServers { get; set; }

    public DbSet<PlexServerConnection> PlexServerConnections { get; set; }

    public DbSet<PlexServerStatus> PlexServerStatuses { get; set; }

    public DbSet<PlexLibrary> PlexLibraries { get; set; }

    public DbSet<PlexLibraryAccessHistoryEvent> PlexLibraryAccessHistoryEvents { get; set; }

    public DbSet<LibrarySyncJobQueue> LibrarySyncJobQueues { get; set; }

    public DbSet<FolderPath> FolderPaths { get; set; }

    public DbSet<PlexLibraryActors> PlexLibraryActors { get; set; }

    public DbSet<PlexLibraryCountries> PlexLibraryCountries { get; set; }

    public DbSet<PlexLibraryGenresVideo> PlexLibraryGenresVideo { get; set; }

    public DbSet<PlexLibraryGenresAudio> PlexLibraryGenresAudio { get; set; }

    #endregion

    #region Shared media metadata

    public DbSet<PlexActor> PlexActors { get; set; }

    public DbSet<PlexGenreVideo> PlexGenresVideo { get; set; }

    public DbSet<PlexGenreAudio> PlexGenresAudio { get; set; }

    public DbSet<PlexCountry> PlexCountries { get; set; }

    public DbSet<StreamLanguage> StreamLanguages { get; set; }

    #endregion

    #region Movies

    public DbSet<PlexMovie> PlexMovies { get; set; }

    public DbSet<PlexMovieMediaData> PlexMovieData { get; set; }
    public DbSet<PlexMovieDataStream> PlexMovieDataStreams { get; set; }

    public DbSet<MediaOverviewMovieSnapshot> MediaOverviewMovieSnapshots { get; set; }

    public DbSet<PlexMovieActors> PlexMovieActors { get; set; }

    public DbSet<PlexMovieCountries> PlexMovieCountries { get; set; }

    public DbSet<PlexMovieGenres> PlexMovieGenres { get; set; }

    #endregion

    #region TV shows

    public DbSet<MediaOverviewTvShowSnapshot> MediaOverviewTvShowSnapshots { get; set; }

    public DbSet<PlexTvShow> PlexTvShows { get; set; }

    public DbSet<PlexTvShowMediaQuality> PlexTvShowMediaQualities { get; set; }

    public DbSet<PlexTvShowSeason> PlexTvShowSeason { get; set; }

    public DbSet<PlexTvShowSeasonMediaQuality> PlexTvShowSeasonMediaQualities { get; set; }

    public DbSet<PlexTvShowEpisode> PlexTvShowEpisodes { get; set; }

    public DbSet<PlexTvShowEpisodeMediaData> PlexTvShowEpisodeData { get; set; }
    public DbSet<PlexTvShowEpisodeDataStream> PlexTvShowEpisodeDataStreams { get; set; }

    public DbSet<PlexTvShowActors> PlexTvShowActors { get; set; }

    public DbSet<PlexTvShowGenres> PlexTvShowGenres { get; set; }

    public DbSet<PlexTvShowCountries> PlexTvShowCountries { get; set; }

    #endregion

    #region Music

    public DbSet<PlexMusicArtist> PlexMusicArtists { get; set; }
    public DbSet<MediaOverviewMusicArtistSnapshot> MediaOverviewMusicArtistSnapshots { get; set; }
    public DbSet<PlexMusicAlbum> PlexMusicAlbums { get; set; }
    public DbSet<PlexMusicTrack> PlexMusicTracks { get; set; }
    public DbSet<PlexMusicTrackMediaData> PlexMusicTrackData { get; set; }
    public DbSet<PlexMusicTrackDataStream> PlexMusicTrackDataStreams { get; set; }
    public DbSet<PlexMusicArtistMediaQuality> PlexMusicArtistMediaQualities { get; set; }
    public DbSet<PlexMusicAlbumMediaQuality> PlexMusicAlbumMediaQualities { get; set; }

    public DbSet<PlexMusicArtistActors> PlexMusicArtistActors { get; set; }

    public DbSet<PlexMusicArtistGenres> PlexMusicArtistGenres { get; set; }

    public DbSet<PlexMusicArtistCountries> PlexMusicArtistCountries { get; set; }

    public DbSet<PlexMusicAlbumCountries> PlexMusicAlbumCountries { get; set; }

    #endregion

    #region Photos

    public DbSet<PlexPhotoAlbum> PlexPhotoAlbums { get; set; }
    public DbSet<PlexPhotoMediaData> PlexPhotoMediaData { get; set; }
    public DbSet<PlexPhotoFolder> PlexPhotoFolders { get; set; }
    public DbSet<PlexPhotoAlbumMembership> PlexPhotoAlbumMemberships { get; set; }

    public DbSet<MediaOverviewPhotoAlbumSnapshot> MediaOverviewPhotoAlbumSnapshots { get; set; }

    #endregion

    #region Other videos

    public DbSet<PlexOtherVideo> PlexOtherVideos { get; set; }
    public DbSet<PlexOtherVideoMediaData> PlexOtherVideoData { get; set; }
    public DbSet<PlexOtherVideoDataStream> PlexOtherVideoDataStreams { get; set; }
    public DbSet<MediaOverviewOtherVideoSnapshot> MediaOverviewOtherVideoSnapshots { get; set; }

    public DbSet<PlexOtherVideoActors> PlexOtherVideoActors { get; set; }

    public DbSet<PlexOtherVideoGenres> PlexOtherVideoGenres { get; set; }

    public DbSet<PlexOtherVideoCountries> PlexOtherVideoCountries { get; set; }

    #endregion

    #region Downloads

    public DbSet<DownloadTaskMovie> DownloadTaskMovie { get; set; }

    public DbSet<DownloadTaskMovieFile> DownloadTaskMovieFile { get; set; }

    public DbSet<DownloadTaskMovieFileLog> DownloadTaskMovieFileLogs { get; set; }

    public DbSet<DownloadTaskTvShow> DownloadTaskTvShow { get; set; }

    public DbSet<DownloadTaskTvShowSeason> DownloadTaskTvShowSeason { get; set; }

    public DbSet<DownloadTaskTvShowEpisode> DownloadTaskTvShowEpisode { get; set; }

    public DbSet<DownloadTaskTvShowEpisodeFile> DownloadTaskTvShowEpisodeFile { get; set; }

    public DbSet<DownloadTaskTvShowEpisodeFileLog> DownloadTaskTvShowEpisodeFileLogs { get; set; }

    public DbSet<DownloadTaskMusicArtist> DownloadTaskMusicArtists { get; set; }
    public DbSet<DownloadTaskMusicAlbum> DownloadTaskMusicAlbums { get; set; }
    public DbSet<DownloadTaskMusicTrack> DownloadTaskMusicTracks { get; set; }
    public DbSet<DownloadTaskMusicTrackFile> DownloadTaskMusicTrackFiles { get; set; }
    public DbSet<DownloadTaskTrackFileLog> DownloadTaskTrackFileLogs { get; set; }

    public DbSet<DownloadTaskPhotoFolder> DownloadTaskPhotoFolders { get; set; }
    public DbSet<DownloadTaskPhotoImageFile> DownloadTaskPhotoImageFiles { get; set; }
    public DbSet<DownloadTaskPhotoImageFileLog> DownloadTaskPhotoImageFileLogs { get; set; }

    public DbSet<DownloadTaskOtherVideo> DownloadTaskOtherVideos { get; set; }
    public DbSet<DownloadTaskOtherVideoFile> DownloadTaskOtherVideoFiles { get; set; }
    public DbSet<DownloadTaskOtherVideoFileLog> DownloadTaskOtherVideoFileLogs { get; set; }

    #endregion

    #region Comparisons

    public DbSet<PlexComparisonState> PlexComparisonScopes { get; set; }

    public DbSet<PlexMovieComparison> PlexMovieComparisons { get; set; }

    public DbSet<PlexTvShowComparison> PlexTvShowComparisons { get; set; }

    public DbSet<PlexSeasonComparison> PlexSeasonComparisons { get; set; }

    public DbSet<PlexEpisodeComparison> PlexEpisodeComparisons { get; set; }

    public DbSet<PlexMusicArtistComparison> PlexMusicArtistComparisons { get; set; }

    public DbSet<PlexMusicAlbumComparison> PlexMusicAlbumComparisons { get; set; }

    public DbSet<PlexMusicTrackComparison> PlexMusicTrackComparisons { get; set; }

    #endregion

    #region Notifications and integrations

    public DbSet<Notification> Notifications { get; set; }

    public DbSet<WebhookIntegration> WebhookNotificationIntegrations { get; set; }

    public DbSet<AppriseIntegration> AppriseNotificationIntegrations { get; set; }

    public DbSet<SonarrIntegration> SonarrIntegrations { get; set; }

    public DbSet<RadarrIntegration> RadarrIntegrations { get; set; }

    #endregion
}
