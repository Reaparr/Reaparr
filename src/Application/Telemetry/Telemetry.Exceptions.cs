using System.Text.RegularExpressions;
using PostHog.Api;

namespace Reaparr.Application;

public sealed partial class Telemetry
{
    /// <summary>
    /// Filters the SDK's enriched exception payload before serialization, without changing the original exception.
    /// </summary>
    public static CapturedEvent? SanitizeExceptionEvent(CapturedEvent capturedEvent)
    {
        if (capturedEvent.EventName != TelemetryProtocol.ExceptionEvent)
            return capturedEvent;

        var properties = capturedEvent.Properties;
        if (
            properties.GetValueOrDefault(TelemetryProtocol.ExceptionList)
            is not List<Dictionary<string, object>> { Count: > 0 } exceptions
        )
            return null;

        // The facade owns application properties. Strip sensitive fields added by the native SDK.
        properties.Remove("$exception_message");
        properties.Remove("$exception_personURL");
        if (properties.GetValueOrDefault(TelemetryProperty.CallerFile) is string callerFile)
            properties[TelemetryProperty.CallerFile] = SourceBasename(callerFile);

        foreach (var exception in exceptions)
        {
            if (exception.GetValueOrDefault("type") is not string type)
                return null;

            exception["value"] = type;
            if (
                exception.GetValueOrDefault("stacktrace") is Dictionary<string, object> stack
                && stack.GetValueOrDefault("frames") is List<Dictionary<string, object>> frames
            )
                frames.RemoveAll(frame => !SanitizeExceptionFrame(frame));
            else
                exception.Remove("stacktrace");
        }
        return capturedEvent;
    }

    private static bool SanitizeExceptionFrame(Dictionary<string, object> frame)
    {
        if (
            frame.GetValueOrDefault("module") is not string module
            || frame.GetValueOrDefault("function") is not string { Length: > 0 }
        )
            return false;

        frame.Remove("abs_path");
        frame.Remove("pre_context");
        frame.Remove("context_line");
        frame.Remove("post_context");
        // Keep the native call order across library boundaries. Closed generic types include assembly-qualified arguments.
        var arguments = module.IndexOf('[');
        if (arguments >= 0)
            frame["module"] = module[..arguments];
        frame["in_app"] = module.StartsWith("Reaparr.", StringComparison.Ordinal);
        if (frame.GetValueOrDefault("filename") is string file)
            frame["filename"] = SourceBasename(file);
        return true;
    }

    // PDBs can come from a different OS than the running application.
    private static string SourceBasename(string path) =>
        path[(Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1)..];

    // Text-only stacks can contain arbitrary messages, arguments and absolute paths. Keep only frame names.
    [GeneratedRegex(
        @"^[ \t]*at[ \t]+(?<method>[A-Za-z_][A-Za-z0-9_`+<>.]*\.[A-Za-z_<>][A-Za-z0-9_<>]*)\(",
        RegexOptions.Multiline,
        100
    )]
    private static partial Regex StackFrameName();

    private static void AddExceptionDiagnostics(Exception exception, Dictionary<string, object> properties)
    {
        properties[TelemetryProperty.HResult] = exception.HResult;
        // Bound work on shared and aggregate causes to the native SDK's exception limits.
        var remaining = 50;
        List<object>? traces = null;
        Visit(exception, 0);
        if (traces is not null)
            properties[TelemetryProperty.ExceptionStackTraces] = traces;

        void Visit(Exception current, int depth)
        {
            remaining--;
            if (current.TargetSite is null && current.StackTrace is { Length: > 0 } text)
            {
                var stack = string.Join(
                    '\n',
                    StackFrameName().Matches(text).Take(50).Select(match => match.Groups["method"].Value)
                );
                if (stack.Length > 0)
                    (traces ??= []).Add(new { type = current.GetType().FullName, stack_trace = stack });
            }

            switch (current)
            {
                case HttpRequestException request:
                    if (request.StatusCode is { } status)
                        properties.TryAdd(TelemetryProperty.HttpStatusCode, (int)status);
                    if (request.HttpRequestError != HttpRequestError.Unknown)
                        properties.TryAdd(TelemetryProperty.HttpRequestError, request.HttpRequestError.ToString());
                    break;
                case HttpIOException io when io.HttpRequestError != HttpRequestError.Unknown:
                    properties.TryAdd(TelemetryProperty.HttpRequestError, io.HttpRequestError.ToString());
                    break;
                case System.Net.Sockets.SocketException socket:
                    properties.TryAdd(TelemetryProperty.SocketError, socket.SocketErrorCode.ToString());
                    break;
                case JsonException json:
                    if (json.LineNumber is { } line)
                        properties.TryAdd(TelemetryProperty.JsonLine, line);
                    if (json.BytePositionInLine is { } position)
                        properties.TryAdd(TelemetryProperty.JsonBytePosition, position);
                    break;
            }

            if (depth >= 4 || remaining == 0)
                return;
            if (current is AggregateException aggregate)
            {
                foreach (var cause in aggregate.InnerExceptions)
                {
                    Visit(cause, depth + 1);
                    if (remaining == 0)
                        break;
                }
            }
            else if (current.InnerException is { } inner)
                Visit(inner, depth + 1);
        }
    }
}
