using System.Collections.Concurrent;
using System.Net;
using Polly;
using Polly.Retry;
using Polly.Timeout;

namespace Reaparr.Application;

internal sealed class DefaultHttpClientRetryHandler(ILogger log) : DelegatingHandler
{
    private const int MAX_RETRY_ATTEMPTS = 3;

    private static readonly ResiliencePropertyKey<HttpRequestMessage> _requestKey = new("Request");
    private static readonly ResiliencePropertyKey<int> _latestRetryAttemptKey = new("LatestRetryAttempt");
    private static readonly ResiliencePropertyKey<int> _retryCountKey = new("RetryCount");
    private static readonly ResiliencePropertyKey<long> _startTimestampKey = new("StartTimestamp");
    private static readonly ResiliencePropertyKey<TimeSpan?> _rateLimitDelayKey = new("RateLimitDelay");
    private static readonly ResiliencePropertyKey<bool> _usedRateLimitDelayKey = new("UsedRateLimitDelay");
    private static readonly ResiliencePropertyKey<ILogger?> _loggerKey = new("Logger");

    private static readonly ConcurrentDictionary<
        (int RetryCount, TimeSpan? Timeout),
        ResiliencePipeline<HttpResponseMessage>
    > _retryPipelines = new();

    private readonly ILogger _log = log.ForContext<DefaultHttpClientRetryHandler>();

    internal TimeProvider RetryTimeProvider { get; init; } = TimeProvider.System;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var progressCallback = request.GetRetryProgressCallback();
        var retryCount = Math.Max(request.GetRetryCount() ?? MAX_RETRY_ATTEMPTS, 0);

        var attemptTimeout = request.GetPlexAttemptTimeout();
        var pipeline =
            RetryTimeProvider == TimeProvider.System
                ? _retryPipelines.GetOrAdd((retryCount, attemptTimeout), static key =>
                    CreateRetryPipeline(key.RetryCount, key.Timeout, TimeProvider.System)
                )
                : CreateRetryPipeline(retryCount, attemptTimeout, RetryTimeProvider);
        var context = ResilienceContextPool.Shared.Get(cancellationToken);
        context.Properties.Set(_requestKey, request);
        context.Properties.Set(_latestRetryAttemptKey, 0);
        context.Properties.Set(_retryCountKey, retryCount);
        context.Properties.Set(_startTimestampKey, RetryTimeProvider.GetTimestamp());
        context.Properties.Set(_rateLimitDelayKey, null);
        context.Properties.Set(_usedRateLimitDelayKey, false);
        context.Properties.Set(_loggerKey, _log);

        try
        {
            var response = await pipeline
                .ExecuteAsync(
                    static (executionContext, state) =>
                        state.Handler.SendAttemptAsync(state.Request, executionContext.CancellationToken),
                    context,
                    (Handler: this, Request: request)
                )
                .ConfigureAwait(false);

            var retries = context.Properties.GetValue(_latestRetryAttemptKey, 0);
            progressCallback?.Invoke(
                CreateCompletedProgress(response, request.RequestUri!.ToString(), retries, retryCount)
            );
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var retries = context.Properties.GetValue(_latestRetryAttemptKey, 0);
            progressCallback?.Invoke(CreateCompletedProgress(ex, request.RequestUri!.ToString(), retries, retryCount));
            throw;
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
    }

    private static bool IsConnectivityFailure(Exception? exception) =>
        exception
            is HttpRequestException
                or TimeoutException
                or TimeoutRejectedException
                or IOException
                or TaskCanceledException;

    private static bool IsTransient(HttpStatusCode status, bool plexRequest) =>
        plexRequest
            ? (int)status is 408 or 429 or >= 500 and <= 599
            : status
                is HttpStatusCode.RequestTimeout
                    or HttpStatusCode.InternalServerError
                    or HttpStatusCode.BadGateway
                    or HttpStatusCode.ServiceUnavailable
                    or HttpStatusCode.GatewayTimeout;

