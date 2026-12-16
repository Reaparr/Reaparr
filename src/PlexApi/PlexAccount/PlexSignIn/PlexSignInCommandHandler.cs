using System.Globalization;
using OpenPlexApi.Model;

namespace Reaparr.PlexApi;

public class ValidatePlexAccountEndpointRequestValidator : Validator<PlexSignInCommand>
{
    public ValidatePlexAccountEndpointRequestValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty().MinimumLength(5);

        RuleFor(x => x.Username).NotEmpty().MinimumLength(5);

        RuleFor(x => x.Password).NotEmpty().MinimumLength(5);

        RuleFor(x => x.VerificationCode).Length(6).When(m => !string.IsNullOrEmpty(m.VerificationCode));
    }
}

public class PlexSignInCommandHandler : ICommandHandler<PlexSignInCommand, Result<PlexSignInCommandResult>>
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

    private readonly ILogger _log;
    private readonly IPlexApiClientFactory _plexApiClientFactory;

    public PlexSignInCommandHandler(ILogger log, IPlexApiClientFactory plexApiClientFactory)
    {
        _log = log.ForContext<PlexSignInCommandHandler>();
        _plexApiClientFactory = plexApiClientFactory;
    }

    public async Task<Result<PlexSignInCommandResult>> ExecuteAsync(PlexSignInCommand command, CancellationToken ct)
    {
        _log.Here().Debug("Requesting PlexToken for account {UserName}", command.Username);

        using var client = _plexApiClientFactory.CreateTvClient(clientId: command.ClientId);
        var response = await client
            .PlexTvV2Authentication.PostUsersSignInDataAsync(
                login: command.Username,
                password: command.Password,
                rememberMe: false,
                verificationCode: command.VerificationCode,
                cancellationToken: ct
            )
            .ToResponse();
        if (response.IsCancelledOrFailed)
            return response.ToResult<PlexSignInCommandResult>().LogIfFailed();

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

            return new PlexSignInCommandResult
            {
                ClientId = command.ClientId,
                Username = command.Username,
                Password = command.Password,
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
                command.Username
            );

        return result;
    }

    private static bool IsRemoteWatchToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return value.Contains("remote watch", StringComparison.OrdinalIgnoreCase)
            || value.Contains("remote-watch", StringComparison.OrdinalIgnoreCase)
            || value.Contains("remote_watch", StringComparison.OrdinalIgnoreCase)
            || value.Contains("remotewatch", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlexPassToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return value.Contains("plex pass", StringComparison.OrdinalIgnoreCase)
            || value.Contains("plex-pass", StringComparison.OrdinalIgnoreCase)
            || value.Contains("plex_pass", StringComparison.OrdinalIgnoreCase)
            || value.Contains("plexpass", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTime? ParseUtcDateTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed
        )
            ? parsed.UtcDateTime
            : null;
    }
}
