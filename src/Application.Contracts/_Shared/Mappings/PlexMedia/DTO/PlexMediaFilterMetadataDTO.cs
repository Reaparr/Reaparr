namespace Reaparr.Application.Contracts;

/// <summary>
/// Available filter IDs and stream languages for the current library scope. Music libraries use
/// <see cref="LyricsLanguages"/> instead of subtitles.
/// </summary>
public record PlexMediaFilterMetadataDTO
{
    public required List<int> Roles { get; init; }
    public required List<int> Countries { get; init; }
    public required List<int> Genres { get; init; }
    public required List<int> Qualities { get; init; }

    public required List<string> AudioLanguages { get; init; } = [];

    public required List<string> SubtitleLanguages { get; init; } = [];

    public required List<string> LyricsLanguages { get; init; } = [];

    public required Dictionary<string, List<string>> LanguageEquivalents { get; init; } = [];
}
