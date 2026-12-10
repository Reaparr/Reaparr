namespace Reaparr.Data.Contracts;

public record PlexServerToken(string AuthToken, int PlexAccountId, string PlexAccountDisplayName, string ClientId = "");
