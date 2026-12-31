using System.Diagnostics;
using System.Globalization;
using OpenTelemetry.Trace;
using Reaparr.Application.Contracts;
using Velopack;

namespace Reaparr.AppHost;

/// <summary>
///  The main class entry point for the application.
/// </summary>
public class Program
{
    private static readonly AppRuntimeInfo _appRuntimeInfo;
    private static readonly AppBuildInfo _appBuildInfo;
    private static PathProvider? _pathProvider;
    private static DesktopStartupFailureDialog? _failureDialog;

    static Program()
    {
        // Program type initialization runs before Main, so configure backend culture before constructing startup metadata.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        _appRuntimeInfo = new AppRuntimeInfo();
        _appBuildInfo = new AppBuildInfo();
    }

    // ReSharper disable once InconsistentNaming
    private static Serilog.ILogger _log => Log.ForContext<Program>();

    /// <summary>
    ///  The main method entry point for the application.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the application.</param>
    [STAThread]
    public static async Task Main(string[] args)
    {
        if (args is ["--export-internal-openapi", ..])
        {
            var path = args.Length switch
            {
                1 => Path.Combine("obj", "openapi", "internal.json"),
                2 => args[1],
                _ => throw new ArgumentException("Usage: --export-internal-openapi [output.json]", nameof(args)),
            };
            await using var exportApp = BuildApplication([], new LogBufferService());
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await using var output = File.Create(path);
            await exportApp.ExportInternalOpenApiAsync(output, CancellationToken.None);
            return;
        }

        FluentResultConfiguration.Setup();

        _pathProvider = new PathProvider(_appBuildInfo, _appRuntimeInfo);
        var logBuffer = new LogBufferService();
        using var signalRLogConfig = new SignalRLogConfig(_appRuntimeInfo, _pathProvider, logBuffer, _appBuildInfo);
        _failureDialog = new DesktopStartupFailureDialog(_appBuildInfo, _pathProvider, logBuffer);

        // Skip logger setup in integration test mode to preserve test logger
        if (!_appRuntimeInfo.IsIntegrationTestMode)
            LogFactory.SetupLogging(signalRLogConfig, _appRuntimeInfo, _appRuntimeInfo.LogLevel);

        // This should be run at the very start before anything is initiated
        var velopackResult = Result.Try(() => VelopackApp.Build().Run());
        if (velopackResult.IsFailed)
        {
            ExitAfterFailure(FailedToStart(velopackResult));
            return;
        }

        _log.Here().Information("Initiating Reaparr boot process");

        _log.Here()
            .Information(
                "Starting Reaparr {Version} ({Channel}) in {RuntimeMode} mode on {CurrentOS} ({RuntimeIdentifier})",
                _appBuildInfo.InformationalVersion,
                _appBuildInfo.IsDevRelease ? "DEVELOPMENT" : "STABLE",
                _appBuildInfo.RuntimeMode,
                _appBuildInfo.CurrentOS,
                _appBuildInfo.RuntimeIdentifier
            );
        try
        {
            AppExtensions.LogIdentity(_appBuildInfo, _appRuntimeInfo);

            await using var app = BuildApplication(args, logBuffer);

            if (!_appRuntimeInfo.IsIntegrationTestMode)
            {
                signalRLogConfig.AttachSignalR(app, LogFactory.MinimumLogLevel);
                signalRLogConfig.AttachTelemetry(app.Services.GetRequiredService<ITelemetry>());
            }

            var applicationResult = await RunApplicationAsync(app, _appBuildInfo, _appRuntimeInfo);
            if (applicationResult.IsFailed)
                ExitAfterFailure(applicationResult);
        }
        catch (Exception e)
        {
            _log.Here().Fatal("Reaparr crashed due to an exception!");
            ExitAfterFailure(FailedToStart(Result.Fail(new ExceptionalError(e))));
        }
        finally
        {
            // Ensure to flush and stop internal timers/threads before application-exit (Avoid segmentation fault on Linux)
            LogFactory.CloseAndFlush();
        }
    }

