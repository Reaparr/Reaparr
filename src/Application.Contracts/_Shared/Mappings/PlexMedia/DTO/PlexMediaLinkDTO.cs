namespace Reaparr.Application.Contracts;

public sealed record PlexMediaLinkDTO
{
    public required string Label { get; init; }
    public required string Url { get; init; }
}