    private static TimeSpan? GetRateLimitDelay(HttpResponseMessage? response, TimeProvider clock)
    {
        if (response?.StatusCode != HttpStatusCode.TooManyRequests || response.Headers.RetryAfter is not { } header)
            return null;

        var delay = header.Delta ?? (header.Date - clock.GetUtcNow());
        return delay > TimeSpan.Zero ? delay : null;
    }

    private static TimeSpan GetExponentialBackoffDelay(int attemptNumber) =>
        TimeSpan.FromMilliseconds(200 * Math.Pow(2, attemptNumber));

    private static TimeSpan ComputeTotalTimeout(TimeSpan attemptTimeout, int retryCount)
    {
        var totalTimeout = attemptTimeout * (retryCount + 1);
        for (var index = 0; index < retryCount; index++)
            totalTimeout += GetExponentialBackoffDelay(index);
        return totalTimeout;
    }

    private static bool CanRetryWithinRemainingBudget(
        ResilienceContext context,
        TimeSpan rateLimitDelay,
        TimeSpan perAttemptTimeout,
        TimeSpan totalTimeout,
        TimeProvider timeProvider
    )
    {
        var startedAt = context.Properties.GetValue(_startTimestampKey, default(long));
        var elapsed = timeProvider.GetElapsedTime(startedAt);
        return elapsed + rateLimitDelay + perAttemptTimeout <= totalTimeout;
    }

    private static ResiliencePipeline<HttpResponseMessage> CreateRetryPipeline(
        int retryCount,
        TimeSpan? attemptTimeout,
        TimeProvider timeProvider
    )
    {
        var totalTimeout = attemptTimeout is { } timeout ? ComputeTotalTimeout(timeout, retryCount) : (TimeSpan?)null;
        var builder = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = timeProvider };
        if (totalTimeout is { } budget)
            builder.AddTimeout(budget);

