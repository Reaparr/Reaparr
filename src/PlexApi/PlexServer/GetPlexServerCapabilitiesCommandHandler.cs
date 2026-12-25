using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Reaparr.PlexApi;

public sealed class GetPlexServerCapabilitiesCommandHandler
    : ICommandHandler<GetPlexServerCapabilitiesCommand, Result<PlexServerCapabilitiesDTO>>
{
    private readonly IReaparrDbContext _db;
    private readonly IPlexApiClientFactory _factory;

    public GetPlexServerCapabilitiesCommandHandler(IReaparrDbContext db, IPlexApiClientFactory factory)
    {
        _db = db;
        _factory = factory;
    }

    public async Task<Result<PlexServerCapabilitiesDTO>> ExecuteAsync(
        GetPlexServerCapabilitiesCommand command,
        CancellationToken ct
    )
    {
        // Load only the persisted capabilities so a disabled server can still serve cached data.
        var server = await _db
            .PlexServers.IgnoreIsEnabledFilter()
            .Where(x => x.Id == command.PlexServerId)
            .Select(x => new { x.CapabilitiesJson, x.CapabilitiesUpdatedAt })
            .SingleOrDefaultAsync(CancellationToken.None);
        if (server is null)
            return ResultExtensions.EntityNotFound(nameof(PlexServer), command.PlexServerId).LogIfFailed();

        if (command.CachedOnly)
        {
            if (string.IsNullOrEmpty(server.CapabilitiesJson))
                return ResultExtensions.Create404NotFoundResult(
                    $"No cached capabilities are available for {nameof(PlexServer)} with id {command.PlexServerId}."
                );

            var cached = JsonSerializer.Deserialize<PlexServerCapabilitiesDTO>(server.CapabilitiesJson)!;
            return Result.Ok(cached with { UpdatedAt = server.CapabilitiesUpdatedAt });
        }

        // The factory resolves the server token and connection, which reject disabled, deleted,
        // offline or otherwise unavailable servers before any Plex request is made.
        var clientResult = await _factory.CreateClientAsync(command.PlexServerId, cancellationToken: ct);
        if (clientResult.IsCancelledOrFailed)
            return clientResult.ToResult().LogIfFailed();

        using var client = clientResult.Value;
        var result = await client.General.GetServerInfoAsync(cancellationToken: ct).ToResponse();
        if (result.IsCancelledOrFailed)
            return result.ToResult().LogIfFailed();

        var info = result.Value.MediaContainer;
        if (info is null)
            return ResultExtensions.IsEmpty(nameof(info)).LogError();

        var capabilities = new PlexServerCapabilitiesDTO(
            info.TranscoderVideo,
            info.TranscoderAudio,
            info.TranscoderSubtitles,
            info.OfflineTranscode switch
            {
                0 => false,
                1 => true,
                _ => null,
            },
            info.TranscoderActiveVideoSessions,
            info.TranscoderVideoResolutions,
            info.TranscoderVideoBitrates,
            info.AllowMediaDeletion,
            info.AllowSharing,
            info.AllowSync,
            info.ReadOnlyLibraries,
            OwnerHasPlexPass: GetOwnerPlexPass(info.MyPlexSubscription, info.OwnerFeatures)
        );

        // Persist only after a successful fetch so a failure never leaves stale data behind.
        // The live session count is transient and must not be stored as if it were current.
        var updatedAt = DateTimeOffset.UtcNow;
        var stored = capabilities with { ActiveVideoTranscodes = null };
        await _db
            .PlexServers.Where(x => x.Id == command.PlexServerId)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.CapabilitiesJson, JsonSerializer.Serialize(stored))
                        .SetProperty(x => x.CapabilitiesUpdatedAt, updatedAt),
                CancellationToken.None
            );

        return Result.Ok(capabilities with { UpdatedAt = updatedAt });
    }

    private static bool? GetOwnerPlexPass(bool? subscription, string? ownerFeatures)
    {
        if (subscription is null || string.IsNullOrWhiteSpace(ownerFeatures))
            return null;

        // A subscription alone does not identify a Plex Pass. Require both server signals to agree.
        var features = ownerFeatures.AsSpan();
        var hasFeatures = false;
        foreach (var range in features.Split(','))
        {
            var feature = features[range].Trim();
            if (feature.IsEmpty)
                continue;

            hasFeatures = true;
            if (feature.Equals("pass", StringComparison.OrdinalIgnoreCase))
                return subscription.Value ? true : null;
        }

        return hasFeatures && !subscription.Value ? false : null;
    }
}