    private static WebApplication BuildApplication(string[] args, ILogBufferService logBuffer)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Host.ConfigureAutofacBuilder(logBuffer);
        builder.Services.ConfigureServices(builder.Environment, _appRuntimeInfo, _appBuildInfo);
        return builder.Build();
    }

    internal static async Task<Result> RunApplicationAsync(
        WebApplication app,
        IAppBuildInfo appBuildInfo,
        IAppRuntimeInfo appRuntimeInfo,
        CancellationToken cancellationToken = default
    )
    {
        var isDesktopProcess = appBuildInfo.IsDesktopMode && !appRuntimeInfo.IsIntegrationTestMode;
        if (isDesktopProcess)
        {
            var coordinator = app.Services.GetRequiredService<IDesktopSingleInstanceCoordinator>();
            if (!coordinator.TryAcquirePrimaryOwnership())
            {
                _log.Here().Debug("Signaling the existing Reaparr desktop instance");
                var signal = await coordinator.SignalPrimaryInstanceAsync(cancellationToken);
                return signal.IsFailed ? FailedToStart(signal) : signal;
            }
        }

        // The hosted service normally activates the provider after configuration and database recovery.
        var tracer = app.Services.GetService<TracerProvider>();
        using (
            var startup = tracer is null
                ? null
                : app.Services.GetRequiredService<ActivitySource>().StartActivity(nameof(TelemetryActivity.Startup))
        )
        {
            var initialization = await Result.Try(async Task<Result> () =>
            {
                var config = app.SetupConfigFile();
                if (config.IsFailed)
                    return config;

                // A failed settings load leaves defaults in memory, not a confirmed reporting preference.
                startup?.SetCustomProperty(TelemetryProtocol.StartupSettingsLoaded, true);
                return await app.SetupDatabase();
            });
            if (initialization.IsFailed)
            {
                startup?.SetStatus(ActivityStatusCode.Error);
                FailedToStart(initialization);
                startup?.Stop();
                // Environment.Exit bypasses provider disposal when the host never starts.
                tracer?.ForceFlush(5000);
                return initialization;
            }
        }

        app.ApplyForwardedHeaders();
        app.ConfigureApplication(app.Environment, appBuildInfo, appRuntimeInfo);

        if (isDesktopProcess)
        {
            var desktop = await RunDesktopLifecycleAsync(app, cancellationToken: cancellationToken);
            return desktop.IsFailed ? FailedToStart(desktop) : desktop;
        }

        await app.RunAsync(cancellationToken);
        return Result.Ok();
    }

    internal static async Task<Result> RunDesktopLifecycleAsync(
        WebApplication app,
        Action<Uri>? openBrowser = null,
        CancellationToken cancellationToken = default
    )
    {
        var services = app.Services;
        var singleInstanceCoordinator = services.GetRequiredService<IDesktopSingleInstanceCoordinator>();

        await app.StartAsync(cancellationToken);
        // Observe host shutdown before entering the blocking native window loop.
        var hostShutdownTask = app.WaitForShutdownAsync(cancellationToken);
        try
        {
            var appRuntimeInfo = services.GetRequiredService<IAppRuntimeInfo>();
            if (appRuntimeInfo.IsDesktopEmbeddedDisabled)
            {
                var browserResult = StartBrowserOnlyMode(
                    ResolveBrowserUri(app.Urls, appRuntimeInfo),
                    singleInstanceCoordinator,
                    openBrowser,
                    cancellationToken
                );
                if (browserResult.IsFailed)
                    return browserResult;

                await hostShutdownTask;
                return Result.Ok();
            }

            _log.Here().Debug("Starting the Reaparr desktop single-instance listener");
            var desktopMode = services.GetRequiredService<IDesktopMode>();
            var listenerResult = singleInstanceCoordinator.StartListener(
                ct =>
                {
                    _log.Here().Debug("Showing the Reaparr desktop window");
                    return desktopMode.ShowMainWindowAsync(ct);
                },
                cancellationToken
            );
            if (listenerResult.IsFailed)
                return listenerResult;

            var desktopModeResult = await desktopMode.StartAsync(cancellationToken);
            if (desktopModeResult.IsFailed)
                return desktopModeResult;

            await desktopMode.WaitForExitAsync(cancellationToken);
            return Result.Ok();
        }
        finally
        {
            app.Lifetime.StopApplication();
            await hostShutdownTask;
        }
    }

    private static Result StartBrowserOnlyMode(
        Uri browserUri,
        IDesktopSingleInstanceCoordinator coordinator,
        Action<Uri>? openBrowser,
        CancellationToken cancellationToken
    )
    {
        _log.Here()
            .Warning(
                "Embedded desktop window mode disabled via {EnvVar}. Launching browser-only mode at {Uri}",
                EnvKeys.DesktopEmbeddedDisabled,
                browserUri
            );

        openBrowser ??= static uri => Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        var listenerResult = coordinator.StartListener(
            _ =>
            {
                openBrowser(browserUri);
                return Task.FromResult(Result.Ok());
            },
            cancellationToken
        );
        if (listenerResult.IsFailed)
            return listenerResult;

        openBrowser(browserUri);
        return Result.Ok();
    }

    internal static Uri ResolveBrowserUri(IEnumerable<string> serverAddresses, IAppRuntimeInfo appRuntimeInfo)
    {
        if (appRuntimeInfo.IsDevelopmentEnvironment)
            return new Uri("http://localhost:3000/");

        var serverAddress = serverAddresses.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(serverAddress))
            return new Uri($"http://localhost:{appRuntimeInfo.AppPort}/");

        var uri = new Uri(serverAddress);
        if (uri.Host is "0.0.0.0" or "::" or "[::]")
            return new UriBuilder(uri) { Host = "localhost" }.Uri;

        return uri;
    }

    private static Result FailedToStart(Result result)
    {
        _log.Here().Fatal("Reaparr failed to start!");
        return result.LogFatal();
    }

    private static void ExitAfterFailure(Result result)
    {
        LogFactory.CloseAndFlush();

        if (_appBuildInfo.IsDesktopMode && !_appRuntimeInfo.IsIntegrationTestMode)
        {
            try
            {
                _failureDialog?.Show(result);
                _failureDialog = null;
            }
            catch (Exception dialogException)
            {
                _log.Here().Error(dialogException, "Failed to show startup failure dialog");
            }
        }

        // ReSharper disable once LogMessageIsSentenceProblem
        _log.Here().Fatal("Reaparr has been shutdown! R.I.P.");

        if (!_appRuntimeInfo.IsIntegrationTestMode)
            System.Environment.Exit(1);
    }
}
