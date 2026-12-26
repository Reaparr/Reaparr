namespace Reaparr.PlexApi.Contracts;

public record PlexApiClientOptions
{
    public string ConnectionUrl { get; init; } = string.Empty;

    public string? ClientId { get; init; }

    /// <summary>Restrict automatic server authentication to accounts with access to this library.</summary>
    public int? PlexLibraryId { get; init; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    public int Timeout { get; init; } = 10;

    /// <summary>
    /// Optional override for the maximum retry count on idempotent HTTP requests.
    /// </summary>
    public int? RetryCount { get; init; }

    public Action<HttpRequestRetryProgress>? RetryProgressAction { get; init; }

    public Action<HttpRequestMessage>? OnTimeoutRetry { get; init; }

    public IReadOnlyList<KeyValuePair<string, string>>? AdditionalQuery { get; init; }
}
