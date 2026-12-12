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

    public CheckConnectionStatusByIdCommandHandler(
        IReaparrDbContextFactory dbContextFactory,
        IProgressHubService progressHubService,
        ICommandExecutor commandDispatcher
    )
    {
        _dbContextFactory = dbContextFactory;
        _progressHubService = progressHubService;
        _commandDispatcher = commandDispatcher;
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
                .LogIfFailed();
        }

        // Progress callbacks are synchronous, so append sends to a per-invocation chain.
        var progressSendLock = new Lock();
        var pendingProgressSend = Task.CompletedTask;
        var serverStatusResult = await _commandDispatcher.Send(
            new GetServerStatusCommand
            {
                PlexServerConnectionId = command.PlexServerConnectionId,
                Timeout = command.Timeout,
                ProgressAction = progress =>
                {
                    lock (progressSendLock)
                    {
                        pendingProgressSend = pendingProgressSend
                            .ContinueWith(
                                async _ =>
                                {
                                    var update = progress.ToServerConnectionCheckStatusProgress(plexServerConnection);
                                    var sendResult = await Result.Try(() =>
                                        _progressHubService.SendServerConnectionCheckStatusProgressAsync(update)
                                    );
                                    sendResult.LogIfFailed();
                                },
                                CancellationToken.None,
                                TaskContinuationOptions.None,
                                TaskScheduler.Default
                            )
                            .Unwrap();
                    }
                },
            },
            cancellationToken
        );

        var progressSendResult = await Result.Try(() => pendingProgressSend.WaitAsync(cancellationToken));
        if (progressSendResult.IsCancelledOrFailed)
        {
            if (progressSendResult.IsCancelled)
                return ResultExtensions.TaskIsCancelled(nameof(ExecuteAsync));

            return progressSendResult.ToResult<PlexServerStatus>();
        }

        return serverStatusResult.LogIfFailed();
    }
}
