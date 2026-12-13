using Serilog.Filters;
using Serilog.Sinks.Console.LogThemes;
using Serilog.Templates;

namespace Reaparr.Logging;

public class SlimLogConfig
{
    public static string FileName => "LogFileName";

    public static string FilePath => "LogFilePath";

    public static string MethodName => "LogMethodName";

    public static string LineNumber => "LogLineNumber";

    public static string SourceContext => nameof(SourceContext);

    private static readonly string _templateText =
        "{@t:HH:mm:ss} [{@l}] "
        + $"{{#if {FileName} is not null}}"
        + $"[{{{FileName}}}:{{{LineNumber}}}.{{{MethodName}}}()]"
        + "{#else}"
        + "[{SourceContext}]"
        + "{#end} => {@m}\n{@x}\n"
        + "{#if Exception is not null}\n{@x}\n{#end}";

    // Keep interactive console/debug output colorized, but leave redirected CI/test output plain text.
    protected static readonly ExpressionTemplate ConsoleTemplate = new(
        _templateText,
        theme: LogThemes.SystemColored.ToTemplateTheme()
    );

    protected static readonly ExpressionTemplate FileTemplate = new(_templateText);

    /// <summary>
    /// Interactive sinks (Console/Debug) are useful for local development but noisy in tests/CI.
    /// Derived log configs can disable them while still reusing shared level/filter configuration.
    /// </summary>
    protected virtual bool UseInteractiveSinks => true;

    protected virtual LoggerConfiguration GetBaseConfiguration(LogEventLevel minimumLogLevel = LogEventLevel.Debug)
    {
        var config = new LoggerConfiguration()
            .MinimumLevel.Is(minimumLogLevel)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("Quartz", LogEventLevel.Warning)
            // These filters: No XML encryptor configured. Key {*} may be persisted to storage in unencrypted form.
            // This can be ignored because we use proper auth: https://github.com/dotnet/aspnetcore/issues/3309#issuecomment-404246838
            .Filter.ByExcluding(Matching.FromSource("Microsoft.AspNetCore.DataProtection.KeyManagement.XmlKeyManager"))
            .Enrich.FromLogContext();

        if (UseInteractiveSinks)
        {
            var template = Console.IsOutputRedirected ? FileTemplate : ConsoleTemplate;
            config = config.WriteTo.Debug(template).WriteTo.Console(template);
        }

        return config;
    }

    public virtual Logger GetLogger(LogEventLevel minimumLogLevel = LogEventLevel.Debug) =>
        GetBaseConfiguration(minimumLogLevel).CreateLogger();
}
