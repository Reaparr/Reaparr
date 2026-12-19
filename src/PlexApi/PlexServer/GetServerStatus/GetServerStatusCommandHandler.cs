namespace Reaparr.PlexApi;

public class GetServerStatusCommandHandler : ICommandHandler<GetServerStatusCommand, Result<PlexServerStatus>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetServerStatusCommandHandler(IReaparrDbContext dbContext, IPlexApiClientFactory plexApiClientFactory)
    {
        _dbContext = dbContext;
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<PlexServerStatus>> ExecuteAsync(GetServerStatusCommand command, CancellationToken ct)
    {
        var connection = await _dbContext.PlexServerConnections.GetAsync(command.PlexServerConnectionId, ct);

        if (connection is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServerConnection), command.PlexServerConnectionId);

        using var client = _plexApiClientFactory.CreateClient(
            new PlexApiClientOptions
            {
                ConnectionUrl = connection.Url,
                Timeout = command.Timeout,
                // Every connection is probed again on the next sweep. Allow one transient failure.
                RetryCount = 1,
                RetryProgressAction = command.ProgressAction,
            }
        );
        var responseResult = await client.General.GetIdentityAsync(ct).ToResponse();

        if (responseResult.IsCancelled)
            return responseResult.ToResult();

        var statusCode = responseResult.HasPlex401UnauthorizedError() ? 401 : responseResult.GetStatusCode();
        var statusMessage = statusCode switch
        {
            200 => "The Plex server is online!",
            401 => "The Plex token has expired and needs to be refreshed.",
            _ => "The Plex server could not be reached, most likely it's offline.",
        };

        return Result.Ok(
            new PlexServerStatus
            {
                StatusCode = statusCode,
                StatusMessage = statusMessage,
                LastChecked = DateTime.UtcNow,
                IsSuccessful = responseResult.IsSuccess,
                PlexServerId = connection.PlexServerId,
                PlexServerConnectionId = connection.Id,
                PlexServerConnection = connection,
            }
        );
    }
}
