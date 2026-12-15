namespace Reaparr.Environment;

public static class AppBuildInfoExtensions
{
    public static string GetReleaseChannel(this IAppBuildInfo build) =>
        build.InformationalVersion == "9.9.9-dev"
        || build.InformationalVersion.StartsWith("9.9.9-dev.", StringComparison.Ordinal)
            ? "local"
        : build.IsDevRelease ? "dev"
        : "stable";
}
