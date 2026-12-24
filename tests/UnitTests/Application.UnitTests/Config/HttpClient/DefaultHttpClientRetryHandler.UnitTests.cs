using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class DefaultHttpClientRetryHandlerUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldRetryTransientGetAndReturnSuccess()
    {
        // Arrange
        var terminal = new SequenceTerminalHandler(
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("busy") },
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("exact payload") }
        );
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/library");

        // Act
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        var payload = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        payload.ShouldBe("exact payload");
        terminal.RequestCount.ShouldBe(2);
    }

    [Test]
    public async Task ShouldStopRetryingAfterDefaultLimit_WhenServiceUnavailablePersists()
    {
        // Arrange
        var terminal = new SequenceTerminalHandler(() =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("busy") }
        );
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/offline");

        // Act
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        terminal.RequestCount.ShouldBe(4);
    }

    [Test]
    [Arguments("/library", true)]
    [Arguments("/library", false)]
    [Arguments("/identity", false)]
    public async Task ShouldLogOnlyVerboseRetryWithoutQueryCredentials(string path, bool recovers)
    {
        // Arrange
        using var capture = TestCorrelator.CreateContext();
        await using var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.TestCorrelator()
            .CreateLogger();
        var terminal = new SequenceTerminalHandler(
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            () => new HttpResponseMessage(recovers ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable)
        );
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(logger) { InnerHandler = terminal }
        );
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://plex.test{path}?token=private-value");
        request.SetRetryCount(1);
        request.SetBufferJsonResponse();

        // Act
        using var response = await client.SendAsync(request, CancellationToken);

        // Assert
        response.IsSuccessStatusCode.ShouldBe(recovers);
        terminal.RequestCount.ShouldBe(2);
        var retry = TestCorrelator.GetLogEventsFromContextId(capture.Id).ShouldHaveSingleItem();
        retry.Level.ShouldBe(LogEventLevel.Verbose);
        retry.GetIntProperty("RetryAttempt").ShouldBe(1);
        retry.GetIntProperty("RetryCount").ShouldBe(1);
        retry.RenderMessage().ShouldNotContain("private-value");
    }

    [Test]
    public async Task ShouldStopImmediately_WhenCallerCancels()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var terminal = new CancellingTerminalHandler(cancellation);
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/cancel");

        // Act
        await Should.ThrowAsync<OperationCanceledException>(() =>
            client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation.Token)
        );

        // Assert
        terminal.RequestCount.ShouldBe(1);
    }

    [Test]
    public async Task ShouldNotRetryUnsafePost_WhenRequestFails()
    {
        // Arrange
        var terminal = new SequenceTerminalHandler(
            () =>
                new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("post failed"),
                },
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("unexpected retry") }
        );
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://plex.test/unsafe");
        request.Content = new StringContent("request body");
        request.SetBufferJsonResponse();

        // Act
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        var payload = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        payload.ShouldBe("post failed");
        terminal.RequestCount.ShouldBe(1);
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task ShouldLeaveResponseBodyUnbuffered_WhenResponseHeadersReadIsUsed(bool bufferJson, bool jsonContent)
    {
        // Arrange
        var content = new TrackingContent("streamed payload");
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            jsonContent ? "application/json" : "application/octet-stream"
        );
        var terminal = new SequenceTerminalHandler(() =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = content }
        );
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/stream");
        if (bufferJson)
            request.SetBufferJsonResponse();

        // Act
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        content.WasRead.ShouldBeFalse();
        terminal.RequestCount.ShouldBe(1);

        var payload = await response.Content.ReadAsStringAsync();
        payload.ShouldBe("streamed payload");
        content.WasRead.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldIsolateProgressCallbacks_WhenPipelineIsReusedConcurrently()
    {
        // Arrange
        var terminal = new PerHostTransientTerminalHandler();
        using var clientA = CreateClient(terminal);
        using var clientB = CreateClient(terminal);
        var progressA = new ConcurrentQueue<HttpRequestRetryProgress>();
        var progressB = new ConcurrentQueue<HttpRequestRetryProgress>();

        async Task<HttpResponseMessage> SendWithCallbackAsync(
            HttpClient client,
            string uri,
            Action<HttpRequestRetryProgress> callback
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.SetRetryProgressCallback(callback);
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        }

        // Act
        var responses = await Task.WhenAll(
            SendWithCallbackAsync(clientA, "http://plex-a.test/identity", progressA.Enqueue),
            SendWithCallbackAsync(clientB, "http://plex-b.test/identity", progressB.Enqueue)
        );
        foreach (var response in responses)
            response.Dispose();

        // Assert
        terminal.RequestCount.ShouldBe(4);
        progressA.Count.ShouldBe(2);
        progressB.Count.ShouldBe(2);
        progressA.ShouldAllBe(progress =>
            progress.RequestUri.StartsWith("http://plex-a.test/", StringComparison.Ordinal)
        );
        progressB.ShouldAllBe(progress =>
            progress.RequestUri.StartsWith("http://plex-b.test/", StringComparison.Ordinal)
        );
        progressA.ShouldContain(progress => progress.Completed);
        progressA.ShouldContain(progress => !progress.Completed);
        progressB.ShouldContain(progress => progress.Completed);
        progressB.ShouldContain(progress => !progress.Completed);
    }

    [Test]
    [Arguments("GET", false, 2)]
    [Arguments("HEAD", false, 2)]
    [Arguments("GET", true, 2)]
    [Arguments("POST", false, 1)]
    public async Task ShouldRespectRetryBudgetAndMethod_WhenRateLimited(
        string method,
        bool exhausted,
        int expectedRequests
    )
    {
        // Arrange
        var terminal = new SequenceTerminalHandler(
            () => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            () => new HttpResponseMessage(exhausted ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK)
        );
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(new HttpMethod(method), "http://plex.test/rate-limited");
        request.SetRetryCount(1);
        request.SetBufferJsonResponse();

        // Act
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            CancellationToken
        );

        // Assert
        response.StatusCode.ShouldBe(
            exhausted || method == "POST" ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK
        );
        terminal.RequestCount.ShouldBe(expectedRequests);
    }

    [Test]
    [Arguments(false, 3)]
    [Arguments(true, 3)]
    [Arguments(false, 60)]
    [Arguments(true, 60)]
    public async Task ShouldRespectRetryAfterWithinPlexTimeout_WhenRateLimited(bool date, int seconds)
    {
        // Arrange
        var clock = new RetryClock();
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = date
            ? new System.Net.Http.Headers.RetryConditionHeaderValue(clock.GetUtcNow().AddSeconds(seconds))
            : new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        var terminal = new SequenceTerminalHandler(() => limited, () => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/library");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromSeconds(10));
        request.SetRetryCount(1);

        // Act
        var pending = client.SendAsync(request, CancellationToken);
        if (seconds == 3)
        {
            await clock.NextTimerAsync(CancellationToken); // Overall timeout
            await clock.NextTimerAsync(CancellationToken); // Attempt timeout
            var backoff = await clock.NextTimerAsync(CancellationToken);
            backoff.DueTime.ShouldBeInRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3));
            terminal.RequestCount.ShouldBe(1);
            backoff.Advance(backoff.DueTime);
        }
        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(seconds == 3 ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests);
        terminal.RequestCount.ShouldBe(seconds == 3 ? 2 : 1);
    }

    [Test]
    public async Task ShouldReturnLiveRateLimitResponse_WhenRetryAfterLeavesNoTimeForNextAttempt()
    {
        // Arrange
        var clock = new RetryBudgetClock(new RetryClock());
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new GatedTerminalHandler(
            gate.Task,
            () => limited,
            () => new HttpResponseMessage(HttpStatusCode.OK)
        );
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/library");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromSeconds(10));
        request.SetRetryCount(1);

        // Act
        var pending = client.SendAsync(request, CancellationToken);
        var overall = await clock.NextTimerAsync(CancellationToken);
        overall.DueTime.ShouldBe(TimeSpan.FromSeconds(10) * 2 + TimeSpan.FromMilliseconds(200));
        var attempt = await clock.NextTimerAsync(CancellationToken);
        attempt.DueTime.ShouldBe(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(9)); // The first attempt consumed 9s of the overall budget.
        gate.SetResult();
        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        terminal.RequestCount.ShouldBe(1);
    }

    [Test]
    public async Task ShouldRetryAfterRateLimitDelay_WhenRemainingBudgetFitsNextAttempt()
    {
        // Arrange
        var clock = new RetryBudgetClock(new RetryClock());
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new GatedTerminalHandler(
            gate.Task,
            () => limited,
            () => new HttpResponseMessage(HttpStatusCode.OK)
        );
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/library");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromSeconds(10));
        request.SetRetryCount(1);

        // Act
        var pending = client.SendAsync(request, CancellationToken);
        var overall = await clock.NextTimerAsync(CancellationToken);
        overall.DueTime.ShouldBe(TimeSpan.FromSeconds(10) * 2 + TimeSpan.FromMilliseconds(200));
        var attempt = await clock.NextTimerAsync(CancellationToken);
        attempt.DueTime.ShouldBe(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(9));
        gate.SetResult();
        var backoff = await clock.NextTimerAsync(CancellationToken);
        backoff.DueTime.ShouldBe(TimeSpan.FromSeconds(1));
        backoff.Advance(backoff.DueTime);
        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        terminal.RequestCount.ShouldBe(2);
    }

    [Test]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task ShouldStopRetryingWithoutRetryAfter_WhenPriorRateLimitWaitExhaustedAttemptBudget(
        HttpStatusCode secondStatus
    )
    {
        // Arrange
        var clock = new RetryBudgetClock(new RetryClock());
        var firstResponse = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        firstResponse.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(
            TimeSpan.FromSeconds(10)
        );
        var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new MultiGatedTerminalHandler(
            [gate1.Task, gate2.Task],
            () => firstResponse,
            () => new HttpResponseMessage(secondStatus),
            () => new HttpResponseMessage(HttpStatusCode.OK)
        );
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/library");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromSeconds(10));
        request.SetRetryCount(2);

        // Act
        var pending = client.SendAsync(request, CancellationToken);
        await clock.NextTimerAsync(CancellationToken); // Overall timeout (30.6s)
        await clock.NextTimerAsync(CancellationToken); // Attempt 1 timeout (10s)
        clock.Advance(TimeSpan.FromSeconds(9)); // t = 9s
        gate1.SetResult();

        var backoff = await clock.NextTimerAsync(CancellationToken);
        backoff.DueTime.ShouldBe(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(10)); // t = 19s
        backoff.Advance(backoff.DueTime);

        await clock.NextTimerAsync(CancellationToken); // Attempt 2 timeout (10s)
        clock.Advance(TimeSpan.FromSeconds(9)); // t = 28s; only 2.6s remain in overall budget
        gate2.SetResult();

        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(secondStatus);
        terminal.RequestCount.ShouldBe(2);
    }

    [Test]
    public async Task ShouldEvaluateHttpDateRetryAfterOnce_WhenRetrying()
    {
        // Arrange
        var clock = new RetryBudgetClock(new RetryClock());
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(
            clock.GetUtcNow().AddSeconds(3)
        );
        var utcCallsBefore = clock.UtcNowCallCount;
        var terminal = new SequenceTerminalHandler(() => limited, () => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://plex.test/library");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromSeconds(10));
        request.SetRetryCount(1);

        // Act
        var pending = client.SendAsync(request, CancellationToken);
        await clock.NextTimerAsync(CancellationToken); // Overall timeout
        await clock.NextTimerAsync(CancellationToken); // Attempt 1 timeout
        var backoff = await clock.NextTimerAsync(CancellationToken);
        backoff.DueTime.ShouldBe(TimeSpan.FromSeconds(3));
        backoff.Advance(backoff.DueTime);
        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        terminal.RequestCount.ShouldBe(2);
        (clock.UtcNowCallCount - utcCallsBefore).ShouldBe(1);
    }

    [Test]
    [Arguments("PUT", false, 503, 2)]
    [Arguments("POST", false, 503, 2)]
    [Arguments("GET", true, 522, 2)]
    [Arguments("POST", true, 522, 1)]
    [Arguments("GET", false, 522, 1)]
    [Arguments("GET", true, 401, 1)]
    [Arguments("GET", false, 401, 1)]
    [Arguments("GET", true, 601, 1)]
    public async Task ShouldPreserveClientSpecificRetryPolicy(
        string method,
        bool plexRequest,
        int statusCode,
        int expectedRequests
    )
    {
        // Arrange
        var terminal = new SequenceTerminalHandler(
            () => new HttpResponseMessage((HttpStatusCode)statusCode),
            () => new HttpResponseMessage(HttpStatusCode.OK)
        );
        using var client = CreateClient(terminal);
        using var request = new HttpRequestMessage(new HttpMethod(method), "http://service.test/update");
        request.SetRetryCount(1);
        if (plexRequest)
            request.SetBufferJsonResponse();

        // Act
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            CancellationToken
        );

        // Assert
        response.StatusCode.ShouldBe(expectedRequests == 2 ? HttpStatusCode.OK : (HttpStatusCode)statusCode);
        terminal.RequestCount.ShouldBe(expectedRequests);
    }

    [Test]
    [Arguments("GET", 1, false, 2)]
    [Arguments("GET", 1, true, 2)]
    [Arguments("GET", 0, true, 1)]
    [Arguments("POST", 1, true, 1)]
    public async Task ShouldApplyAttemptTimeoutAndPublishCompletion(
        string method,
        int retries,
        bool alwaysStalls,
        int expectedRequests
    )
    {
        // Arrange
        var terminal = new StallingTerminalHandler(alwaysStalls);
        var clock = new RetryClock();
        using var client = new HttpMessageInvoker(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(new HttpMethod(method), "http://plex.test/identity");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromMilliseconds(100));
        request.SetRetryCount(retries);
        var progress = new List<HttpRequestRetryProgress>();
        request.SetRetryProgressCallback(progress.Add);

        // Act
        var pending = client.SendAsync(request, CancellationToken);
        var overall = await clock.NextTimerAsync(CancellationToken);
        overall.DueTime.ShouldBe(TimeSpan.FromMilliseconds(retries == 0 ? 100 : 400));
        var attempt = await clock.NextTimerAsync(CancellationToken);
        attempt.DueTime.ShouldBe(TimeSpan.FromMilliseconds(100));
        attempt.Advance(TimeSpan.FromMilliseconds(99));
        pending.IsCompleted.ShouldBeFalse();
        terminal.RequestCount.ShouldBe(1);
        attempt.Advance(TimeSpan.FromMilliseconds(1));

        if (expectedRequests == 2)
        {
            var backoff = await clock.NextTimerAsync(CancellationToken);
            backoff.DueTime.ShouldBe(TimeSpan.FromMilliseconds(200));
            backoff.Advance(backoff.DueTime);
            if (alwaysStalls)
            {
                var retry = await clock.NextTimerAsync(CancellationToken);
                retry.DueTime.ShouldBe(TimeSpan.FromMilliseconds(100));
                retry.Advance(retry.DueTime);
            }
        }

        if (alwaysStalls)
            await Should.ThrowAsync<Polly.Timeout.TimeoutRejectedException>(() =>
                pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken)
            );
        else
        {
            using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Assert
        terminal.RequestCount.ShouldBe(expectedRequests);
        progress.Count(item => item.Completed).ShouldBe(1);
        progress.Last().Completed.ShouldBeTrue();
        progress.Last().ConnectionSuccessful.ShouldBe(!alwaysStalls);
    }

    private sealed class StallingTerminalHandler : HttpMessageHandler
    {
        private readonly bool _alwaysStalls;
        public int RequestCount { get; private set; }

        public StallingTerminalHandler(bool alwaysStalls)
        {
            _alwaysStalls = alwaysStalls;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestCount++;
            if (RequestCount == 1 || _alwaysStalls)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private HttpClient CreateClient(HttpMessageHandler terminal)
    {
        var retryHandler = new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal };
        return new HttpClient(retryHandler);
    }

    private sealed class SequenceTerminalHandler(params Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        private int _requestCount;
        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var index = Interlocked.Increment(ref _requestCount) - 1;
            var response = responses[Math.Min(index, responses.Length - 1)]();
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private sealed class RetryBudgetClock : TimeProvider
    {
        private static readonly DateTimeOffset _epoch = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        private readonly RetryClock _timers;
        private long _ticks;
        private int _utcNowCalls;

        public RetryBudgetClock(RetryClock timers)
        {
            _timers = timers;
        }

        public int UtcNowCallCount => Volatile.Read(ref _utcNowCalls);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Volatile.Read(ref _ticks);

        public override DateTimeOffset GetUtcNow()
        {
            Interlocked.Increment(ref _utcNowCalls);
            return _epoch.AddTicks(Volatile.Read(ref _ticks));
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            _timers.CreateTimer(callback, state, dueTime, period);

        public Task<RetryClock.RetryTimer> NextTimerAsync(CancellationToken cancellationToken) =>
            _timers.NextTimerAsync(cancellationToken);

        public void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);
    }

    private sealed class MultiGatedTerminalHandler : HttpMessageHandler
    {
        private readonly Task[] _gates;
        private readonly Func<HttpResponseMessage>[] _responses;
        private int _requestCount;

        public MultiGatedTerminalHandler(Task[] gates, params Func<HttpResponseMessage>[] responses)
        {
            _gates = gates;
            _responses = responses;
        }

        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var index = Interlocked.Increment(ref _requestCount) - 1;
            if (index < _gates.Length)
                await _gates[index].WaitAsync(cancellationToken);
            var response = _responses[Math.Min(index, _responses.Length - 1)]();
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed class GatedTerminalHandler : HttpMessageHandler
    {
        private readonly Task _gate;
        private readonly Func<HttpResponseMessage>[] _responses;
        private int _requestCount;

        public GatedTerminalHandler(Task gate, params Func<HttpResponseMessage>[] responses)
        {
            _gate = gate;
            _responses = responses;
        }

        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var index = Interlocked.Increment(ref _requestCount) - 1;
            if (index == 0)
                await _gate.WaitAsync(cancellationToken);
            var response = _responses[Math.Min(index, _responses.Length - 1)]();
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed class CancellingTerminalHandler(CancellationTokenSource cancellation) : HttpMessageHandler
    {
        private int _requestCount;
        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _requestCount);
            await cancellation.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class PerHostTransientTerminalHandler : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, int> _requestCounts = new();

        public int RequestCount => _requestCounts.Values.Sum();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var host = request.RequestUri!.Host;
            var requestCount = _requestCounts.AddOrUpdate(host, 1, static (_, count) => count + 1);
            var statusCode = requestCount == 1 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK;
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(statusCode == HttpStatusCode.OK ? "success" : "retry"),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }

    private sealed class TrackingContent(string payload) : HttpContent
    {
        private readonly byte[] _payload = Encoding.UTF8.GetBytes(payload);

        public bool WasRead { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken
        )
        {
            WasRead = true;
            await stream.WriteAsync(_payload, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _payload.Length;
            return true;
        }
    }
}
