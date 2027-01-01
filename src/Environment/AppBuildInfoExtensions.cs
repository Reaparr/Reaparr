namespace Reaparr.Environment;

public static class AppBuildInfoExtensions
{
    private enum HostPlatform
    {
        Unraid,
        UmbrelOS,
        Synology,
        TrueNAS,
        CasaOS,
        ZimaOS,
        Linux,
        Windows,
        MacOS,
    }

    private static readonly string[] _hostPlatforms = Enum.GetNames<HostPlatform>();

    public static (string Platform, string Source) GetHostPlatform(this IAppBuildInfo build, IAppRuntimeInfo runtime)
    {
        var configured = runtime.ConfiguredHostPlatform?.Trim();
        if (configured is not null && _hostPlatforms.Contains(configured, StringComparer.OrdinalIgnoreCase))
            return (configured.ToLowerInvariant(), "configured");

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
