namespace Reaparr.Application.Contracts;

public static class HttpRequestMessageRetryProgressExtensions
{
    private static readonly HttpRequestOptionsKey<Action<HttpRequestRetryProgress>> _retryProgressCallbackKey = new(
        "RetryProgressCallbackKey"
    );
    private static readonly HttpRequestOptionsKey<int> _retryCountKey = new("RetryCountKey");
    private static readonly HttpRequestOptionsKey<bool> _bufferJsonResponseKey = new("BufferJsonResponseKey");
    private static readonly HttpRequestOptionsKey<TimeSpan> _attemptTimeoutKey = new("PlexAttemptTimeoutKey");
    private static readonly HttpRequestOptionsKey<Action<HttpRequestMessage>> _timeoutRetryKey = new("TimeoutRetry");

    public static void SetTimeoutRetryCallback(this HttpRequestMessage request, Action<HttpRequestMessage> callback) =>
        request.Options.Set(_timeoutRetryKey, callback);

    public static Action<HttpRequestMessage>? GetTimeoutRetryCallback(this HttpRequestMessage request) =>
        request.Options.TryGetValue(_timeoutRetryKey, out var callback) ? callback : null;

    public static void SetPlexAttemptTimeout(this HttpRequestMessage request, TimeSpan timeout) =>
        request.Options.Set(_attemptTimeoutKey, timeout);

    public static TimeSpan? GetPlexAttemptTimeout(this HttpRequestMessage request) =>
        request.Options.TryGetValue(_attemptTimeoutKey, out var timeout) ? timeout : null;

    public static void SetBufferJsonResponse(this HttpRequestMessage request) =>
        request.Options.Set(_bufferJsonResponseKey, true);

    public static bool GetBufferJsonResponse(this HttpRequestMessage request) =>
        request.Options.TryGetValue(_bufferJsonResponseKey, out var buffer) && buffer;

    public static void SetRetryProgressCallback(
        this HttpRequestMessage request,
        Action<HttpRequestRetryProgress>? callback
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (callback is null)
            return;

        request.Options.Set(_retryProgressCallbackKey, callback);
    }

    public static Action<HttpRequestRetryProgress>? GetRetryProgressCallback(this HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Options.TryGetValue(_retryProgressCallbackKey, out var callback) ? callback : null;
    }

    public static void SetRetryCount(this HttpRequestMessage request, int retryCount)
    {
        ArgumentNullException.ThrowIfNull(request);

        request.Options.Set(_retryCountKey, Math.Max(retryCount, 0));
    }

    public static int? GetRetryCount(this HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Options.TryGetValue(_retryCountKey, out var retryCount) ? retryCount : null;
    }
}
