namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlexServerDeletionCategory
{
    None = 0,
    Episodes = 1,
    Seasons = 2,
    Shows = 3,
    Movies = 4,
    Tracks = 5,
    Albums = 6,
    Artists = 7,
    Videos = 8,
    Photos = 9,
    PhotoAlbums = 10,
    Folders = 11,
    Finalizing = 12,
}
