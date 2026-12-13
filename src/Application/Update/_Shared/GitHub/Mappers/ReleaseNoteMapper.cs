namespace Reaparr.Application;

public static class ReleaseNoteMapper
{
    /// <summary>
    /// Maps a GitHub release DTO to a release note.
    /// </summary>
    public static ReleaseNote ToReleaseNote(this GitHubReleaseDTO source) =>
        new()
        {
            Version = source.TagName,
            Notes = GetChangelog(source.Body ?? string.Empty),
            ReleaseDate = source.PublishedAt ?? DateTime.MinValue,
            IsDevRelease = source.TagName.Contains("-dev."),
            ReleaseUrl = source.ReleaseUrl,
        };

    public static IReadOnlyList<ReleaseNote> ToReleaseNotes(this IReadOnlyList<GitHubReleaseDTO> source) =>
        source.Select(x => x.ToReleaseNote()).ToList();

    private static string GetChangelog(string body)
    {
        if (
            !body.StartsWith("## Download Reaparr\n", StringComparison.Ordinal)
            && !body.StartsWith("## Download Reaparr\r\n", StringComparison.Ordinal)
        )
            return body;

        var footer = body.IndexOf("\nPhones can connect to a running Reaparr instance", StringComparison.Ordinal);
        if (footer < 0)
            return body;

        var end = body.IndexOf('\n', footer + 1);
        return end < 0 ? string.Empty : body.AsSpan(end + 1).TrimStart().ToString();
    }
}
