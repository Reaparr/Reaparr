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
    [Arguments("/library", true, LogEventLevel.Debug)]
    [Arguments("/library", false, LogEventLevel.Warning)]
    [Arguments("/identity", false, LogEventLevel.Warning)]
    public async Task ShouldLogOneRetryOutcomeWithoutQueryCredentials(
        string path,
        bool recovers,
        LogEventLevel expected
    )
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
        using var client = new HttpClient(new DefaultHttpClientRetryHandler(logger) { InnerHandler = terminal });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://plex.test{path}?token=private-value");
        request.SetRetryCount(1);
        request.SetBufferJsonResponse();

        // Act
        using var response = await client.SendAsync(request, CancellationToken);

        // Assert
        response.IsSuccessStatusCode.ShouldBe(recovers);
        var events = TestCorrelator.GetLogEventsFromContextId(capture.Id).ToArray();
        events.Select(entry => entry.Level).ShouldBe([LogEventLevel.Verbose, expected]);
        events[1].GetStringProperty("RequestUri").ShouldBe($"http://plex.test{path}?token=private-value");
        events[1].GetIntProperty("AttemptCount").ShouldBe(2);
        events[1].GetIntProperty("RetryCount").ShouldBe(1);
        events[1].GetIntProperty("StatusCode").ShouldBe((int)response.StatusCode);
        events[1]
            .Properties["ElapsedMilliseconds"]
            .ShouldBeOfType<ScalarValue>()
            .Value.ShouldBeOfType<double>()
            .ShouldBeGreaterThan(0);
        foreach (var entry in events)
            entry.RenderMessage().ShouldNotContain("private-value");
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
        using var client = new HttpClient(
            new DefaultHttpClientRetryHandler(Log) { InnerHandler = terminal, RetryTimeProvider = clock }
        );
        using var request = new HttpRequestMessage(new HttpMethod(method), "http://plex.test/identity");
        request.SetBufferJsonResponse();
        request.SetPlexAttemptTimeout(TimeSpan.FromMilliseconds(100));
        request.SetRetryCount(retries);
        var progress = new List<HttpRequestRetryProgress>();
        request.SetRetryProgressCallback(progress.Add);

        // Act
        var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, CancellationToken);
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
