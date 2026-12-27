using Microsoft.EntityFrameworkCore;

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
        var target = await _dbContext
            .PlexServerConnections.IgnoreQueryFilters([nameof(PlexServer.IsEnabled)])
            .Where(x => x.Id == command.PlexServerConnectionId)
            .Select(x => new { Connection = x, x.PlexServer!.MachineIdentifier })
            .FirstOrDefaultAsync(CancellationToken.None);

        if (target is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServerConnection), command.PlexServerConnectionId);

        var connection = target.Connection;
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

        var invalidIdentity =
            responseResult.IsSuccess
            && (
                string.IsNullOrWhiteSpace(target.MachineIdentifier)
                || responseResult.Value.MediaContainer?.MachineIdentifier != target.MachineIdentifier
            );
        var statusCode =
            invalidIdentity ? StatusCodes.Status502BadGateway
            : responseResult.HasPlex401UnauthorizedError() ? 401
            : responseResult.GetStatusCode();
        var statusMessage = statusCode switch
        {
            _ when invalidIdentity => "The connection did not return the expected Plex server identity.",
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
                IsSuccessful = responseResult.IsSuccess && !invalidIdentity,
                PlexServerId = connection.PlexServerId,
                PlexServerConnectionId = connection.Id,
                PlexServerConnection = connection,
            }
        );
    }
}
