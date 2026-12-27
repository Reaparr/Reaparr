namespace Reaparr.Application;

/// <summary>Calculates directory capacity for folder paths before they are mapped into API responses.</summary>
/// <remarks>The calculated statistics are response-only values and are not persisted with folder paths.</remarks>
public sealed record FolderPathStorageObservation(
    FolderPath FolderPath,
    bool DirectoryExists,
    long? FreeBytes,
    long? TotalBytes
);

public record EnrichFolderPathDirectoryStatsCommand : ICommand<Result<List<FolderPathStorageObservation>>>
{
    /// <summary>The folder paths whose filesystem capacity should be calculated.</summary>
    public required List<FolderPath> FolderPaths { get; init; }
}

public class EnrichFolderPathDirectoryStatsCommandValidator : AbstractValidator<EnrichFolderPathDirectoryStatsCommand>
{
    public EnrichFolderPathDirectoryStatsCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleForEach(x => x.FolderPaths).ChildRules(folder => folder.RuleFor(x => x.DirectoryPath).NotEmpty());
    }
}

public class EnrichFolderPathDirectoryStatsCommandHandler
    : ICommandHandler<EnrichFolderPathDirectoryStatsCommand, Result<List<FolderPathStorageObservation>>>
{
    private readonly IAppBuildInfo _appBuildInfo;
    private readonly IDirectory _directory;
    private readonly IDiskProvider _diskProvider;
    private readonly ILogger _log;

    public EnrichFolderPathDirectoryStatsCommandHandler(
        IAppBuildInfo appBuildInfo,
        IDirectory directory,
        IDiskProvider diskProvider,
        ILogger log
    )
    {
        _appBuildInfo = appBuildInfo;
        _directory = directory;
        _diskProvider = diskProvider;
        _log = log.ForContext<EnrichFolderPathDirectoryStatsCommandHandler>();
    }

    public Task<Result<List<FolderPathStorageObservation>>> ExecuteAsync(
        EnrichFolderPathDirectoryStatsCommand command,
        CancellationToken cancellationToken
    )
    {
        var observations = new List<FolderPathStorageObservation>(command.FolderPaths.Count);
        foreach (var folderPath in command.FolderPaths)
        {
            var exists = _directory.Exists(folderPath.DirectoryPath);
            long? freeBytes = null;
            long? totalBytes = null;
            // A missing drive should not prevent returning the folder configuration.
            if (exists)
            {
                Result<(long AvailableFreeSpace, long TotalSize)> capacityResult;
                if (_appBuildInfo.IsWindows)
                {
                    var path = IPathExtensions.GetWindowsCapacityPath(folderPath.DirectoryPath);
                    capacityResult = path is null
                        ? Result.Fail(new InvalidCapacityPathError(folderPath.DirectoryPath))
                        : Result.Try(() => _diskProvider.GetWindowsDirectoryCapacity(path));
                }
                else
                {
                    capacityResult = Result.Try(() =>
                    {
                        var drive = _directory.FileSystem.DriveInfo.New(folderPath.DirectoryPath);
                        return (drive.AvailableFreeSpace, drive.TotalSize);
                    });
                }
                if (capacityResult.IsSuccess)
                {
                    freeBytes = capacityResult.Value.AvailableFreeSpace;
                    totalBytes = capacityResult.Value.TotalSize;
                    folderPath.AvailableFreeSpace = freeBytes.Value;
                    folderPath.TotalSize = totalBytes.Value;
                }
                else
                {
                    _log.Here()
                        .Debug(
                            capacityResult.Errors.OfType<ExceptionalError>().FirstOrDefault()?.Exception,
                            "Unable to read capacity for folder {DirectoryPath}",
                            folderPath.DirectoryPath
                        );
                }
            }

            observations.Add(new FolderPathStorageObservation(folderPath, exists, freeBytes, totalBytes));
        }

        return Task.FromResult(Result.Ok(observations));
    }
}
