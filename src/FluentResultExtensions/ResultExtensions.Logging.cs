// ReSharper disable All
// ReSharper disable TemplateIsNotCompileTimeConstant

using System.Runtime.CompilerServices;
using Serilog.Core;
using Serilog.Events;

namespace Reaparr.FluentResultExtensions;

/// <summary>
/// Part of the <see cref="ResultExtensions"/> class - Logging related functionality.
/// </summary>
public static partial class ResultExtensions
{
    #region Implementations

    [MessageTemplateFormatMethod("messageTemplate")]
    private static void LogByType(
        LogEventLevel logLevel,
        string messageTemplate,
        Exception? e,
        string memberName = "",
        string sourceFilePath = "",
        int sourceLineNumber = 0
    )
    {
        switch (logLevel)
        {
            case LogEventLevel.Verbose:
                _log.Here(sourceFilePath, memberName, sourceLineNumber)
                    .Verbose(messageTemplate, memberName, sourceFilePath, sourceLineNumber);
                break;
            case LogEventLevel.Debug:
                _log.Here(sourceFilePath, memberName, sourceLineNumber)
                    .Debug(messageTemplate, memberName, sourceFilePath, sourceLineNumber);
                break;
            case LogEventLevel.Information:
                _log.Here(sourceFilePath, memberName, sourceLineNumber)
                    .Information(messageTemplate, memberName, sourceFilePath, sourceLineNumber);
                break;
            case LogEventLevel.Warning:
                _log.Here(sourceFilePath, memberName, sourceLineNumber)
                    .Warning(e, messageTemplate, memberName, sourceFilePath, sourceLineNumber);
                break;
            case LogEventLevel.Error:
                _log.Here(sourceFilePath, memberName, sourceLineNumber)
                    .Error(e, messageTemplate, memberName, sourceFilePath, sourceLineNumber);
                break;
            case LogEventLevel.Fatal:
                _log.Here(sourceFilePath, memberName, sourceLineNumber)
                    .Fatal(e, messageTemplate, memberName, sourceFilePath, sourceLineNumber);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(logLevel), logLevel, null);
        }
    }

    private static Result<T> LogResult<T>(
        this Result<T> result,
        LogEventLevel logLevel,
        string memberName = "",
        string sourceFilePath = "",
        int sourceLineNumber = 0
    )
    {
        result.ToResult().LogReasons(logLevel, memberName, sourceFilePath, sourceLineNumber);

        return result;
    }

    private static Result LogResult(
        this Result result,
        LogEventLevel logLevel,
        string memberName = "",
        string sourceFilePath = "",
        int sourceLineNumber = 0
    )
    {
        result.LogReasons(logLevel, memberName, sourceFilePath, sourceLineNumber);

        return result;
    }

    public static void LogResultBase(
        this ResultBase result,
        LogEventLevel logLevel,
        string memberName = "",
        string sourceFilePath = "",
        int sourceLineNumber = 0
    )
    {
        result.LogReasons(logLevel, memberName, sourceFilePath, sourceLineNumber);
    }

    private static void LogReasons(
        this ResultBase result,
        LogEventLevel logLevel,
        string memberName = "",
        string sourceFilePath = "",
        int sourceLineNumber = 0
    )
    {
        foreach (var success in result.Successes)
            LogByType(logLevel, success.ToLogString(), null, memberName, sourceFilePath, sourceLineNumber);

        foreach (var error in result.Errors)
        {
            var exception = (error as IExceptionalError)?.Exception;
            var level = logLevel;
            if (
                level == LogEventLevel.Error
                && (
                    error is PlexServerOfflineError
                    || exception is OperationCanceledException
                    || error.Metadata.TryGetValue(StatusCodeName, out var status)
                        && status is HttpCodes.Status408RequestTimeout or HttpCodes.Status504GatewayTimeout
                )
            )
                level = LogEventLevel.Warning;

            LogByType(level, error.ToLogString(), exception, memberName, sourceFilePath, sourceLineNumber);
        }
    }

    private static string ToLogString(this IError error)
    {
        var msg = ((IReason)error).ToLogString();
        foreach (var reason in error.Reasons)
            msg += $"{System.Environment.NewLine} {Delimiter(1)} {reason.ToLogString(2)}";

        return msg;
    }

    private static string ToLogString(this IReason reason, int level = 1)
    {
        var msg = reason.Message;

        if (reason.Metadata.Any())
        {
            msg += $"{System.Environment.NewLine} {Delimiter(level)} Metadata:";
            foreach (var entry in reason.Metadata)
                msg += $"{System.Environment.NewLine} {Delimiter(level + 1)} {entry.Key} - {entry.Value}";
        }

        return msg;
    }

    private static string Delimiter(int level)
    {
        var delimiter = string.Empty;
        for (var i = 0; i < level; i++)
            delimiter += "-";

        return delimiter;
    }

    #endregion

    #region Result Signatures

    /// <summary>
    /// Logs failed results, treating cancellation and request timeout reasons as warnings.
    /// </summary>
    public static Result LogIfFailed(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    )
    {
        if (result.IsFailed)
            result.LogReasons(LogEventLevel.Error, memberName, sourceFilePath, sourceLineNumber);

        return result;
    }

    /// <summary>
    /// Log the result only when it is successful. It will log on information level if successful.
    /// </summary>
    public static Result LogIfSuccess(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    )
    {
        if (result.IsSuccess)
            result.LogInformation(memberName, sourceFilePath, sourceLineNumber);

        return result;
    }

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Verbose().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <returns>The result unchanged.</returns>
    public static Result LogVerbose(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Verbose, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Debug().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <returns>The result unchanged.</returns>
    public static Result LogDebug(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Debug, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Information().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <returns>The result unchanged.</returns>
    public static Result LogInformation(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Information, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Warning().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <returns>The result unchanged.</returns>
    public static Result LogWarning(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Warning, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Error().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <returns>The result unchanged.</returns>
    public static Result LogError(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Error, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Fatal().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <returns>The result unchanged.</returns>
    public static Result LogFatal(
        this Result result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Fatal, memberName, sourceFilePath, sourceLineNumber);

    #endregion

    #region Result<T> Signatures

    /// <summary>
    /// Logs failed results, treating cancellation and request timeout reasons as warnings.
    /// </summary>
    public static Result<T> LogIfFailed<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    )
    {
        if (result.IsFailed)
            result.LogReasons(LogEventLevel.Error, memberName, sourceFilePath, sourceLineNumber);

        return result;
    }

    /// <summary>
    /// Log the result only when it is successful. It will log on information level if successful.
    /// </summary>
    public static Result<T> LogIfSuccess<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    )
    {
        if (result.IsSuccess)
            result.LogInformation(memberName, sourceFilePath, sourceLineNumber);

        return result;
    }

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Verbose().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <typeparam name="T">The result type.</typeparam>
    /// <returns>The result unchanged.</returns>
    public static Result<T> LogVerbose<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Verbose, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Debug().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <typeparam name="T">The result type.</typeparam>
    /// <returns>The result unchanged.</returns>
    public static Result<T> LogDebug<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Debug, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Information().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <typeparam name="T">The result type.</typeparam>
    /// <returns>The result unchanged.</returns>
    public static Result<T> LogInformation<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Information, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Warning().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <typeparam name="T">The result type.</typeparam>
    /// <returns>The result unchanged.</returns>
    public static Result<T> LogWarning<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Warning, memberName, sourceFilePath, sourceLineNumber);

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Error().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <typeparam name="T">The result type.</typeparam>
    /// <returns>The result unchanged.</returns>
    public static Result LogError<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Error, memberName, sourceFilePath, sourceLineNumber).ToResult();

    /// <summary>
    /// Logs all nested reasons and metadata on Log.Fatal().
    /// </summary>
    /// <param name="result">The result to use for logging.</param>
    /// <param name="memberName">The function name where the result happened.</param>
    /// <param name="sourceFilePath">The path to the source.</param>
    /// <param name="sourceLineNumber">This is automatically passed by the Caller Information and should not be filled in.</param>
    /// <typeparam name="T">The result type.</typeparam>
    /// <returns>The result unchanged.</returns>
    public static Result LogFatal<T>(
        this Result<T> result,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string sourceFilePath = "",
        [CallerLineNumber] int sourceLineNumber = 0
    ) => result.LogResult(LogEventLevel.Fatal, memberName, sourceFilePath, sourceLineNumber).ToResult();

    #endregion
}
