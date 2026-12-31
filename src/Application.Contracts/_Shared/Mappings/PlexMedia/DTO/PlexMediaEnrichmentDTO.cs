namespace Reaparr.Application.Contracts;

public sealed record PlexMediaEnrichmentDTO
{
    public required IReadOnlyList<string>? Directors { get; init; }
    public required IReadOnlyList<string>? Writers { get; init; }
    public required IReadOnlyList<string>? Cast { get; init; }
    public required Dictionary<string, string>? CastPortraits { get; init; }
    public required IReadOnlyList<string>? Creators { get; init; }
    public required IReadOnlyList<string>? Members { get; init; }
    public required string? OriginalTitle { get; init; }
    public required string? EditionTitle { get; init; }
    public required decimal? ImdbRating { get; init; }
    public required decimal? TmdbRating { get; init; }
    public required string? Status { get; set; }
    public required string? Network { get; set; }
    public required int? EndYear { get; set; }
    public required int? EpisodeRuntimeMinutes { get; set; }
    public required List<PlexMediaLinkDTO> Links { get; init; }
}
