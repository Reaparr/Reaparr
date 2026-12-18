namespace Reaparr.Logging;

/// <summary>Identifies Plex account diagnostics that cannot be exported as free text.</summary>
public static class PlexAccountPrivacy
{
    public static bool ContainsAccountData(string text) =>
        text.Contains("PlexAccount", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Plex account", StringComparison.OrdinalIgnoreCase)
        || text.Contains("account with username", StringComparison.OrdinalIgnoreCase)
        || text.Contains("for account:", StringComparison.OrdinalIgnoreCase)
        || text.Contains("username=", StringComparison.OrdinalIgnoreCase)
        || text.Contains("X-Plex-Token", StringComparison.OrdinalIgnoreCase)
        || text.Contains("X-Plex-Client-Identifier", StringComparison.OrdinalIgnoreCase)
        || text.Contains("AuthenticationToken", StringComparison.OrdinalIgnoreCase);

    public static bool ContainsAccountData(Exception exception)
    {
        if (ContainsAccountData(exception.Message) || exception.StackTrace is { } stack && ContainsAccountData(stack))
            return true;

        if (exception is AggregateException aggregate)
            return aggregate.InnerExceptions.Any(ContainsAccountData);

        return exception.InnerException is { } inner && ContainsAccountData(inner);
    }
}
