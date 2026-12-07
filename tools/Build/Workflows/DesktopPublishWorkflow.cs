using System.IO.Abstractions;
using FastEndpoints;
using FluentValidation;
using Reaparr.Environment;
using Reaparr.Logging;

namespace Reaparr.Build;

internal sealed record DesktopPublishBuildCommand(DesktopCommandSettings Settings) : ICommand<Result<int>>;

internal sealed class DesktopPublishBuildCommandValidator : AbstractValidator<DesktopPublishBuildCommand>
{
    public DesktopPublishBuildCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Settings).NotNull();
    }
}

internal sealed class DesktopPublishBuildCommandHandler : ICommandHandler<DesktopPublishBuildCommand, Result<int>>
{
    private readonly ILogger _log;
    private readonly BuildPaths _paths;
    private readonly IDesktopCommandRunner _commandRunner;
    private readonly FileSystemTasks _fileSystemTasks;
    private readonly IFileSystem _fileSystem;

    public DesktopPublishBuildCommandHandler(
        ILogger log,
        BuildPaths paths,
        IDesktopCommandRunner commandRunner,
        FileSystemTasks fileSystemTasks,
        IFileSystem fileSystem
    )
    {
        _log = log.ForContext<DesktopPublishBuildCommandHandler>();
        _paths = paths;
        _commandRunner = commandRunner;
        _fileSystemTasks = fileSystemTasks;
        _fileSystem = fileSystem;
    }

    public async Task<Result<int>> ExecuteAsync(DesktopPublishBuildCommand command, CancellationToken cancellationToken)
    {
        var settings = command.Settings;
        var runtime = DesktopRuntimeCatalog.Get(settings.RuntimeIdentifier);
        var buildDate = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

        if (string.IsNullOrWhiteSpace(settings.Version))
            return Result.Fail<int>("A build version is required. Pass --version <VERSION>.");

        if (string.IsNullOrWhiteSpace(settings.InformationalVersion))
            return Result.Fail<int>("An informational version is required. Pass --informational-version <VERSION>.");

        var telemetryValidationError = DesktopCommandSettings.GetTelemetryValidationError(
            settings.TelemetryHost,
            settings.TelemetryProjectToken
        );
        if (telemetryValidationError is not null)
            return Result.Fail<int>(telemetryValidationError);

        var publishDirectory = _paths.PublishDirectory(runtime.RuntimeIdentifier);
        var frontendPath = new BuildDirectoryPath(_fileSystem, GetFrontendPublicDirectory(settings));
        var wwwrootPath = new BuildDirectoryPath(_fileSystem, _fileSystem.Path.Combine(publishDirectory, "wwwroot"));
        var separator = _fileSystem.Path.DirectorySeparatorChar;
        if (string.Equals(frontendPath.Value, wwwrootPath.Value, StringComparison.OrdinalIgnoreCase)
            || frontendPath.IsParentOf(wwwrootPath, separator)
            || wwwrootPath.IsParentOf(frontendPath, separator))
            return Result.Fail<int>($"Frontend input '{frontendPath.Value}' must not overlap published wwwroot '{wwwrootPath.Value}', including paths differing only by case.").LogError();

        if (!settings.DryRun)
        {
            if (!string.IsNullOrWhiteSpace(settings.FrontendPublicDirectory)
                && _fileSystem.Path.GetRelativePath(_paths.FrontendPublicDirectory, frontendPath.Value) != "."
                && !_fileSystem.Directory.Exists(frontendPath.Value))
                return Result.Fail<int>($"Prebuilt frontend input directory was not found at '{frontendPath.Value}'.").LogError();

            await _commandRunner.RequireCommandAsync("dotnet");
        }

        if (!settings.SkipFrontend)
            await PrepareFrontendAsync(settings, frontendPath.Value);

        if (!settings.SkipRestore)
        {
            string[] restoreArguments = ["restore", _paths.AppHostProject, "--runtime", runtime.RuntimeIdentifier];
            if (settings.DryRun)
                _commandRunner.LogCommand("dotnet", restoreArguments);
            else
                await _commandRunner.RunCommandAsync("dotnet", restoreArguments);
        }

        string[] publishArguments =
        [
            "publish",
            _paths.AppHostProject,
            "--no-restore",
            $"-p:PublishProfile={runtime.PublishProfile}",
            $"-p:Version={settings.Version}",
            $"-p:InformationalVersion={settings.InformationalVersion}",
            $"-p:ReaparrTelemetryHost={(settings.TelemetryHost?.EndsWith("/", StringComparison.Ordinal) == true ? settings.TelemetryHost[..^1] : settings.TelemetryHost ?? string.Empty)}",
            $"-p:ReaparrTelemetryProjectToken={settings.TelemetryProjectToken ?? string.Empty}",
            $"-p:ReaparrBuildDate={buildDate}",
            $"-p:PublishDir={publishDirectory}{_fileSystem.Path.DirectorySeparatorChar}",
        ];
        if (settings.DryRun)
        {
            _commandRunner.LogCommand("dotnet", publishArguments);
            _log.Here()
                .Information(
                    "Planned {RuntimeIdentifier} desktop publish to {PublishDirectory}",
                    runtime.RuntimeIdentifier,
                    publishDirectory
                );
            return Result.Ok(0);
        }

        _fileSystem.Directory.CreateDirectory(publishDirectory);
        await _commandRunner.RunCommandAsync("dotnet", publishArguments);
        if (!_fileSystem.Directory.Exists(frontendPath.Value))
            return Result.Fail<int>($"Generated frontend output directory was not found at '{frontendPath.Value}'.");

        _fileSystemTasks.ClearArtifactDirectory(new BuildDirectoryPath(_fileSystem, _paths.RootDirectory), wwwrootPath);
        _fileSystemTasks.CopyDirectory(frontendPath, wwwrootPath);

        _log.Here()
            .Information(
                "Published {RuntimeIdentifier} desktop build to {PublishDirectory}",
                runtime.RuntimeIdentifier,
                publishDirectory
            );

        return Result.Ok(0);
    }

