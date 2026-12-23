using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

/// <summary>
/// Selects the highest pass on a validated account: Plex Pass, Remote Watch Pass, then None.
/// </summary>
internal static class PlexSubscriptionStatusClassifier
{
    private static readonly HashSet<string> _plexPassFeatures = new(StringComparer.OrdinalIgnoreCase)
    {
        "pass",
        "hardware_transcoding",
        "dvr",
        "sync",
        "downloads",
        "skip-intro",
        "skip_intro",
        "cinema_trailers",
        "cloud_sync",
        "plexamp",
        "lyrics",
        "webhooks",
        "live-tv",
        "live_tv",
        "tuners",
        "trailers",
    };

    private static readonly HashSet<string> _standardPlexPassPlans = new(StringComparer.OrdinalIgnoreCase)
    {
        "monthly",
        "yearly",
        "annual",
        "lifetime",
    };

    public static PlexSubscriptionStatus Classify(
        UserPlexAccountSubscription? primary,
        List<UserPlexAccountSubscriptionListItem>? subscriptions,
        string? description,
        List<string>? entitlements
    )
    {
        var remote = false;
        if (entitlements != null)
        {
            foreach (var entitlement in entitlements)
            {
                if (IsPlexPassToken(entitlement))
                    return PlexSubscriptionStatus.PlexPass;

                remote |= IsRemoteWatchToken(entitlement);
            }
        }

        description = NormalizeText(description);
        var plex = false;
        var active = false;

        if (primary != null && (primary.Active ?? primary.Status == UserPlexAccountSubscriptionStatus.Active))
            Include(primary.Plan, primary.Features);

        if (subscriptions != null)
        {
            foreach (var item in subscriptions)
                if (item.Active ?? item.Status == AccountListSubscriptionStatus.Active)
                    Include(item.Plan, item.Features);
        }

        if (active)
        {
            plex |= IsPlexPassToken(description);
            remote |= IsRemoteWatchToken(description);
        }

        if (plex)
            return PlexSubscriptionStatus.PlexPass;

        return remote ? PlexSubscriptionStatus.RemoteWatchPass : PlexSubscriptionStatus.None;

        void Include(string? plan, List<string>? features)
        {
            active = true;
            var name = NormalizeText(plan);
            var isRemote = IsRemoteWatchToken(name) || features?.Any(IsRemoteWatchToken) == true;
            var isPlex =
                IsPlexPassToken(name)
                || features?.Any(feature => _plexPassFeatures.Contains(feature) || IsPlexPassToken(feature)) == true
                || (
                    !isRemote
                    && name != null
                    && _standardPlexPassPlans.Contains(name)
                    && (description == null || IsPlexPassToken(description))
                );
            plex |= isPlex;
            remote |= isRemote;
        }
    }

    private static bool IsRemoteWatchToken(string? value) =>
        value?.Contains("remote watch", StringComparison.OrdinalIgnoreCase) == true
        || value?.Contains("remote-watch", StringComparison.OrdinalIgnoreCase) == true
        || value?.Contains("remote_watch", StringComparison.OrdinalIgnoreCase) == true
        || value?.Contains("remotewatch", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsPlexPassToken(string? value) =>
        value?.Contains("plex pass", StringComparison.OrdinalIgnoreCase) == true
        || value?.Contains("plex-pass", StringComparison.OrdinalIgnoreCase) == true
        || value?.Contains("plex_pass", StringComparison.OrdinalIgnoreCase) == true
        || value?.Contains("plexpass", StringComparison.OrdinalIgnoreCase) == true;

    private static string? NormalizeText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
