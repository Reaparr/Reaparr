using Serilog;

namespace Reaparr.Data.Contracts;

public static partial class DbContextExtensions
{
    private static readonly ILogger _log = LogFactory.Create(typeof(DbContextExtensions));

    // Manual checks allow disabled servers, but deletion claims hide connections before the cascade runs.
    public static IQueryable<PlexServerConnection> QueryConnectionsForActiveServers(this IReaparrDbContext dbContext) =>
        dbContext.PlexServers.IgnoreIsEnabledFilter().SelectMany(server => server.PlexServerConnections);

    public static async Task<Result<PlexServerConnection>> ChoosePlexServerConnection(
        this IReaparrDbContext dbContext,
        int plexServerId,
        CancellationToken cancellationToken = default
    )
    {
        if (plexServerId <= 0)
            return ResultExtensions.IsInvalidId(nameof(PlexServer), plexServerId);

        var plexServer = await dbContext
            .PlexServers.IgnoreIsEnabledFilter()
            .AsNoTracking()
            .Include(x => x.PlexServerConnections)
                .ThenInclude(x => x.LatestConnectionStatus)
            .FirstOrDefaultAsync(x => x.Id == plexServerId, cancellationToken);

        if (plexServer is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), plexServerId);

        return plexServer.ChoosePlexServerConnection();
    }

    public static Result<PlexServerConnection> ChoosePlexServerConnection(this PlexServer plexServer)
    {
        if (!plexServer.IsEnabled)
        {
            return _log.Here()
                .ErrorResult(
                    "Cannot choose PlexServer connection, server {ServerName} with id {Id} is disabled",
                    plexServer.Name,
                    plexServer.Id
                );
        }

        var plexServerConnections = plexServer.PlexServerConnections;
        if (!plexServerConnections.Any())
        {
            return _log.Here()
                .ErrorResult(
                    "PlexServer with id {PlexServerId} and name {PlexServerName} has no connections available!",
                    plexServer.Id,
                    plexServer.Name
                );
        }

        if (plexServerConnections.All(x => !x.IsOnline))
        {
            return _log.Here()
                .WarningResult(
                    "PlexServer with id {PlexServerId} and name {PlexServerName} has no online connections available!",
                    plexServer.Id,
                    plexServer.Name
                )
                .Add504GatewayTimeoutError();
        }

        return ChooseOnlineConnection(plexServer, plexServerConnections.Where(x => x.IsOnline).ToList());
    }

    private static Result<PlexServerConnection> ChooseOnlineConnection(
        PlexServer plexServer,
        List<PlexServerConnection> successPlexServerConnections
    )
    {
        // Find based on preference
        if (plexServer.PreferredConnectionId > 0)
        {
            var connection = successPlexServerConnections.Find(x => x.Id == plexServer.PreferredConnectionId);
            if (connection is not null)
                return Result.Ok(connection);

            _log.Here()
                .Verbose(
                    "Could not find preferred connection with id {PlexServerConnectionId} for server {PlexServerName}",
                    plexServer.PreferredConnectionId,
                    plexServer.Name
                );
        }

        // Find HTTPS connections first
        _log.Here()
            .Verbose(
                "Attempting to find an HTTPS PlexServerConnection that is online for server {PlexServerName}",
                plexServer.Name
            );

        var httpsConnection = successPlexServerConnections.FirstOrDefault(x => x.IsHttps);
        if (httpsConnection is not null)
            return Result.Ok(httpsConnection);

        // Find based on online local address, because that is the fastest
        _log.Here()
            .Verbose(
                "Attempting to find a local PlexServerConnection that is online for server {PlexServerName}",
                plexServer.Name
            );

        var localConnection = successPlexServerConnections.FirstOrDefault(x => x.Local);
        if (localConnection is not null)
            return Result.Ok(localConnection);

        // Find based on public address
        _log.Here()
            .Verbose(
                "Attempting to find PlexServerConnection that matches the PlexServer public address: {PublicAddress}",
                plexServer.PublicAddress
            );
        var publicConnection = successPlexServerConnections.FirstOrDefault(x => x.Address == plexServer.PublicAddress);
        if (publicConnection is not null)
            return Result.Ok(publicConnection);

        // Give preference to non-PlexTv connections
        var directConnections = successPlexServerConnections.Where(x => !x.IsPlexTvConnection).ToList();
        if (directConnections.Any())
        {
            _log.Here()
                .Verbose(
                    "Found a direct connection that was successful. We're gonna use that: {DirectConnection}",
                    directConnections.First()
                );
            return Result.Ok(directConnections.First());
        }

        return Result.Ok(successPlexServerConnections.First());
    }

    public static async Task<Result<PlexServerToken>> GetPlexLibraryTokenAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        int plexLibraryId,
        CancellationToken cancellationToken,
        int? plexAccountId = null
    )
    {
        var accounts = dbContext.PlexAccountServers.WhereHasSyncToken();
        if (plexAccountId.HasValue)
            accounts = accounts.Where(link => link.PlexAccountId == plexAccountId.Value);

        var token = await accounts
            .Where(link =>
                link.PlexServerId == plexServerId
                && link.PlexServer!.IsEnabled
                && dbContext.PlexAccountLibraries.Any(access =>
                    access.PlexServerId == plexServerId
                    && access.PlexLibraryId == plexLibraryId
                    && access.PlexLibrary!.PlexServerId == plexServerId
                    && access.PlexAccountId == link.PlexAccountId
                )
            )
            .OrderBy(link => link.PlexAccount!.IsMain)
            .ThenBy(link => link.PlexAccountId)
            .Select(link => new PlexServerToken(
                link.AuthToken,
                link.PlexAccountId,
                link.PlexAccount!.DisplayName,
                link.PlexAccount.ClientId
            ))
            .FirstOrDefaultAsync(cancellationToken);

        if (token is not null)
            return Result.Ok(token);

        return Result
            .Fail(
                "No authorized Plex account for library {PlexLibraryId} on server {PlexServerId}. Refresh library access.",
                plexLibraryId,
                plexServerId
            )
            .AddPlex401UnauthorizedError()
            .LogError();
    }

    /// <summary>
    /// Returns the automatic account server token used to authenticate communication with the <see cref="PlexServer" />,
    /// or null when no validated, enabled account with server access can provide a token.
    /// Note: A non-main account token is preferred over a main account token.
    /// </summary>
    /// <param name="dbContext"> The <see cref="IReaparrDbContext" /> to retrieve the token from.</param>
    /// <param name="plexServerId">The id of the <see cref="PlexServer" /> to retrieve a token for.</param>
    /// <param name="cancellationToken"> The cancellation token to cancel operation.</param>
    public static Task<PlexServerToken?> GetAutomaticPlexServerTokenAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        CancellationToken cancellationToken = default
    ) =>
        dbContext
            .PlexAccountServers.Where(x =>
                x.PlexServerId == plexServerId && x.PlexAccount!.IsValidated && x.PlexAccount.IsEnabled
            )
            .OrderBy(x => x.PlexAccount!.IsMain)
            .Select(x => new PlexServerToken(
                x.AuthToken,
                x.PlexAccountId,
                x.PlexAccount!.DisplayName,
                x.PlexAccount.ClientId
            ))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Returns an authentication token needed to authenticate communication with the <see cref="PlexServer" />.
    /// Note: An PlexAccountId of 0 can be passed to automatically retrieve first a non-main account token, and if not found a main account server token.
    /// </summary>
    /// <param name="dbContext"> The <see cref="IReaparrDbContext" /> to retrieve the token from.</param>
    /// <param name="plexServerId">The id of the <see cref="PlexServer" /> to retrieve a token for.</param>
    /// <param name="cancellationToken"> The cancellation token to cancel operation.</param>
    public static Task<Result<PlexServerToken>> GetPlexServerTokenAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        CancellationToken cancellationToken = default
    ) => dbContext.GetPlexServerTokenAsync(plexServerId, 0, cancellationToken);

    /// <summary>
    /// Returns authentication credentials and account details needed to communicate with the <see cref="PlexServer" />.
    /// An account id of 0 selects a non-main account first, then a main account.
    /// </summary>
    /// <param name="dbContext">The <see cref="IReaparrDbContext" /> to retrieve the credentials from.</param>
    /// <param name="plexServerId">The id of the <see cref="PlexServer" /> to retrieve credentials for.</param>
    /// <param name="plexAccountId">An account id of 0 selects an account automatically.</param>
    /// <param name="cancellationToken">The cancellation token to cancel operation.</param>
    public static async Task<Result<PlexServerToken>> GetPlexServerTokenAsync(
        this IReaparrDbContext dbContext,
        int plexServerId,
        int plexAccountId = 0,
        CancellationToken cancellationToken = default
    )
    {
        if (plexAccountId == 0)
        {
            var token = await dbContext.GetAutomaticPlexServerTokenAsync(plexServerId, cancellationToken);

            if (token is not null)
                return Result.Ok(token);

            var serverName = await dbContext.GetPlexServerNameById(plexServerId);
            return Result
                .Fail(
                    "Could not find any authenticationToken for PlexServer {PlexServerName} with id: {PlexServerId}",
                    serverName,
                    plexServerId
                )
                .AddPlex401UnauthorizedError()
                .LogError();
        }

        var isAccountValidated = await dbContext.PlexAccounts.AnyAsync(
            x => x.Id == plexAccountId && x.IsValidated,
            cancellationToken
        );

        if (!isAccountValidated)
            return Result.Fail("PlexAccount with id: {PlexAccountId} is not validated", plexAccountId).LogError();

        var accountToken = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccountId && x.PlexServerId == plexServerId)
            .Select(x => new PlexServerToken(
                x.AuthToken,
                x.PlexAccountId,
                x.PlexAccount!.DisplayName,
                x.PlexAccount.ClientId
            ))
            .FirstOrDefaultAsync(cancellationToken);

        if (accountToken is not null)
            return Result.Ok(accountToken);

        var accountName = await dbContext.GetPlexAccountDisplayName(plexAccountId, cancellationToken);
        var plexServerName = await dbContext.GetPlexServerNameById(plexServerId);
        return Result
            .Fail(
                new Error(
                    $"Could not find an authenticationToken for PlexAccount {accountName} with id: {plexAccountId} and PlexServer {plexServerName} with id: {plexServerId}"
                )
            )
            .LogError();
    }
}
