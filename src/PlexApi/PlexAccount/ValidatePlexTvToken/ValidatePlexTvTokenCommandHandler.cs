using System.Globalization;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class ValidatePlexTokenCommandValidator : Validator<ValidatePlexTokenCommand>
{
    public ValidatePlexTokenCommandValidator()
    {
        RuleFor(x => x.AuthenticationToken).MinimumLength(5);
    }
}

public class ValidatePlexTvTokenCommandHandler
    : ICommandHandler<ValidatePlexTokenCommand, Result<ValidatePlexTokenCommandResult>>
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

    private readonly IPlexApiClientFactory _plexApiClientFactory;
    private readonly ILogger _log;

    public ValidatePlexTvTokenCommandHandler(ILogger log, IPlexApiClientFactory plexApiClientFactory)
    {
        _log = log.ForContext<ValidatePlexTvTokenCommandHandler>();

        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<ValidatePlexTokenCommandResult>> ExecuteAsync(
        ValidatePlexTokenCommand command,
        CancellationToken ct
    )
    {
        if (ct.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(ValidatePlexTokenCommand));

        var clientId = Guid.NewGuid().ToString();
        using var client = _plexApiClientFactory.CreateTvClient(command.AuthenticationToken, clientId);
        var response = await client.PlexTvV2Authentication.GetTokenDetailsAsync(cancellationToken: ct).ToResponse();
        if (response.IsCancelledOrFailed)
            return response.ToResult<ValidatePlexTokenCommandResult>();

        var result = response.Map(account =>
        {
            var primary = account.Subscription;
            var description = NormalizeText(account.SubscriptionDescription);
            var remote = account.Entitlements?.Any(IsRemoteWatchToken) == true;
            var active = remote;
            var plex = false;
            string? plan = null;
            string? subscribedAt = null;

            if (primary != null && (primary.Active ?? primary.Status == UserPlexAccountSubscriptionStatus.Active))
                Include(primary.Plan, primary.SubscribedAt, primary.Features);

            if (account.Subscriptions != null)
            {
                foreach (var item in account.Subscriptions)
                    if (item.Active ?? item.Status == AccountListSubscriptionStatus.Active)
                        Include(item.Plan, item.SubscribedAt, item.Features);
            }

            return new ValidatePlexTokenCommandResult
            {
                ClientId = clientId,
                Username = account.Username,
                PlexId = account.Id,
                Uuid = account.Uuid,
                IsValidated = true,
                ValidatedAt = DateTime.UtcNow,
                Title = account.Title,
                Email = account.Email,
                AuthenticationToken = account.AuthToken,
                Is2Fa = account.TwoFactorEnabled,
                SubscriptionStatus = active ? PlexSubscriptionStatus.Active : PlexSubscriptionStatus.Inactive,
                HasPlexPass = plex || (active && IsPlexPassToken(description)),
                HasRemoteWatchPass = remote || (active && IsRemoteWatchToken(description)),
                SubscriptionDescription = active ? description : null,
                SubscriptionPlan = plan,
                SubscribedAt = ParseUtcDateTime(subscribedAt),
            };

            void Include(string? name, string? date, List<string>? features)
            {
                active = true;
                name = NormalizeText(name);
                date = NormalizeText(date);
                var isRemote = IsRemoteWatchToken(name) || features?.Any(IsRemoteWatchToken) == true;
                var isPlex =
                    IsPlexPassToken(name)
                    || features?.Any(_plexPassFeatures.Contains) == true
                    || (
                        !isRemote
                        && name != null
                        && _standardPlexPassPlans.Contains(name)
                        && (description == null || IsPlexPassToken(description))
                    );

                if ((plan == null && subscribedAt == null) || (isPlex && !plex && (name != null || date != null)))
                {
                    plan = name;
                    subscribedAt = date;
                }
                plex |= isPlex;
                remote |= isRemote;
            }
        });
        _log.Here()
            .Information(
                "Successfully retrieved the PlexAccount data for user {UserName} from the PlexApi",
                result.Value.Username
            );

        return result;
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

    private static DateTime? ParseUtcDateTime(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed
        )
            ? parsed.UtcDateTime
            : null;
}
