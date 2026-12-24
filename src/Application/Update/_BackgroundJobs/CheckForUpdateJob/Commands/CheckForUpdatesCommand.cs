using System.Net;
using Semver;

namespace Reaparr.Application;

/// <summary>
/// Checks whether an application update is available via Velopack or the GitHub fallback.
/// </summary>
public record CheckForUpdatesCommand : ICommand<Result<AppUpdateCheckResult>>;

public class CheckForUpdatesCommandValidator : AbstractValidator<CheckForUpdatesCommand>
{
    public CheckForUpdatesCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class CheckForUpdatesCommandHandler : ICommandHandler<CheckForUpdatesCommand, Result<AppUpdateCheckResult>>
{
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly IAppBuildInfo _appBuildInfo;
    private readonly UpdateManager _velopackManager;

    private AppUpdateCheckResult NoUpdate() =>
        new()
        {
            IsUpdateAvailable = false,
            NewestVersion = _appBuildInfo.InformationalVersion,
            CurrentVersion = _appBuildInfo.InformationalVersion,
            ReleaseNotes = [],
        };

    private static IReadOnlyList<ReleaseNote> FilterReleaseNotes(
        IReadOnlyList<ReleaseNote> releaseNotes,
        string targetVersion
    )
    {
        if (!TryParseSemVersion(targetVersion, out var parsedTargetVersion))
            return [];

        return releaseNotes
            .Where(x =>
                TryParseSemVersion(x.Version, out var parsedVersion)
                && parsedVersion.ComparePrecedenceTo(parsedTargetVersion) <= 0
            )
            .ToList();
    }

    private static bool TryParseSemVersion(string version, out SemVersion semVersion)
    {
        var success = SemVersion.TryParse(version.TrimStart('v'), SemVersionStyles.Any, out var parsedVersion);
        semVersion = parsedVersion ?? new SemVersion(0);
        return success;
    }

    public CheckForUpdatesCommandHandler(
        ILogger log,
        ICommandExecutor commandExecutor,
        IAppBuildInfo appBuildInfo,
        UpdateManager velopackManager
    )
    {
        _log = log.ForContext<CheckForUpdatesCommandHandler>();
        _commandExecutor = commandExecutor;
        _appBuildInfo = appBuildInfo;
        _velopackManager = velopackManager;
    }

    public async Task<Result<AppUpdateCheckResult>> ExecuteAsync(
        CheckForUpdatesCommand command,
        CancellationToken cancellationToken
    )
    {
        // Desktop mode
        if (_appBuildInfo.IsDesktopMode)
        {
            var isInstalled = _velopackManager.IsInstalled;
            var appId = _velopackManager.AppId;
            var currentVersion = _velopackManager.CurrentVersion;

            if (!isInstalled)
            {
                _log.Here()
                    .Information(
                        "Skipping update check because the application is not installed; AppId: {AppId}; VelopackCurrentVersion: {VelopackCurrentVersion}; BuildInformationalVersion: {InformationalVersion}; DesktopMode: {IsDesktopMode}",
                        appId,
                        currentVersion,
                        _appBuildInfo.InformationalVersion,
                        _appBuildInfo.IsDesktopMode
                    );
                return Result.Ok(NoUpdate());
            }

            _log.Here()
                .Information(
                    "Checking for Velopack updates for {AppId}; Installed: {IsInstalled}; VelopackCurrentVersion: {VelopackCurrentVersion}; BuildInformationalVersion: {InformationalVersion}; DesktopMode: {IsDesktopMode}",
                    appId,
                    isInstalled,
                    currentVersion,
                    _appBuildInfo.InformationalVersion,
                    _appBuildInfo.IsDesktopMode
                );

            var updateResult = await Result.Try(() => _velopackManager.CheckForUpdatesAsync());
            if (updateResult.IsFailed)
            {
                if (
                    updateResult.Errors[0] is ExceptionalError { Exception: HttpRequestException http }
                    && (
                        http.StatusCode == HttpStatusCode.TooManyRequests
                        || (
                            http.StatusCode == HttpStatusCode.Forbidden
                            && http.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
                        )
                    )
                )
                    return ResultExtensions
                        .Create429TooManyRequestsResult("GitHub rate limited the update check")
                        .ToResult<AppUpdateCheckResult>();

                _log.Here()
                    .Warning(
                        "Velopack update check failed; AppId: {AppId}; VelopackCurrentVersion: {VelopackCurrentVersion}; BuildInformationalVersion: {InformationalVersion}; Errors: {Errors}",
                        appId,
                        currentVersion,
                        _appBuildInfo.InformationalVersion,
                        string.Join("; ", updateResult.Errors.Select(x => x.Message))
                    );
                return updateResult.LogError();
            }

            var updateInfo = updateResult.Value;
            if (updateInfo is null)
            {
                _log.Here()
                    .Information(
                        "No Velopack update available; AppId: {AppId}; VelopackCurrentVersion: {VelopackCurrentVersion}; BuildInformationalVersion: {InformationalVersion}; Installed: {IsInstalled}",
                        appId,
                        currentVersion,
                        _appBuildInfo.InformationalVersion,
                        isInstalled
                    );
                return Result.Ok(NoUpdate());
            }

            var targetVersion = updateInfo.TargetFullRelease.Version.ToString();
            _log.Here()
                .Information(
                    "Update available: {Version}; AppId: {AppId}; VelopackCurrentVersion: {VelopackCurrentVersion}; BuildInformationalVersion: {InformationalVersion}",
                    targetVersion,
                    appId,
                    currentVersion,
                    _appBuildInfo.InformationalVersion
                );

            var desktopReleasesResult = await _commandExecutor.Send(new GetGitHubReleasesCommand(), cancellationToken);
            LogConsumedReleaseFetchFailure(desktopReleasesResult);
            return Result.Ok(
                new AppUpdateCheckResult
                {
                    IsUpdateAvailable = true,
                    NewestVersion = targetVersion,
                    CurrentVersion = _appBuildInfo.InformationalVersion,
                    ReleaseNotes = desktopReleasesResult.IsSuccess
                        ? FilterReleaseNotes(desktopReleasesResult.Value, targetVersion)
                        : [],
                }
            );
        }

        var releasesResult = await _commandExecutor.Send(new GetGitHubReleasesCommand(), cancellationToken);
        var releases = releasesResult.IsSuccess ? releasesResult.Value : [];

        var nonDesktopUpdateResult = await Result.Try(() => _velopackManager.CheckForUpdatesAsync());
        if (nonDesktopUpdateResult.IsSuccess && nonDesktopUpdateResult.Value is not null)
        {
            LogConsumedReleaseFetchFailure(releasesResult);
            var targetVersion = nonDesktopUpdateResult.Value.TargetFullRelease.Version.ToString();
            _log.Here().Information("Update available: {Version}", targetVersion);

            return Result.Ok(
                new AppUpdateCheckResult
                {
                    IsUpdateAvailable = true,
                    NewestVersion = targetVersion,
                    CurrentVersion = _appBuildInfo.InformationalVersion,
                    ReleaseNotes = releases,
                }
            );
        }

        if (releasesResult.IsFailed)
            return releasesResult.ToResult<AppUpdateCheckResult>();

        // Docker Mode
        var isDevRelease = _appBuildInfo.IsDevRelease;
        var latest = releases.FirstOrDefault(r => r.IsDevRelease == isDevRelease);
        if (latest is null)
        {
            _log.Here().Information("No update available");
            return Result.Ok(NoUpdate());
        }

        var latestVersion = latest.Version.TrimStart('v');

        _log.Here().Information("Update available: {Version}", latestVersion);

        return Result.Ok(
            new AppUpdateCheckResult
            {
                IsUpdateAvailable = true,
                NewestVersion = latestVersion,
                CurrentVersion = _appBuildInfo.InformationalVersion,
                ReleaseNotes = releases,
            }
        );
    }

    private void LogConsumedReleaseFetchFailure(Result<IReadOnlyList<ReleaseNote>> result)
    {
        if (result.IsFailed && !result.IsCancelled && !result.HasStatusCode(HttpCodes.Status429TooManyRequests))
            _log.Here()
                .Warning(
                    "GitHub release notes fetch failed while a Velopack update was available: {Errors}",
                    string.Join("; ", result.Errors.Select(x => x.Message))
                );
    }
}
