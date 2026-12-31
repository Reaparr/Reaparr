namespace Reaparr.Application;

public sealed record ManagedTitle(
    PlexMediaLinkDTO Link,
    string? Status = null,
    string? Network = null,
    int? EpisodeRuntimeMinutes = null,
    int? EndYear = null
);
