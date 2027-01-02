namespace Reaparr.Application;

/// <summary>Transient health and capacity observed by the server, not persisted folder configuration.</summary>
public sealed record FolderPathStorageObservation(
    FolderPath FolderPath,
    bool DirectoryExists,
    long? FreeBytes,
    long? TotalBytes,
    FolderPathHealth Health
)
{
    public string HealthReason =>
        Health switch
        {
            FolderPathHealth.Writable => "Directory exists and is writable.",
            FolderPathHealth.Missing => "The configured directory does not exist.",
            FolderPathHealth.Invalid => "The configured path is invalid.",
            FolderPathHealth.NotDirectory => "The configured path exists but is not a directory.",
            FolderPathHealth.NotWritable =>
                "The Reaparr process does not have write access to the configured directory.",
            FolderPathHealth.Unavailable => "The configured directory's health could not be determined.",
            _ => throw new InvalidOperationException($"Unknown folder health: {Health}"),
        };
}

public record EnrichFolderPathDirectoryStatsCommand : ICommand<Result<List<FolderPathStorageObservation>>>
{
    /// <summary>Each saved path is checked independently, including malformed entries.</summary>
    public required List<FolderPath> FolderPaths { get; init; }
}

public class EnrichFolderPathDirectoryStatsCommandValidator : AbstractValidator<EnrichFolderPathDirectoryStatsCommand>
{
    public EnrichFolderPathDirectoryStatsCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.FolderPaths).NotNull();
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
            var (exists, health) = CheckDirectory(folderPath.DirectoryPath);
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

            observations.Add(new FolderPathStorageObservation(folderPath, exists, freeBytes, totalBytes, health));
        }

        return Task.FromResult(Result.Ok(observations));
    }

    private (bool Exists, FolderPathHealth Health) CheckDirectory(string path)
    {
        if (
            string.IsNullOrWhiteSpace(path)
            || path.Contains('\0')
            || (_appBuildInfo.IsWindows ? FilePathExtensions.GetWindowsRootLength(path) == 0 : !path.StartsWith('/'))
        )
            return (false, FolderPathHealth.Invalid);

        var file = _directory.FileSystem.File;
        var attributes = Result.Try(() => file.GetAttributes(path));
        if (attributes.IsFailed)
        {
            var error = attributes.Errors.OfType<ExceptionalError>().FirstOrDefault()?.Exception;
            _log.Here().Debug(error, "Unable to read attributes for folder {DirectoryPath}", path);
            return error switch
            {
                FileNotFoundException or DirectoryNotFoundException => (false, FolderPathHealth.Missing),
                ArgumentException or NotSupportedException or PathTooLongException => (false, FolderPathHealth.Invalid),
                _ => (false, FolderPathHealth.Unavailable),
            };
        }
        if (!attributes.Value.HasFlag(FileAttributes.Directory))
            return (false, FolderPathHealth.NotDirectory);

        var write = Result.Try(() =>
        {
            using var probe = file.Open(
                Path.Combine(path, Path.GetRandomFileName()),
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Options = FileOptions.DeleteOnClose,
                }
            );
        });
        if (write.IsSuccess)
            return (true, FolderPathHealth.Writable);

        var failure = write.Errors.OfType<ExceptionalError>().FirstOrDefault()?.Exception;
        _log.Here().Debug(failure, "Unable to verify write access for folder {DirectoryPath}", path);
        return failure switch
        {
            DirectoryNotFoundException => (false, FolderPathHealth.Missing),
            UnauthorizedAccessException => (true, FolderPathHealth.NotWritable),
            // ERROR_WRITE_PROTECT on Windows, EROFS on Unix.
            IOException io when io.HResult == (_appBuildInfo.IsWindows ? unchecked((int)0x80070013) : 30) => (
                true,
                FolderPathHealth.NotWritable
            ),
            _ => (true, FolderPathHealth.Unavailable),
        };
    }
}
