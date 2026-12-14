using System.Net;

namespace Reaparr.Application;

/// <summary>
/// Some <see cref="PlexServer"/> need a download=1 param, and some explicitly don't.
/// This command returns the valid DownloadURL containing either download=1 query or not
/// </summary>
public record GetDirectDownloadUrlResult(string DownloadUrl, PlexServerToken PlexServerToken);

public record GetDirectDownloadUrlCommand(int PlexServerId, string FileLocationUrl)
    : ICommand<Result<GetDirectDownloadUrlResult>>;

public class GetDirectDownloadUrlCommandValidator : AbstractValidator<GetDirectDownloadUrlCommand>
{
    public GetDirectDownloadUrlCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
        RuleFor(x => x.FileLocationUrl).NotEmpty();
    }
}

public class GetDirectDownloadUrlCommandHandler
    : ICommandHandler<GetDirectDownloadUrlCommand, Result<GetDirectDownloadUrlResult>>
{
    private readonly HttpClient _httpClient;
    private readonly IReaparrDbContext _dbContext;
    private readonly IEventPublisher _eventPublisher;

    public GetDirectDownloadUrlCommandHandler(
        IHttpClientFactory httpClientFactory,
        IReaparrDbContext dbContext,
        IEventPublisher eventPublisher
    )
    {
        _httpClient = httpClientFactory.CreateClient();
        _dbContext = dbContext;
        _eventPublisher = eventPublisher;
    }

    public async Task<Result<GetDirectDownloadUrlResult>> ExecuteAsync(
        GetDirectDownloadUrlCommand command,
        CancellationToken cancellationToken
    )
    {
        var downloadUrlResult = await _dbContext.GetDownloadUrl(
            command.PlexServerId,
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
        var responseResult = await _httpClient.SendResultAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken
        );

        if (responseResult.IsCancelled)
        {
            if (cancellationToken.IsCancellationRequested || !responseResult.Has408RequestTimeout())
                return responseResult.ToResult<ProbeResult>();

            return Result.Fail<ProbeResult>(
                new Error("Direct download URL probe timed out.")
                    .WithMetadata(ResultExtensions.StatusCodeName, (int)HttpStatusCode.RequestTimeout)
                    .CausedBy(responseResult.Errors)
            );
        }

        if (responseResult.IsFailed && responseResult.IsServerUnreachable())
            return Result.Fail<ProbeResult>(responseResult.Errors);

        if (responseResult.IsFailed)
        {
            var statusCode = (HttpStatusCode)responseResult.ToResult().FindStatusCode();
            return Result.Ok(new ProbeResult(statusCode, (int)statusCode is >= 200 and <= 299));
        }

        using var response = responseResult.Value;
        return Result.Ok(new ProbeResult(response.StatusCode, response.IsSuccessStatusCode));
    }

    private sealed record ProbeResult(HttpStatusCode StatusCode, bool IsSuccessStatusCode);
}
