namespace Reaparr.Application;

/// <summary>Calculates directory capacity for folder paths before they are mapped into API responses.</summary>
/// <remarks>The calculated statistics are response-only values and are not persisted with folder paths.</remarks>
public record EnrichFolderPathDirectoryStatsCommand : ICommand<Result<List<FolderPath>>>
{
    /// <summary>The folder paths whose filesystem capacity should be calculated.</summary>
    public required List<FolderPath> FolderPaths { get; init; }
}

public class EnrichFolderPathDirectoryStatsCommandValidator : AbstractValidator<EnrichFolderPathDirectoryStatsCommand>
{
    public EnrichFolderPathDirectoryStatsCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleForEach(x => x.FolderPaths)
            .ChildRules(folder =>
            {
                folder.RuleFor(x => x.DirectoryPath).NotEmpty();
            });
    }
}

public class EnrichFolderPathDirectoryStatsCommandHandler
    : ICommandHandler<EnrichFolderPathDirectoryStatsCommand, Result<List<FolderPath>>>
{
    private readonly IAppBuildInfo _appBuildInfo;
    private readonly IDirectory _directory;

    public EnrichFolderPathDirectoryStatsCommandHandler(IAppBuildInfo appBuildInfo, IDirectory directory)
    {
        _appBuildInfo = appBuildInfo;
        _directory = directory;
    }

    public Task<Result<List<FolderPath>>> ExecuteAsync(
        EnrichFolderPathDirectoryStatsCommand command,
        CancellationToken cancellationToken
    )
    {
        foreach (var folderPath in command.FolderPaths)
        {
            var drivePath = _appBuildInfo.IsWindows
                ? _directory.GetDirectoryRoot(folderPath.DirectoryPath)
                : folderPath.DirectoryPath;

            var capacityResult = Result.Try(() =>
            {
                var drive = _directory.FileSystem.DriveInfo.New(drivePath);
                return (AvailableFreeSpace: drive.AvailableFreeSpace, TotalSize: drive.TotalSize);
            });

            if (capacityResult.IsSuccess)
            {
                folderPath.AvailableFreeSpace = capacityResult.Value.AvailableFreeSpace;
                folderPath.TotalSize = capacityResult.Value.TotalSize;
            }
        }

        return Task.FromResult(Result.Ok(command.FolderPaths));
    }
}
