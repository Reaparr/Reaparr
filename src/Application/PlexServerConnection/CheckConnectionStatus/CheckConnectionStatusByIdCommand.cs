namespace Reaparr.Application;

public record CheckConnectionStatusByIdCommand(int PlexServerConnectionId, int Timeout = 10)
    : ICommand<Result<PlexServerStatus>>;

public class CheckConnectionStatusByIdCommandValidator : AbstractValidator<CheckConnectionStatusByIdCommand>
{
    public CheckConnectionStatusByIdCommandValidator()
    {
        RuleFor(x => x.PlexServerConnectionId).GreaterThan(0);
        RuleFor(x => x.Timeout).GreaterThan(0);
    }
}

public class CheckConnectionStatusByIdCommandHandler
    : ICommandHandler<CheckConnectionStatusByIdCommand, Result<PlexServerStatus>>
{
    private readonly IProgressHubService _progressHubService;
    private readonly ICommandExecutor _commandDispatcher;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly ILogger _log;

    public CheckConnectionStatusByIdCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        IProgressHubService progressHubService,
        ICommandExecutor commandDispatcher,
        ILogger log
    )
    {
        _dbContextFactory = dbContextFactory;
        _progressHubService = progressHubService;
        _commandDispatcher = commandDispatcher;
        _log = log.ForContext<CheckConnectionStatusByIdCommandHandler>();
    }

    public async Task<Result<PlexServerStatus>> ExecuteAsync(
        CheckConnectionStatusByIdCommand command,
        CancellationToken cancellationToken
    )
    {
        // Create a dedicated DbContext for this handler to support parallel execution
        using var dbContext = await _dbContextFactory.CreateAsync();

        var plexServerConnection = await dbContext.PlexServerConnections.GetAsync(
            command.PlexServerConnectionId,
            cancellationToken
        );

        if (plexServerConnection is null)
        {
            return ResultExtensions
                .EntityNotFound(nameof(PlexServerConnection), command.PlexServerConnectionId)
                .LogError();
        }

        // Request status
        var serverStatusResult = await _commandDispatcher.Send(
            new GetServerStatusCommand
            {
                PlexServerConnectionId = command.PlexServerConnectionId,
                Timeout = command.Timeout,
                ProgressAction = progress =>
                {
                    _ = Task.Run(
                        async () =>
                        {
                            try
                            {
                                var update = progress.ToServerConnectionCheckStatusProgress(plexServerConnection);
                                await _progressHubService.SendServerConnectionCheckStatusProgressAsync(update);
                            }
                            catch (Exception ex)
                            {
                                _log.Here()
                                    .ErrorResult(ex, "Error sending server connection check status progress update");
                            }
                        },
                        CancellationToken.None
                    );
                },
            },
            cancellationToken
        );

        return serverStatusResult.LogIfFailed();
    }
}
