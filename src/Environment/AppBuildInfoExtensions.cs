namespace Reaparr.Environment;

public static class AppBuildInfoExtensions
{
    private static readonly string[] _hostPlatforms =
    [
        "unraid",
        "umbrelos",
        "synology",
        "truenas",
        "casaos",
        "zimaos",
        "linux",
        "windows",
        "macos",
    ];

    public static (string Platform, string Source) GetHostPlatform(this IAppBuildInfo build, IAppRuntimeInfo runtime)
    {
        var configured = runtime.ConfiguredHostPlatform?.Trim();
        if (configured is not null)
            foreach (var platform in _hostPlatforms)
                if (platform.Equals(configured, StringComparison.OrdinalIgnoreCase))
                    return (platform, "configured");

        if (build.IsDesktopMode)
            return build.CurrentOS switch
            {
                OperatingSystemPlatform.Linux => ("linux", "detected"),
                OperatingSystemPlatform.Windows => ("windows", "detected"),
                OperatingSystemPlatform.Osx => ("macos", "detected"),
                _ => ("unknown", "unknown"),
            };

        return runtime.IsUnraidHost ? ("unraid", "detected") : ("unknown", "unknown");
    }

    public static string GetReleaseChannel(this IAppBuildInfo build) =>
        build.InformationalVersion == "9.9.9-dev"
        || build.InformationalVersion.StartsWith("9.9.9-dev.", StringComparison.Ordinal)
            ? "local"
        : build.IsDevRelease ? "dev"
        : "stable";
}
