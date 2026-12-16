using Microsoft.AspNetCore.SignalR;
using Reaparr.SignalR;
using Serilog.Core;
using Serilog.Events;

namespace Reaparr.AppHost.UnitTests;

public class SignalRDisconnectUnitTests
{
    [Test]
    [Arguments(nameof(DownloadHub))]
    [Arguments(nameof(LogHub))]
    [Arguments(nameof(NotificationHub))]
    [Arguments(nameof(ProgressHub))]
    public async Task ShouldLogOnlyUnexpectedDisconnectsAsErrors(string hubName)
    {
        // Arrange
        const string timeout = "Client hasn't sent a message/ping within the configured ClientTimeoutInterval.";
        var sink = new DisconnectSink();
        await using var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(sink).CreateLogger();
        using Hub hub = hubName switch
        {
            nameof(DownloadHub) => new DownloadHub(logger),
            nameof(LogHub) => new LogHub(logger),
            nameof(NotificationHub) => new NotificationHub(logger),
            nameof(ProgressHub) => new ProgressHub(logger),
            _ => throw new ArgumentOutOfRangeException(nameof(hubName)),
        };
        hub.Context = Mock.Of<HubCallerContext>(x => x.ConnectionId == "client-1");
        var cancellation = new OperationCanceledException("Server operation cancelled");
        var failure = new InvalidOperationException(timeout);

        // Act
        await hub.OnDisconnectedAsync(null);
        await hub.OnDisconnectedAsync(new OperationCanceledException(timeout));
        await hub.OnDisconnectedAsync(cancellation);
        await hub.OnDisconnectedAsync(failure);

        // Assert
        sink.Events.Select(x => x.Level)
            .ShouldBe([LogEventLevel.Debug, LogEventLevel.Debug, LogEventLevel.Error, LogEventLevel.Error]);
        sink.Events[1].RenderMessage().ShouldContain(hubName);
        sink.Events[1].RenderMessage().ShouldContain("client-1");
        sink.Events[1].Exception.ShouldBeNull();
        sink.Events[2].Exception.ShouldBeSameAs(cancellation);
        sink.Events[3].Exception.ShouldBeSameAs(failure);
    }

    private sealed class DisconnectSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
