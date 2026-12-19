namespace Reaparr.Application;

public record EnsureDownloadDirectoryCommand(string Directory, long FileSize) : ICommand<Result>;

public class EnsureDownloadDirectoryCommandValidator : AbstractValidator<EnsureDownloadDirectoryCommand>
{
    public EnsureDownloadDirectoryCommandValidator()
    {
        RuleFor(x => x.Directory).NotEmpty().WithMessage("Directory cannot be empty.");
        RuleFor(x => x.FileSize).GreaterThanOrEqualTo(0).WithMessage("File size cannot be negative.");
    }
}

/// <summary>
/// The download directory cannot be created because the application user lacks filesystem
/// permissions. Automatic retries cannot succeed; the user must fix the directory permissions
/// and restart the download manually.
/// </summary>
internal sealed class DownloadDirectoryAccessDeniedError : Error
{
    public DownloadDirectoryAccessDeniedError(string directory)
        : base(
            $"The download directory '{directory}' is not writable by the application. Check the directory permissions and resume the download."
        ) { }

    internal static bool IsAccessDenied(Result result) =>
        result.HasException<UnauthorizedAccessException>()
        || result.Errors.Any(error => error is DownloadDirectoryAccessDeniedError);
}

public class EnsureDownloadDirectoryCommandHandler : ICommandHandler<EnsureDownloadDirectoryCommand, Result>
{
    private readonly IPath _path;
    private readonly IDirectory _directory;

    public EnsureDownloadDirectoryCommandHandler(IPath path, IDirectory directory)
    {
        _path = path;
        _directory = directory;
    }

    public Task<Result> ExecuteAsync(EnsureDownloadDirectoryCommand command, CancellationToken cancellationToken)
    {
        var directory = command.Directory;
        var fileSize = command.FileSize;

        var createDirectoryResult = Result.Try(() => _directory.CreateDirectory(directory));
        if (createDirectoryResult.IsFailed)
        {
            if (createDirectoryResult.HasException<UnauthorizedAccessException>())
                return Task.FromResult(
                    Result
                        .Fail(new DownloadDirectoryAccessDeniedError(directory).CausedBy(createDirectoryResult.Errors))
                        .LogError()
                );

            return Task.FromResult(createDirectoryResult.LogIfFailed().ToResult());
        }

        // Zero indicates an unknown or empty file size; directory creation still runs, but no space threshold applies.
        if (fileSize == 0)
            return Task.FromResult(Result.Ok());

        var availableSpace = _path.GetAvailableSpaceByDirectory(directory);
        if (availableSpace.IsFailed)
            return Task.FromResult(availableSpace.LogIfFailed().ToResult());

        if (availableSpace.Value < fileSize)
            return Task.FromResult(
                Result.Fail("There is not enough space available in root directory {Directory}", directory).LogError()
            );

        return Task.FromResult(Result.Ok());
    }
}
