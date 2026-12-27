using System.Globalization;

namespace Reaparr.PlexApi;

public class GetLibrarySectionsCommandHandler : ICommandHandler<GetLibrarySectionsCommand, Result<List<PlexLibrary>>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public GetLibrarySectionsCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        IPlexApiClientFactory plexApiClientFactory
    )
    {
        _log = log.ForContext<GetLibrarySectionsCommandHandler>();
        _dbContext = dbContext;
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<List<PlexLibrary>>> ExecuteAsync(GetLibrarySectionsCommand command, CancellationToken ct)
    {
        var plexServerId = command.PlexServerId;
        var tokenResult = command.PlexLibraryId is { } libraryId
            ? await _dbContext.GetPlexLibraryTokenAsync(plexServerId, libraryId, ct)
            : await _dbContext.GetPlexServerTokenAsync(plexServerId, command.PlexAccountId, ct);
        if (tokenResult.IsCancelledOrFailed)
            return tokenResult.ToResult();

        var plexServerConnectionResult = await _dbContext.ChoosePlexServerConnection(plexServerId, ct);
        if (plexServerConnectionResult.IsCancelledOrFailed)
            return plexServerConnectionResult.ToResult();

        var connection = plexServerConnectionResult.Value;
        var plexServer = connection.PlexServer;
        if (plexServer is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), plexServerId).LogIfFailed();

        using var client = _plexApiClientFactory.CreateClient(
            tokenResult.Value.AuthToken,
            new PlexApiClientOptions { ConnectionUrl = connection.Url, ClientId = tokenResult.Value.ClientId }
        );
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(GetLibrarySectionsCommand));

        var response = await client.Library.GetSectionsAsync(ct).ToResponse();
        if (response.IsCancelledOrFailed)
            return response.ToResult();

        var container = response.Value.MediaContainer;
        if (container?.Directory is not { } directories)
        {
            _log.Here()
                .Error(
                    "Plex server: {PlexServerName} returned an empty response when libraries were requested",
                    connection.PlexServer?.Name
                );
            return Result.Fail("Plex returned no library section collection").LogIfFailed();
        }

        if (directories.Count == 0 && (container.Size is > 0 || container.TotalSize is > 0))
            return Result.Fail("Plex reported library sections but returned an empty collection").LogIfFailed();

        var mappedLibraries = directories
            .Select(x => new PlexLibrary
            {
                Id = 0,
                Type = x.Type.ToPlexMediaType(x.Agent, x.Scanner),
                Title = x.Title!,
                Key = x.Key!,
                CreatedAt = DateTimeExtensions.FromUnixTime(x.CreatedAt),
                UpdatedAt = DateTimeExtensions.FromUnixTime(x.UpdatedAt),
                ScannedAt = DateTimeExtensions.FromUnixTime(x.ScannedAt),
                ContentChangedAt = x.ContentChangedAt ?? 0,
                SyncedAt = null,
                Outdated = false,
                Uuid = x.Uuid,
                PlexServer = null,
                PlexServerId = plexServerId,
                DefaultDestination = null,
                DefaultDestinationId = null,
                Language = x.Language,
            })
            .ToList();

        foreach (var library in mappedLibraries.Where(x => x.Type == PlexMediaType.PhotoAlbum))
        {
            var directory = directories.Single(x => x.Key == library.Key);
            var rootsByIdentity = new Dictionary<string, PlexPhotoFolder>(StringComparer.Ordinal);
            foreach (var location in directory.Location ?? [])
            {
                if (
                    !location.Path.TryCreatePhotoRootIdentity(
                        out var pathIdentity,
                        out var canonicalPath,
                        out var pathError
                    )
                )
                    return Result
                        .Fail<List<PlexLibrary>>(
                            $"Plex photo library '{library.Key}' returned an invalid source root: {pathError}"
                        )
                        .LogIfFailed();

                var identity = location.Id is > 0
                    ? $"id:{location.Id.Value.ToString(CultureInfo.InvariantCulture)}"
                    : pathIdentity;

                if (rootsByIdentity.TryGetValue(identity, out var existing))
                {
                    if (!string.Equals(existing.SourceRootPath, canonicalPath, StringComparison.Ordinal))
                        return Result
                            .Fail<List<PlexLibrary>>(
                                $"Plex photo library '{library.Key}' returned conflicting source roots for '{identity}'"
                            )
                            .LogIfFailed();
                    continue;
                }

                rootsByIdentity.Add(
                    identity,
                    new PlexPhotoFolder
                    {
                        Id = 0,
                        PlexServerId = plexServerId,
                        PlexLibraryId = 0,
                        RelativePath = string.Empty,
                        Title = GetRootName(location.Path),
                        RootIdentityKey = identity,
                        SourceRootPath = canonicalPath,
                        PlexApiLocationId = location.Id is > 0 ? location.Id : null,
                        IsActive = true,
                    }
                );
            }

            foreach (var root in rootsByIdentity.Values)
                library.PhotoFolders.Add(root);
        }

        return Result.Ok(mappedLibraries);
    }

    private static string GetRootName(string path)
    {
        // A backslash is a literal filename character on POSIX, not a trailing separator.
        var trimmed =
            path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal)
                ? path.TrimEnd('/')
                : path.TrimEnd('/', '\\');
        return trimmed.Length == 0 ? path : trimmed.GetSourcePathLeafName();
    }
}
