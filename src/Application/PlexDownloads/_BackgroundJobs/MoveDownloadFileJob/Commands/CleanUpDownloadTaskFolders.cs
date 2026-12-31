namespace Reaparr.Application;

public record CleanUpDownloadTaskFoldersCommand(DownloadTaskKey DownloadTaskKey) : ICommand<Result>;

public class CleanUpDownloadTaskFoldersCommandValidator : AbstractValidator<CleanUpDownloadTaskFoldersCommand>
{
    public CleanUpDownloadTaskFoldersCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class CleanUpDownloadTaskFoldersCommandHandler : ICommandHandler<CleanUpDownloadTaskFoldersCommand, Result>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IPath _path;
    private readonly IDirectory _directory;
    private readonly ITelemetry _telemetry;
    private static readonly StringComparison _pathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public CleanUpDownloadTaskFoldersCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IPath path,
        IDirectory directory,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<CleanUpDownloadTaskFoldersCommandHandler>();
        _dbContext = dbContext;
        _path = path;
        _directory = directory;
        _telemetry = telemetry;
    }

    public async Task<Result> ExecuteAsync(
        CleanUpDownloadTaskFoldersCommand command,
        CancellationToken cancellationToken
    )
    {
        var downloadTaskKey = command.DownloadTaskKey;
        var downloadTask = (
            await _dbContext.GetDownloadTaskFilesAsync(
                [downloadTaskKey],
                includeDisabledLibraries: true,
                cancellationToken
            )
        ).FirstOrDefault();

        if (downloadTask is null)
            return ResultExtensions.EntityNotFound(nameof(DownloadTaskGeneric), downloadTaskKey.Id).LogError();

        using var cleanupActivity = _telemetry.StartDownloadCleanup(downloadTask);
        var filePath = downloadTask.DownloadFilePath;
        if (string.IsNullOrEmpty(filePath))
            return ResultExtensions.IsEmpty(nameof(filePath)).LogError();

        var activeDirectories = await _dbContext.GetActiveDownloadDirectoriesAsync(
            [downloadTask.ToKey()],
            cancellationToken
        );
        if (activeDirectories.Count > 0)
            activeDirectories = activeDirectories.Select(NormalizeDirectory).ToHashSet(activeDirectories.Comparer);

        if (activeDirectories.Contains(NormalizeDirectory(downloadTask.DownloadDirectory)))
        {
            _log.Here()
                .Debug(
                    "Skipping cleanup for {DownloadTaskKey} because other active tasks still use {DownloadDirectory}",
                    downloadTaskKey,
                    downloadTask.DownloadDirectory
                );
            return Result.Ok();
        }

        var protectedCategoryDirectory = downloadTask.DirectoryMeta.GetDownloadCategoryDirectory(
            downloadTask.DownloadTaskType
        );

        if (downloadTask.DownloadTaskType is DownloadTaskType.PhotoAsset)
            return DeletePhotoDirectoriesFromFilePath(filePath, protectedCategoryDirectory, activeDirectories);

        // Remove empty media folders without crossing the category root or active sibling downloads.
        var result = DeleteDirectoryFromFilePath(filePath, protectedCategoryDirectory, activeDirectories);
        if (result.IsFailed)
            return result;

        if (downloadTask.DownloadTaskType is DownloadTaskType.MovieData)
            return Result.Ok();

        return DeleteDirectoryFromFilePath(
            downloadTask.DownloadDirectory,
            protectedCategoryDirectory,
            activeDirectories
        );
    }

    private Result DeletePhotoDirectoriesFromFilePath(
        string filePath,
        string protectedDirectory,
        IReadOnlySet<string> activeDirectories
    )
    {
        var directoryNameResult = Result.Try(() => _path.GetDirectoryName(filePath));

        if (directoryNameResult.IsFailed)
            return Result.Fail(directoryNameResult.Errors).LogError();

        if (string.IsNullOrEmpty(directoryNameResult.Value))
            return ResultExtensions.IsEmpty(nameof(directoryNameResult.Value)).LogError();

        var directory = directoryNameResult.Value;
        while (!string.IsNullOrEmpty(directory))
        {
            var deleteResult = DeleteDirectoryIfEmpty(directory, protectedDirectory, activeDirectories);
            if (deleteResult.IsFailed)
                return Result.Fail(deleteResult.Errors).LogError();

            if (!deleteResult.Value)
                return Result.Ok();

            var currentDirectory = directory;
            var parentDirectoryResult = Result.Try(() => _path.GetDirectoryName(currentDirectory));
            if (parentDirectoryResult.IsFailed)
                return Result.Fail(parentDirectoryResult.Errors).LogError();

            if (string.IsNullOrEmpty(parentDirectoryResult.Value))
                return Result.Ok();

            directory = parentDirectoryResult.Value;
        }

        return Result.Ok();
    }

    private Result DeleteDirectoryFromFilePath(
        string filePath,
        string protectedDirectory,
        IReadOnlySet<string> activeDirectories
    )
    {
        var directoryNameResult = Result.Try(() => _path.GetDirectoryName(filePath));

        if (directoryNameResult.IsFailed)
            return Result.Fail(directoryNameResult.Errors).LogError();

        if (string.IsNullOrEmpty(directoryNameResult.Value))
            return ResultExtensions.IsEmpty(nameof(directoryNameResult.Value)).LogError();

        var deleteResult = DeleteDirectoryIfEmpty(directoryNameResult.Value, protectedDirectory, activeDirectories);
        if (deleteResult.IsFailed)
            return Result.Fail(deleteResult.Errors).LogError();

        return Result.Ok();
    }

    private Result<bool> DeleteDirectoryIfEmpty(
        string directory,
        string protectedDirectory,
        IReadOnlySet<string> activeDirectories
    )
    {
        if (string.IsNullOrEmpty(protectedDirectory))
            return Result.Ok(false);

        var normalizedDirectory = NormalizeDirectory(directory);
        if (
            !normalizedDirectory.StartsWith(
                NormalizeDirectory(protectedDirectory) + Path.DirectorySeparatorChar,
                _pathComparison
            ) || activeDirectories.Contains(normalizedDirectory)
        )
            return Result.Ok(false);

        if (!_directory.Exists(directory))
            return Result.Ok(true);

        var entriesResult = Result.Try(() => _directory.GetFileSystemEntries(directory).ToList());
        if (entriesResult.IsFailed)
            return Result.Fail<bool>(entriesResult.Errors);

        if (!entriesResult.Value.Any())
        {
            var deleteResult = Result.Try(() => _directory.Delete(directory));
            if (deleteResult.IsFailed)
                return Result.Fail<bool>(deleteResult.Errors);

            return Result.Ok(true);
        }

        var entries = string.Join(", ", entriesResult.Value.Select(entry => _path.GetFileName(entry)));
        _log.Here()
            .Debug(
                "Skipping delete for {DirectoryPath} because it still contains: {DirectoryEntries}",
                directory,
                entries
            );

        return Result.Ok(false);
    }

    private static string NormalizeDirectory(string directory) =>
        Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
