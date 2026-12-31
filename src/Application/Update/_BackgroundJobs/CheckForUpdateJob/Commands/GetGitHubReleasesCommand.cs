using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Extensions.Caching.Memory;
using Semver;

namespace Reaparr.Application;

/// <summary>
/// Command to fetch the latest releases from GitHub for the Reaparr repository. This is used to check for updates and notify users of new versions.
/// This also filters to only return new releases based on the current version and if this Reaparr instance is running on the dev or stable channel, so that users only see relevant releases in update notifications.
/// </summary>
public record GetGitHubReleasesCommand : ICommand<Result<IReadOnlyList<ReleaseNote>>>;

public class GetGitHubReleasesCommandValidator : AbstractValidator<GetGitHubReleasesCommand>
{
    public GetGitHubReleasesCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class GetGitHubReleasesCommandHandler
    : ICommandHandler<GetGitHubReleasesCommand, Result<IReadOnlyList<ReleaseNote>>>
{
    private static readonly object _cooldownKey = new();
    private readonly IMemoryCache _cache;
    private readonly ILogger _log;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAppBuildInfo _appBuildInfo;

    public GetGitHubReleasesCommandHandler(
        ILogger log,
        IHttpClientFactory httpClientFactory,
        IAppBuildInfo appBuildInfo,
        IMemoryCache cache
    )
    {
        _log = log.ForContext<GetGitHubReleasesCommandHandler>();
        _httpClientFactory = httpClientFactory;
        _appBuildInfo = appBuildInfo;
        _cache = cache;
    }

    public async Task<Result<IReadOnlyList<ReleaseNote>>> ExecuteAsync(
        GetGitHubReleasesCommand command,
        CancellationToken cancellationToken
    )
    {
        if (_cache.TryGetValue(_cooldownKey, out _))
            return RateLimited();

        var result = await Result.Try(
            async Task<Result<IReadOnlyList<ReleaseNote>>> () =>
            {
                using var client = _httpClientFactory.CreateGitHubHttpClient();

                var currentVersionString = _appBuildInfo.InformationalVersion;
                if (!TryParseSemVersion(currentVersionString, out var currentVersion))
                {
                    _log.Here()
                        .Warning(
                            "Failed to parse current informational version {CurrentVersion}; falling back to 0.0.0 for release filtering",
                            currentVersionString
                        );
                    currentVersion = new SemVersion(0);
                }

                var isDevBuild = _appBuildInfo.IsDevRelease;
                const int pageSize = 100;
                var filteredReleases = new List<GitHubReleaseDTO>();
                for (var page = 1; ; page++)
                {
                    using var response = await client.GetAsync(
                        $"repos/Reaparr/Reaparr/releases?per_page={pageSize}&page={page}",
                        cancellationToken
                    );
                    if (TryGetRateLimitDeadline(response) is { } deadline)
                    {
                        _cache.Set(_cooldownKey, true, deadline);
                        return RateLimited();
                    }

                    if ((int)response.StatusCode is >= 500 and <= 599)
                        return Result
                            .Fail($"GitHub releases endpoint returned HTTP {(int)response.StatusCode}")
                            .AddStatusCode(response.StatusCode)
                            .ToResult<IReadOnlyList<ReleaseNote>>();

                    response.EnsureSuccessStatusCode();
                    var releases = await response.Content.ReadFromJsonAsync<IReadOnlyList<GitHubReleaseDTO>>(
                        cancellationToken
                    );
                    if (releases is null or { Count: 0 })
                        break;

                    filteredReleases.AddRange(
                        releases
                            .Where(x => x.Prerelease == isDevBuild && x.TagName != "dev-latest")
                            .Where(x =>
                                TryParseReleaseVersion(x.TagName, out var parsedVersion)
                                && parsedVersion.ComparePrecedenceTo(currentVersion) > 0
                            )
                    );

                    if (releases.Count < pageSize)
                        break;
                }

                return Result.Ok(filteredReleases.ToReleaseNotes());
            },
            static exception => new ExceptionalError(exception)
        );

        return ClassifyTransientFailure(result, cancellationToken);
    }

    private static Result<IReadOnlyList<ReleaseNote>> ClassifyTransientFailure(
        Result<IReadOnlyList<ReleaseNote>> result,
        CancellationToken cancellationToken
    )
    {
        if (result.IsSuccess || result.Errors[0] is not ExceptionalError error)
            return result;

        return error.Exception switch
        {
            TaskCanceledException when !cancellationToken.IsCancellationRequested => ResultExtensions
                .Create408RequestTimeoutError("GitHub releases request timed out")
                .ToResult<IReadOnlyList<ReleaseNote>>(),
            HttpRequestException httpException when IsTransientTransportFailure(httpException) => Result
                .Fail($"GitHub releases endpoint could not be reached: {httpException.Message}")
                .Add502BadGatewayError()
                .ToResult<IReadOnlyList<ReleaseNote>>(),
            _ => result,
        };
    }

    private static bool IsTransientTransportFailure(HttpRequestException exception) =>
        exception.HttpRequestError
            is HttpRequestError.NameResolutionError
                or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError
                or HttpRequestError.ProxyTunnelError
                or HttpRequestError.ResponseEnded
        || exception.InnerException is SocketException or AuthenticationException or IOException;

    private static Result<IReadOnlyList<ReleaseNote>> RateLimited() =>
        ResultExtensions
            .Create429TooManyRequestsResult("GitHub rate limited the update check")
            .ToResult<IReadOnlyList<ReleaseNote>>();

    private static DateTimeOffset? TryGetRateLimitDeadline(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
            return null;

        var headers = response.Headers;
        var retryAfter = headers.RetryAfter;
        var exhausted = headers.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.Contains("0");
        if (
            response.StatusCode == HttpStatusCode.Forbidden
            && retryAfter is null
            && !exhausted
            && response.ReasonPhrase?.Contains("rate limit", StringComparison.OrdinalIgnoreCase) != true
        )
            return null;

        var now = DateTimeOffset.UtcNow;
        var deadline = retryAfter?.Date ?? (retryAfter?.Delta is { } delay ? now + delay : null);
        if (
            exhausted
            && headers.TryGetValues("x-ratelimit-reset", out var reset)
            && long.TryParse(reset.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
        )
        {
            var resetAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (deadline is null || resetAt > deadline)
                deadline = resetAt;
        }

        return deadline > now ? deadline : now.AddMinutes(1);
    }

    private bool TryParseReleaseVersion(string version, out SemVersion semVersion)
    {
        if (TryParseSemVersion(version, out semVersion))
            return true;

        _log.Here().Warning("Skipping GitHub release with malformed tag {TagName}", version);
        return false;
    }

    private static bool TryParseSemVersion(string version, out SemVersion semVersion)
    {
        var success = SemVersion.TryParse(version.TrimStart('v'), SemVersionStyles.Any, out var parsedVersion);
        semVersion = parsedVersion ?? new SemVersion(0);
        return success;
    }
}
