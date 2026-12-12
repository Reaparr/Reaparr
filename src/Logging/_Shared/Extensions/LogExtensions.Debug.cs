using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;

namespace Reaparr.Logging;

public static partial class LogExtensions
{
    private static readonly ConcurrentDictionary<Type, bool> _destructureCache = new();

    private static ILogger WithEndpoint(this ILogger log, HttpRequest request) =>
        log.ForContext("EndpointPath", $"{request.Scheme}://{request.Host}{request.Path}");

    public static void VerboseApiCall(this ILogger log, HttpContext context, object? request = null)
    {
        if (!log.IsLogLevelVerbose())
            return;

        var http = context.Request;
        log = log.WithEndpoint(http);
        if (http.Query.Count > 0)
            log = log.ForContext("Query", http.Query);

        if (request is null)
            log.Verbose("{Method}: {RequestPath}", http.Method, http.Path.Value);
        else if (ShouldDestructureRequest(request))
            log.Verbose("{Method}: {RequestPath} with {@Request}", http.Method, http.Path.Value, request);
        else
            log.Verbose(
                "{Method}: {RequestPath} with {RequestType}",
                http.Method,
                http.Path.Value,
                request.GetType().Name
            );
    }

    public static void DebugApiCall(this ILogger log, HttpContext context, object? request = null)
    {
        if (!log.IsLogLevelDebug())
            return;

        var http = context.Request;
        log = log.WithEndpoint(http);
        if (request is null)
        {
            if (http.Query.Count > 0)
                log = log.ForContext("Query", http.Query);
            log.Debug("{Method}: {RequestPath}", http.Method, http.Path.Value);
        }
        else if (ShouldDestructureRequest(request))
            log.Debug("{Method}: {RequestPath} with {@Request}", http.Method, http.Path.Value, request);
        else
            log.Debug(
                "{Method}: {RequestPath} with {RequestType}",
                http.Method,
                http.Path.Value,
                request.GetType().Name
            );
    }

    /// <summary>
    /// Why this exists:
    /// Serilog destructuring can aggressively traverse object graphs. For request DTOs that contain
    /// upload abstractions (IFormFile), streams, ASP.NET request/response objects, or dynamic proxies,
    /// this can become extremely expensive and can appear as a hang in tests.
    /// In those cases we log the request type only instead of destructuring the entire payload.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    private static bool ShouldDestructureRequest(object request)
    {
        var requestType = request.GetType();
        return _destructureCache.GetOrAdd(requestType, static t =>
        {
            // Moq/Castle proxy types frequently include deep/cyclic members and are unsafe to destructure.
            if (string.Equals(t.Assembly.GetName().Name, "DynamicProxyGenAssembly2", StringComparison.Ordinal))
                return false;

            if (t.Namespace?.StartsWith("Castle.Proxies", StringComparison.Ordinal) == true)
                return false;

            return !IsPotentiallyUnsafeForDestructuring(t, []);
        });
    }

    private static bool IsPotentiallyUnsafeForDestructuring(Type type, HashSet<Type> visitedTypes)
    {
        if (!visitedTypes.Add(type))
            return false;

        if (typeof(IFormFile).IsAssignableFrom(type))
            return true;

        if (typeof(IFormFileCollection).IsAssignableFrom(type))
            return true;

        if (typeof(IFormCollection).IsAssignableFrom(type))
            return true;

        if (typeof(Stream).IsAssignableFrom(type))
            return true;

        if (typeof(HttpContext).IsAssignableFrom(type))
            return true;

        if (typeof(HttpRequest).IsAssignableFrom(type))
            return true;

        if (typeof(HttpResponse).IsAssignableFrom(type))
            return true;

        if (type == typeof(byte[]))
            return true;

        if (type.IsArray)
            return IsPotentiallyUnsafeForDestructuring(type.GetElementType()!, visitedTypes);

        if (type.IsGenericType)
        {
            var genericArguments = type.GetGenericArguments();
            foreach (var genericArgument in genericArguments)
            {
                if (IsPotentiallyUnsafeForDestructuring(genericArgument, visitedTypes))
                    return true;
            }
        }

        var properties = type.GetProperties();

        foreach (var property in properties)
        {
            var propertyType = property.PropertyType;

            if (IsPotentiallyUnsafeForDestructuring(propertyType, visitedTypes))
                return true;
        }

        return false;
    }

    // This adapter intentionally forwards and renders caller-supplied Serilog templates.
    // ReSharper disable TemplateIsNotCompileTimeConstantProblem
    [MessageTemplateFormatMethod("messageTemplate")]
    public static string DebugMsg(this ILogger log, string messageTemplate, params object[] args)
    {
        log.Debug(messageTemplate, args);
        return log.RenderMessage(messageTemplate, args);
    }
}
