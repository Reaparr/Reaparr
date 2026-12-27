namespace Reaparr.Application;

public record DeterminePlexDownloadClientCommand(
    DownloadTaskKey DownloadTaskKey,
    TranscodeDecisionRequest DecisionRequest
) : ICommand<Result<PlexDownloadClientType>>;

public class DeterminePlexDownloadClientCommandValidator : AbstractValidator<DeterminePlexDownloadClientCommand>
{
    public DeterminePlexDownloadClientCommandValidator()
    {
        RuleFor(x => x.DownloadTaskKey).Must(key => key is { IsValid: true });
        RuleFor(x => x.DecisionRequest).Must(request => request is { PlexApiRatingKey: > 0 });
    }
}

public class DeterminePlexDownloadClientCommandHandler
    : ICommandHandler<DeterminePlexDownloadClientCommand, Result<PlexDownloadClientType>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IServerSettingsModule _serverSettingsModule;
    private readonly ICommandExecutor _commandExecutor;

    public DeterminePlexDownloadClientCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IServerSettingsModule serverSettingsModule,
        ICommandExecutor commandExecutor
    )
    {
        _log = log.ForContext<DeterminePlexDownloadClientCommandHandler>();
        _dbContext = dbContext;
        _serverSettingsModule = serverSettingsModule;
        _commandExecutor = commandExecutor;
    }

    public async Task<Result<PlexDownloadClientType>> ExecuteAsync(
        DeterminePlexDownloadClientCommand command,
        CancellationToken cancellationToken
    )
    {
        var plexServerId = command.DownloadTaskKey.PlexServerId;
        var machineId = await _dbContext.GetPlexServerMachineIdentifierById(plexServerId);
        if (string.IsNullOrWhiteSpace(machineId))
        {
            return Result
                .Fail("Unable to resolve machine identifier for Plex server {CommandPlexServerId}", plexServerId)
                .LogError();
        }

        if (!_serverSettingsModule.GetAllowStreamDownloader(machineId))
            return Result.Ok(PlexDownloadClientType.Direct);

        var decisionResult = await _commandExecutor.Send(
            new GetDashTranscodeDecisionCommand(
                plexServerId,
                command.DownloadTaskKey.PlexLibraryId,
                command.DecisionRequest
            ),
            cancellationToken
        );

        if (decisionResult.IsCancelledOrFailed)
            return decisionResult.ToResult();

        var clientType = decisionResult.Value.SuggestedClientType;
        _log.Here()
            .Debug(
                "Determined Plex download client type {ClientType} for Plex server {PlexServerId} and media {MetaDataPath}",
                clientType,
                plexServerId,
                command.DecisionRequest.MetaDataPath
            );
        return Result.Ok(clientType);
    }
}
