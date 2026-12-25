namespace Reaparr.PlexApi.Contracts;

public sealed record GetPlexServerCapabilitiesCommand(int PlexServerId, bool CachedOnly = false)
    : ICommand<Result<PlexServerCapabilitiesDTO>>;

public sealed record PlexServerCapabilitiesDTO(
    bool? Video,
    bool? Audio,
    bool? Subtitles,
    bool? Offline,
    int? ActiveVideoTranscodes,
    string? Resolutions,
    string? Bitrates,
    bool? AllowMediaDeletion,
    bool? AllowSharing,
    bool? AllowSync,
    bool? ReadOnlyLibraries,
    DateTimeOffset? UpdatedAt = null,
    bool? OwnerHasPlexPass = null
);
