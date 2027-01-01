using System.Net;

namespace Reaparr.Application;

internal sealed class PlexPassRequiredError() : Error("Downloading requires a Remote Watch Pass or Plex Pass.");

/// <summary>
/// Some <see cref="PlexServer"/> need a download=1 param, and some explicitly don't.
/// This command returns the valid DownloadURL containing either download=1 query or not
/// </summary>
public record GetDirectDownloadUrlResult(string DownloadUrl, PlexServerToken PlexServerToken);

public record GetDirectDownloadUrlCommand(int PlexServerId, int PlexLibraryId, string FileLocationUrl)
    : ICommand<Result<GetDirectDownloadUrlResult>>;

public class GetDirectDownloadUrlCommandValidator : AbstractValidator<GetDirectDownloadUrlCommand>
{
    public GetDirectDownloadUrlCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
        RuleFor(x => x.PlexLibraryId).GreaterThan(0);
        RuleFor(x => x.FileLocationUrl).NotEmpty();
    }
}

public class GetDirectDownloadUrlCommandHandler
    : ICommandHandler<GetDirectDownloadUrlCommand, Result<GetDirectDownloadUrlResult>>
{
    private static readonly TimeSpan _defaultProbeTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _httpClient;
    private readonly IReaparrDbContext _dbContext;
    private readonly IEventPublisher _eventPublisher;
    private readonly TimeSpan _probeTimeout;

    public GetDirectDownloadUrlCommandHandler(
        IHttpClientFactory httpClientFactory,
        IReaparrDbContext dbContext,
        IEventPublisher eventPublisher,
        TimeSpan? probeTimeout = null
    )
    {
        _httpClient = httpClientFactory.CreateClient();
        _dbContext = dbContext;
        _eventPublisher = eventPublisher;
        _probeTimeout = probeTimeout ?? _defaultProbeTimeout;
    }

    public async Task<Result<GetDirectDownloadUrlResult>> ExecuteAsync(
        GetDirectDownloadUrlCommand command,
        CancellationToken cancellationToken
    )
    {
        var downloadUrlResult = await _dbContext.GetDownloadUrl(
            command.PlexServerId,
            command.PlexLibraryId,
            command.FileLocationUrl,
            cancellationToken
        );
        if (downloadUrlResult.IsCancelledOrFailed)
            return downloadUrlResult.LogIfFailed().ToResult();

        var account = downloadUrlResult.Value;
        var plexServerToken = account.plexServerToken;
        var defaultDownloadUrl = account.DownloadUrl;
        var downloadUrlWithFlag = defaultDownloadUrl.SetQueryParam("download", 1).ToString();
        using var fallbackProbeCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken
        );
        var initialProbeTask = ProbeDownloadUrl(defaultDownloadUrl, cancellationToken);
        var fallbackProbeTask = ProbeDownloadUrl(downloadUrlWithFlag, fallbackProbeCancellationTokenSource.Token);

        var initialProbeResult = await initialProbeTask;
        if (initialProbeResult.IsFailed)
        {
            // A successful alternative can finish while the default probe exhausts its retries.
            // Never extend the probe deadline or replace the original failure with a fallback error.
            if (
                !initialProbeResult.IsCancelled
                && initialProbeResult.IsServerUnreachable()
                && fallbackProbeTask.IsCompletedSuccessfully
            )
            {
                var alternative = await fallbackProbeTask;
                if (alternative.IsSuccess && alternative.Value.IsMedia && !cancellationToken.IsCancellationRequested)
                    return Result.Ok(new GetDirectDownloadUrlResult(downloadUrlWithFlag, plexServerToken));
            }

            await fallbackProbeCancellationTokenSource.CancelAsync();
            return initialProbeResult.ToResult();
        }

        if (initialProbeResult.Value.IsSuccessStatusCode)
        {
            await fallbackProbeCancellationTokenSource.CancelAsync();
            return Result.Ok(new GetDirectDownloadUrlResult(defaultDownloadUrl, plexServerToken));
        }

        var statusCode = initialProbeResult.Value.StatusCode;

        if (statusCode != HttpStatusCode.Forbidden)
        {
            await fallbackProbeCancellationTokenSource.CancelAsync();
            var failure = Result
                .Fail(
                    "Plex download URL probe failed with status {StatusCode} ({StatusCodeInt})",
                    (int)statusCode,
                    statusCode
                )
                .AddStatusCode(statusCode)
                .LogError();

            if (statusCode == HttpStatusCode.Unauthorized)
            {
                var publishResult = await Result.Try(() =>
                    _eventPublisher.PublishAsync(
                        new PlexAccountInvalidatedNotification(
                            plexServerToken.PlexAccountId,
                            plexServerToken.PlexAccountDisplayName
                        ),
                        Mode.WaitForAll,
                        cancellationToken
                    )
                );
                publishResult.LogIfFailed();
            }

            return failure;
        }

        var fallbackProbeResult = await fallbackProbeTask;
        if (fallbackProbeResult.IsFailed)
            return fallbackProbeResult.ToResult();

        if (fallbackProbeResult.Value.IsSuccessStatusCode)
            return Result.Ok(
                new GetDirectDownloadUrlResult(downloadUrlWithFlag, downloadUrlResult.Value.plexServerToken)
            );

        if (
            fallbackProbeResult.Value.StatusCode == HttpStatusCode.Forbidden
            && (initialProbeResult.Value.PassRequired || fallbackProbeResult.Value.PassRequired)
        )
        {
            var error = new PlexPassRequiredError();
            return Result.Fail(error).Add403ForbiddenError(error.Message).LogError();
        }

        var fallbackFailure = Result
            .Fail(
                "Plex download URL probe failed for both default URL and URL with download=1 flag. Default URL status: {InitialStatusCode} ({InitialStatusCodeInt}). Fallback URL status: {FallbackStatusCodeInt} ({FallbackStatusCode})",
                (int)initialProbeResult.Value.StatusCode,
                initialProbeResult.Value.StatusCode,
                (int)fallbackProbeResult.Value.StatusCode,
                fallbackProbeResult.Value.StatusCode
            )
            .AddStatusCode(fallbackProbeResult.Value.StatusCode)
            .LogError();

        if (fallbackProbeResult.Value.StatusCode == HttpStatusCode.Unauthorized)
        {
            var publishResult = await Result.Try(() =>
                _eventPublisher.PublishAsync(
                    new PlexAccountInvalidatedNotification(
                        plexServerToken.PlexAccountId,
                        plexServerToken.PlexAccountDisplayName
                    ),
                    Mode.WaitForAll,
                    cancellationToken
                )
            );
            publishResult.LogIfFailed();
        }

        return fallbackFailure;
    }

    private async Task<Result<ProbeResult>> ProbeDownloadUrl(string downloadUrl, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        // The factory default HttpClient.Timeout is 100 seconds per attempt. Bound the
        // availability probe with its own deadline so a hung server cannot stall the caller,
        // while leaving the caller's cancellation token untouched.
        using var probeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeTimeout.CancelAfter(_probeTimeout);
        var responseResult = await _httpClient.SendResultAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            probeTimeout.Token
        );

        if (responseResult.IsCancelled && cancellationToken.IsCancellationRequested)
            return responseResult.ToResult<ProbeResult>();

        if (responseResult.HasError<ExceptionalError>())
        {
            if (probeTimeout.IsCancellationRequested || responseResult.Has408RequestTimeout())
                return ProbeTimedOut();
            return responseResult.ToResult<ProbeResult>();
        }

        using var response = responseResult.ToHttpResponseMessage(request);
        if (response.StatusCode == HttpStatusCode.RequestTimeout)
            return ProbeTimedOut();
        if (responseResult.IsFailed && responseResult.IsServerUnreachable())
            return Result.Fail<ProbeResult>(responseResult.Errors);
        var passRequired =
            response.StatusCode == HttpStatusCode.Forbidden
            && await RequiresPlexPass(response.Content, probeTimeout.Token);
        if (cancellationToken.IsCancellationRequested)
            return ResultExtensions.TaskIsCancelled(nameof(ProbeDownloadUrl)).ToResult<ProbeResult>();
        if (probeTimeout.IsCancellationRequested)
            return ProbeTimedOut();
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var isMedia =
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent
            && response.Content.Headers.ContentLength != 0
            && mediaType is not null
            && (
                mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
                || mediaType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
                || mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                || mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)
            );
        return Result.Ok(new ProbeResult(response.StatusCode, response.IsSuccessStatusCode, passRequired, isMedia));
    }

    private static Result<ProbeResult> ProbeTimedOut() =>
        ResultExtensions.Create408RequestTimeoutError("Direct download URL probe timed out.").ToResult<ProbeResult>();

    private static async Task<bool> RequiresPlexPass(HttpContent content, CancellationToken cancellationToken)
    {
        // Only inspect small denial responses. Never propagate arbitrary server content to task logs.
        const int maxBytes = 4096;
        if (content.Headers.ContentLength is 0 or > maxBytes)
            return false;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await content.LoadIntoBufferAsync(maxBytes, timeout.Token);
            var body = await content.ReadAsStringAsync(timeout.Token);
            return body.Contains(
                    "Downloading requires a Remote Watch Pass or Plex Pass",
                    StringComparison.OrdinalIgnoreCase
                ) || body.Contains("Downloading requires a Plex Pass", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
            when (ex is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
        {
            // An unreadable denial still has a valid HTTP status.
            return false;
        }
    }

    private sealed record ProbeResult(
        HttpStatusCode StatusCode,
        bool IsSuccessStatusCode,
        bool PassRequired,
        bool IsMedia
    );
}