        if (retryCount > 0)
            builder.AddRetry(
                new RetryStrategyOptions<HttpResponseMessage>
                {
                    ShouldHandle = args =>
                    {
                        args.Context.Properties.Set(_rateLimitDelayKey, null);
                        var request = args.Context.Properties.GetValue(_requestKey, null!);
                        var plexRequest = request.GetBufferJsonResponse();
                        if (plexRequest && request.Method.Method is not ("GET" or "HEAD"))
                            return ValueTask.FromResult(false);

                        var usedRateLimitDelay = args.Context.Properties.GetValue(_usedRateLimitDelayKey, false);
                        if (args.Outcome.Result is { } response)
                        {
                            if (!IsTransient(response.StatusCode, plexRequest))
                                return ValueTask.FromResult(false);

                            // Keep a cooldown that leaves no time for a full next attempt as a live response
                            // instead of waiting for it and exhausting the overall timeout mid-attempt.
                            if (GetRateLimitDelay(response, timeProvider) is { } delay)
                            {
                                var exceedsAttemptTimeout = attemptTimeout is null || delay > attemptTimeout;
                                var noRemainingBudget =
                                    attemptTimeout is { } rateLimitAttemptTimeout
                                    && totalTimeout is { } total
                                    && !CanRetryWithinRemainingBudget(
                                        args.Context,
                                        delay,
                                        rateLimitAttemptTimeout,
                                        total,
                                        timeProvider
                                    );
                                if (exceedsAttemptTimeout || noRemainingBudget)
                                    return ValueTask.FromResult(false);

                                args.Context.Properties.Set(_rateLimitDelayKey, delay);
                                return ValueTask.FromResult(true);
                            }

                            if (
                                usedRateLimitDelay
                                && attemptTimeout is { } fallbackAttemptTimeout
                                && totalTimeout is { } fallbackTotal
                                && !CanRetryWithinRemainingBudget(
                                    args.Context,
                                    GetExponentialBackoffDelay(args.AttemptNumber),
                                    fallbackAttemptTimeout,
                                    fallbackTotal,
                                    timeProvider
                                )
                            )
                                return ValueTask.FromResult(false);

                            return ValueTask.FromResult(true);
                        }

                        if (args.Context.CancellationToken.IsCancellationRequested)
                            return ValueTask.FromResult(false);

                        if (!IsConnectivityFailure(args.Outcome.Exception))
                            return ValueTask.FromResult(false);

                        if (
                            usedRateLimitDelay
                            && attemptTimeout is { } exceptionAttemptTimeout
                            && totalTimeout is { } exceptionTotal
                            && !CanRetryWithinRemainingBudget(
                                args.Context,
                                GetExponentialBackoffDelay(args.AttemptNumber),
                                exceptionAttemptTimeout,
                                exceptionTotal,
                                timeProvider
                            )
                        )
                            return ValueTask.FromResult(false);

                        return ValueTask.FromResult(true);
                    },
                    MaxRetryAttempts = retryCount,
                    DelayGenerator = static args =>
                        ValueTask.FromResult(args.Context.Properties.GetValue(_rateLimitDelayKey, null)),
                    Delay = TimeSpan.FromMilliseconds(200),
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = false,
                    OnRetry = static args =>
                    {
                        if (args.Context.Properties.GetValue(_rateLimitDelayKey, null) is not null)
                            args.Context.Properties.Set(_usedRateLimitDelayKey, true);
                        args.Context.Properties.Set(_latestRetryAttemptKey, args.AttemptNumber + 1);
                        var request = args.Context.Properties.GetValue(_requestKey, null!);
                        if (
                            args.Outcome.Exception
                                is TimeoutRejectedException
                                    or TimeoutException
                                    or TaskCanceledException
                            || args.Outcome.Result?.StatusCode
                                is HttpStatusCode.RequestTimeout
                                    or HttpStatusCode.GatewayTimeout
                        )
                            request.GetTimeoutRetryCallback()?.Invoke(request);
                        args.Outcome.Result?.Dispose();

                        var configuredRetryCount = args.Context.Properties.GetValue(_retryCountKey, MAX_RETRY_ATTEMPTS);
                        request
                            .GetRetryProgressCallback()
                            ?.Invoke(
                                CreateRetryProgress(
                                    args.Outcome,
                                    request.RequestUri!.ToString(),
                                    args.AttemptNumber + 1,
                                    configuredRetryCount,
                                    args.RetryDelay
                                )
                            );

                        var logger = args.Context.Properties.GetValue(_loggerKey, null);
                        if (logger?.IsLogLevelVerbose() == true)
                            logger
                                .Here()
                                .Verbose(
                                    "HTTP request failed, retrying attempt {RetryAttempt} of {RetryCount} in {RetryDelay}",
                                    args.AttemptNumber + 1,
                                    configuredRetryCount,
                                    args.RetryDelay
                                );

                        return default;
                    },
                }
            );
        if (attemptTimeout is { } perAttemptTimeout)
            builder.AddTimeout(perAttemptTimeout);
        return builder.Build();
    }

    private async ValueTask<HttpResponseMessage> SendAttemptAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var requestClone = await CloneAsync(request, cancellationToken).ConfigureAwait(false);
        var response = await base.SendAsync(requestClone, cancellationToken).ConfigureAwait(false);
        var completed = false;
        try
        {
            if (
                request.GetBufferJsonResponse()
                && string.Equals(
                    response.Content.Headers.ContentType?.MediaType,
                    "application/json",
                    StringComparison.OrdinalIgnoreCase
                )
            )
                await response.Content.LoadIntoBufferAsync(int.MaxValue, cancellationToken).ConfigureAwait(false);

            completed = true;
            return response;
        }
        finally
        {
            if (!completed)
                response.Dispose();
        }
    }

    private static HttpRequestRetryProgress CreateRetryProgress(
        Outcome<HttpResponseMessage> outcome,
        string requestUri,
        int retryAttempt,
        int retryCount,
        TimeSpan retryDelay
    ) =>
        outcome.Exception is not null
            ? CreateProgressFromException(outcome.Exception, requestUri, retryAttempt, retryCount, retryDelay, false)
            : CreateProgressFromResponse(outcome.Result!, requestUri, retryAttempt, retryCount, retryDelay, false);

    private static HttpRequestRetryProgress CreateCompletedProgress(
        HttpResponseMessage response,
        string requestUri,
        int retryAttempt,
        int retryCount
    ) => CreateProgressFromResponse(response, requestUri, retryAttempt, retryCount, TimeSpan.Zero, true);

    private static HttpRequestRetryProgress CreateCompletedProgress(
        Exception exception,
        string requestUri,
        int retryAttempt,
        int retryCount
    ) => CreateProgressFromException(exception, requestUri, retryAttempt, retryCount, TimeSpan.Zero, true);

    private static HttpRequestRetryProgress CreateProgressFromResponse(
        HttpResponseMessage response,
        string requestUri,
        int retryAttempt,
        int retryCount,
        TimeSpan retryDelay,
        bool completed
    )
    {
        var statusCode = (int)response.StatusCode;
        var connectionSuccessful = response.IsSuccessStatusCode;

        return new HttpRequestRetryProgress
        {
            RetryAttemptIndex = retryAttempt,
            RetryAttemptCount = retryCount,
            TimeToNextRetry = (int)Math.Ceiling(retryDelay.TotalSeconds),
            StatusCode = statusCode,
            ConnectionSuccessful = connectionSuccessful,
            Completed = completed,
            Message = CreateMessage(
                requestUri,
                statusCode,
                retryAttempt,
                retryCount,
                retryDelay,
                completed,
                connectionSuccessful
            ),
            ErrorMessage = response.ReasonPhrase ?? string.Empty,
            RequestUri = requestUri,
        };
    }

    private static HttpRequestRetryProgress CreateProgressFromException(
        Exception exception,
        string requestUri,
        int retryAttempt,
        int retryCount,
        TimeSpan retryDelay,
        bool completed
    )
    {
        var statusCode = exception switch
        {
            TaskCanceledException => (int)HttpStatusCode.RequestTimeout,
            HttpRequestException => (int)HttpStatusCode.BadGateway,
            TimeoutException => (int)HttpStatusCode.GatewayTimeout,
            TimeoutRejectedException => (int)HttpStatusCode.GatewayTimeout,
            _ => (int)HttpStatusCode.InternalServerError,
        };

        return new HttpRequestRetryProgress
        {
            RetryAttemptIndex = retryAttempt,
            RetryAttemptCount = retryCount,
            TimeToNextRetry = (int)Math.Ceiling(retryDelay.TotalSeconds),
            StatusCode = statusCode,
            ConnectionSuccessful = false,
            Completed = completed,
            Message = CreateMessage(requestUri, statusCode, retryAttempt, retryCount, retryDelay, completed, false),
            ErrorMessage = exception.Message,
            RequestUri = requestUri,
        };
    }

    private static string CreateMessage(
        string requestUri,
        int statusCode,
        int retryAttempt,
        int retryCount,
        TimeSpan retryDelay,
        bool completed,
        bool connectionSuccessful
    )
    {
        if (connectionSuccessful)
            return "Request successful!";

        if (!completed)
        {
            var delay = (int)Math.Ceiling(retryDelay.TotalSeconds);
            return statusCode == (int)HttpStatusCode.RequestTimeout
                ? $"Request to: {requestUri} timed-out, waiting {delay} seconds before retrying again ({retryAttempt} of {retryCount})"
                : $"Request to: {requestUri} failed, waiting {delay} seconds before retrying again ({retryAttempt} of {retryCount})";
        }

        return statusCode == (int)HttpStatusCode.RequestTimeout
            ? $"Request to: {requestUri} timed-out."
            : $"Request to: {requestUri} failed.";
    }

    private static async Task<HttpRequestMessage> CloneAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy,
        };

        if (request.Content is not null)
        {
            var memoryStream = new MemoryStream();
            await request.Content.CopyToAsync(memoryStream, cancellationToken).ConfigureAwait(false);
            memoryStream.Position = 0;
            clone.Content = new StreamContent(memoryStream);

            foreach (var header in request.Content.Headers)
                clone.Content.Headers.Add(header.Key, header.Value);
        }

        foreach (var option in request.Options)
            clone.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);

        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);

        return clone;
    }
}
