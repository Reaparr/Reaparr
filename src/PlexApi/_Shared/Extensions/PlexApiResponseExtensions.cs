using System.Net;
using System.Text.Json;
using Reaparr.PlexSdkPilot.Client;

namespace Reaparr.PlexApi;

public static class PlexApiResponseExtensions
{
    private static readonly ILogger _log = LogFactory.Create(typeof(PlexApiResponseExtensions));

    /// <summary>
    /// Converts a typed Plex SDK operation into a <see cref="Result{T}"/>, deserializing the payload on any 2xx response
    /// and preserving HTTP status metadata, Plex errors, cancellation, timeout, and error logging.
    /// </summary>
    public static async Task<Result<T>> ToResponse<T>(this Task<IApiResponse<T>> operation)
        where T : class
    {
        var result = await Result
            .Try(async Task<Result<T>> () =>
            {
                var response = await operation.ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return ToFailureResult<T>(response);

                if (IsBadGatewayOrHtmlSuccess(response))
                    return Result.Fail<T>("Server responded with Bad Gateway").Add502BadGatewayError().LogError();

                if (typeof(T) != typeof(Stream) && string.IsNullOrWhiteSpace(response.RawContent))
                    return Result.Fail<T>("Plex returned an empty response").Add502BadGatewayError().LogError();

                var value = response.Deserialize();
                if (value is null)
                    return Result.Fail<T>("Plex returned an empty response").Add502BadGatewayError().LogError();

                return Result.Ok(value).AddStatusCode(response.StatusCode);
            })
            .ConfigureAwait(false);

        return ClassifyException(result);
    }

    /// <summary>
    /// Converts a bodyless Plex SDK operation into a <see cref="Result"/>, preserving HTTP status metadata,
    /// Plex errors, cancellation, timeout, and error logging.
    /// </summary>
    public static async Task<Result> ToResponse(this Task<IApiResponse> operation)
    {
        var result = await Result
            .Try(async Task<Result> () =>
            {
                var response = await operation.ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return ToFailureResult(response);

                if (IsBadGatewayOrHtmlSuccess(response))
                    return Result.Fail("Server responded with Bad Gateway").Add502BadGatewayError().LogError();

                return Result.Ok().AddStatusCode(response.StatusCode);
            })
            .ConfigureAwait(false);

        return ClassifyException(result);
    }

    private static bool IsBadGatewayOrHtmlSuccess(IApiResponse response) =>
        response.ContentHeaders.ContentType?.MediaType == ContentType.TextHtml
        || (!string.IsNullOrEmpty(response.RawContent) && response.RawContent.Contains("Bad Gateway"));

    private static Result<T> ClassifyException<T>(Result<T> result)
    {
        if (result.IsSuccess || result.Errors[0] is not ExceptionalError error)
            return result;

        return error.Exception switch
        {
            Polly.Timeout.TimeoutRejectedException => result.Add408RequestTimeoutError().LogWarning(),
            TaskCanceledException { InnerException: TimeoutException timeoutException } => Result
                .Fail<T>(new ExceptionalError(timeoutException))
                .Add408RequestTimeoutError()
                .LogWarning(),
            OperationCanceledException oce when oce.CancellationToken.IsCancellationRequested => ResultExtensions
                .TaskIsCancelled(nameof(ToResponse))
                .ToResult<T>(),
            OperationCanceledException oce => Result
                .Fail<T>(new ExceptionalError(new TimeoutException(oce.Message, oce)))
                .Add408RequestTimeoutError()
                .LogWarning(),
            HttpRequestException => result.Add502BadGatewayError().LogWarning(),
            // JsonException and unexpected failures stay unmapped (non-502) and are logged as errors.
            _ => result.LogError(),
        };
    }

    private static Result ClassifyException(Result result)
    {
        if (result.IsSuccess || result.Errors[0] is not ExceptionalError error)
            return result;

        return error.Exception switch
        {
            Polly.Timeout.TimeoutRejectedException => result.Add408RequestTimeoutError().LogWarning(),
            TaskCanceledException { InnerException: TimeoutException timeoutException } => Result
                .Fail(new ExceptionalError(timeoutException))
                .Add408RequestTimeoutError()
                .LogWarning(),
            OperationCanceledException oce when oce.CancellationToken.IsCancellationRequested =>
                ResultExtensions.TaskIsCancelled(nameof(ToResponse)),
            OperationCanceledException oce => Result
                .Fail(new ExceptionalError(new TimeoutException(oce.Message, oce)))
                .Add408RequestTimeoutError()
                .LogWarning(),
            HttpRequestException => result.Add502BadGatewayError().LogWarning(),
            // JsonException and unexpected failures stay unmapped (non-502) and are logged as errors.
            _ => result.LogError(),
        };
    }

    private static Result<T> ToFailureResult<T>(IApiResponse response)
    {
        var result = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Result.Fail<T>("Unauthorized").AddPlex401UnauthorizedError(),
            HttpStatusCode.RequestTimeout => Result.Fail<T>("Request timed out").Add408RequestTimeoutError(),
            var code => Result.Fail<T>("Plex request failed").AddStatusCode(code),
        };

        return result.WithErrors(ParsePlexErrors(response)).LogWarning();
    }

    private static Result ToFailureResult(IApiResponse response)
    {
        var result = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Result.Fail("Unauthorized").AddPlex401UnauthorizedError(),
            HttpStatusCode.RequestTimeout => Result.Fail("Request timed out").Add408RequestTimeoutError(),
            var code => Result.Fail("Plex request failed").AddStatusCode(code),
        };

        return result.WithErrors(ParsePlexErrors(response)).LogWarning();
    }

    private static List<PlexError> ParsePlexErrors(IApiResponse response)
    {
        if (response.ContentHeaders.ContentType?.MediaType == ContentType.TextHtml)
            return
            [
                new PlexError(response.ReasonPhrase ?? "Unknown Reason")
                {
                    Code = (int)response.StatusCode,
                    Status = (int)response.StatusCode,
                },
            ];

        if (string.IsNullOrWhiteSpace(response.RawContent))
            return [];

        try
        {
            var errors = JsonSerializer.Deserialize<PlexErrorsResponseDTO>(response.RawContent)?.Errors;
            return errors
                ?.Select(error => new PlexError(error.Message) { Code = error.Code, Status = error.Status })
                .ToList()
                ?? [];
        }
        catch (JsonException ex)
        {
            _log.Here()
                .Warning(
                    ex,
                    "Failed to parse Plex error payload for HTTP {StatusCode} response",
                    (int)response.StatusCode
                );
            return [];
        }
    }
}
