namespace Reaparr.FluentResultExtensions;

public sealed class PlexServerOfflineError(string message) : Error(message) { }