    private async Task PrepareFrontendAsync(DesktopCommandSettings settings, string sourceDirectory)
    {
        if (_fileSystem.Directory.Exists(sourceDirectory) && !string.IsNullOrWhiteSpace(settings.FrontendPublicDirectory))
        {
            _log.Here()
                .Information("Reusing existing frontend output from {FrontendPublicDirectory}", sourceDirectory);
            return;
        }

        if (!settings.DryRun)
            await _commandRunner.RequireCommandAsync("bun");

        if (ShouldInstallFrontendDependencies(_paths.ClientAppDirectory))
        {
            string[] installArguments = ["install", "--frozen-lockfile"];
            if (settings.DryRun)
                _commandRunner.LogCommand("bun", installArguments);
            else
            {
                _log.Here()
                    .Information("Installing frontend dependencies in {ClientAppDirectory}", _paths.ClientAppDirectory);
                await _commandRunner.RunCommandAsync("bun", installArguments, _paths.ClientAppDirectory);
            }
        }

        string[] generateArguments = ["run", "generate", "--fail-on-error"];
        if (settings.DryRun)
            _commandRunner.LogCommand("bun", generateArguments);
        else
            await _commandRunner.RunCommandAsync(
                "bun",
                generateArguments,
                _paths.ClientAppDirectory,
                new Dictionary<string, string?>
                {
                    ["NUXT_PUBLIC_PLATFORM"] = "desktop",
                    [EnvKeys.NuxtPublicRpHost] = settings.TelemetryHost ?? string.Empty,
                    [EnvKeys.NuxtPublicRpKey] = settings.TelemetryProjectToken ?? string.Empty,
                }
            );
    }

    private string GetFrontendPublicDirectory(DesktopCommandSettings settings) =>
        string.IsNullOrWhiteSpace(settings.FrontendPublicDirectory)
            ? _paths.FrontendPublicDirectory
            : _fileSystem.Path.GetFullPath(settings.FrontendPublicDirectory, _paths.RootDirectory);

    private bool ShouldInstallFrontendDependencies(string clientAppDirectory)
    {
        var bunLockPath = _fileSystem.Path.Combine(clientAppDirectory, "bun.lock");
        var nodeModulesPath = _fileSystem.Path.Combine(clientAppDirectory, "node_modules");
        return _fileSystem.File.Exists(bunLockPath) && !_fileSystem.Directory.Exists(nodeModulesPath);
    }
}
