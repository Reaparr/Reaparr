namespace Reaparr.PlexApi.Contracts;

public sealed record GetPlexServerLocationCommand(int PlexServerId) : ICommand<Result<PlexServerLocationDTO>>;

public sealed record PlexServerLocationDTO(string? CountryCode, string? City, string? TimeZone);
