namespace Reaparr.Application.Contracts;

public record PlexMediaDTO : PlexMediaSlimDTO
{
    public required string? ImdbId { get; init; }
    public required int? TmdbId { get; init; }
    public required int? TvdbId { get; init; }
    public required string? MusicBrainzArtistId { get; init; }
    public required IReadOnlyList<string>? Cast { get; init; }
    public required IReadOnlyList<string>? Countries { get; init; }
    public required IReadOnlyList<PlexRoleDTO>? Roles { get; init; }
    public required IReadOnlyList<PlexCountryDTO>? CountryFilters { get; init; }

    public required bool HasArt { get; set; }

    public required bool HasTheme { get; set; }

    public required string Studio { get; set; }

    public required string Summary { get; set; }

    public required string? ContentRating { get; set; }

    public required double Rating { get; set; }

    public required DateTime? OriginallyAvailableAt { get; set; }

    public required string? RecordLabel { get; init; }

    public required IReadOnlyList<PlexGenreDTO> Genres { get; init; } = [];

    public required int? DiscNumber { get; set; }

    public required int? TrackNumber { get; set; }

    public required int? ParentId { get; init; }

    public required int TvShowId { get; set; }

    public required int TvShowSeasonId { get; set; }

    public required IReadOnlyList<PlexMediaDataDTO> MediaData { get; set; } = [];

    public required IReadOnlyList<PlexMediaDTO> Children { get; set; } = [];
}
