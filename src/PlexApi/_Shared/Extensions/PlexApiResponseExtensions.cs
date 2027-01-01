using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using OpenPlexApi.Client;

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
        IApiResponse<T>? receivedResponse = null;
        var result = await Result
            .Try(async Task<Result<T>> () =>
            {
                var response = await operation.ConfigureAwait(false);
                receivedResponse = response;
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

        if (
            receivedResponse is not null
            && result.IsFailed
            && result.Errors[0] is ExceptionalError { Exception: JsonException exception }
        )
        {
            _log.Here()
                .Error(
                    "Plex JSON deserialization failed for {ResponseType} at line {JsonLine}, byte {JsonBytePosition}; response length {ResponseLength}",
                    typeof(T).FullName,
                    exception.LineNumber,
                    exception.BytePositionInLine,
                    receivedResponse.RawContent.Length
                );
            return result;
        }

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
        string.Equals(
            response.ContentHeaders.ContentType?.MediaType,
            ContentType.TextHtml,
            StringComparison.OrdinalIgnoreCase
        ) || response.RawContent.Trim() is "Bad Gateway" or "502 Bad Gateway";

    private static Result<T> ClassifyException<T>(Result<T> result)
    {
        if (result.IsSuccess || result.Errors[0] is not ExceptionalError error)
            return result;

        return error.Exception switch
        {
            // A timed-out request has no authoritative response and is not an unexpected exception.
            Polly.Timeout.TimeoutRejectedException or TaskCanceledException { InnerException: TimeoutException } =>
                LogTransport(ResultExtensions.Create408RequestTimeoutError("Plex request timed out").ToResult<T>()),
            OperationCanceledException oce when oce.CancellationToken.IsCancellationRequested => ResultExtensions
                .TaskIsCancelled(nameof(ToResponse))
                .ToResult<T>()
                .LogWarning(),
            OperationCanceledException => LogTransport(
                ResultExtensions.Create408RequestTimeoutError("Plex request timed out").ToResult<T>()
            ),
            HttpRequestException httpException
                when TryGetExpectedTransportErrorMessage(httpException, out var transportMessage) => LogTransport(
                Result.Fail<T>(transportMessage).Add502BadGatewayError()
            ),
            HttpRequestException => result.Add502BadGatewayError().LogWarning(),
            // JsonException and unexpected failures stay unmapped (non-502) and are logged as errors.
            _ => result.LogError(),
        };

        static Result<T> LogTransport(Result<T> failure) =>
            typeof(T) == typeof(OpenPlexApi.Model.IdentityResponse) ? failure.LogDebug() : failure.LogWarning();
    }

    private static Result ClassifyException(Result result)
    {
        if (result.IsSuccess || result.Errors[0] is not ExceptionalError error)
            return result;

        return error.Exception switch
        {
            // A timed-out request has no authoritative response and is not an unexpected exception.
            Polly.Timeout.TimeoutRejectedException or TaskCanceledException { InnerException: TimeoutException } =>
                ResultExtensions.Create408RequestTimeoutError("Plex request timed out").LogWarning(),
            OperationCanceledException oce when oce.CancellationToken.IsCancellationRequested => ResultExtensions
                .TaskIsCancelled(nameof(ToResponse))
                .LogWarning(),
            OperationCanceledException => ResultExtensions
                .Create408RequestTimeoutError("Plex request timed out")
                .LogWarning(),
            HttpRequestException httpException
                when TryGetExpectedTransportErrorMessage(httpException, out var transportMessage) => Result
                .Fail(transportMessage)
                .Add502BadGatewayError()
                .LogWarning(),
            HttpRequestException => result.Add502BadGatewayError().LogWarning(),
            // JsonException and unexpected failures stay unmapped (non-502) and are logged as errors.
            _ => result.LogError(),
        };
    }

    private static bool TryGetExpectedTransportErrorMessage(HttpRequestException exception, out string message)
    {
        if (exception.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            message = "Plex server refused the connection";
            return true;
        }

        if (
            exception.HttpRequestError
                is HttpRequestError.NameResolutionError
                    or HttpRequestError.ConnectionError
                    or HttpRequestError.SecureConnectionError
                    or HttpRequestError.ProxyTunnelError
                    or HttpRequestError.ResponseEnded
            || exception.InnerException is SocketException or AuthenticationException or IOException
        )
        {
            message = $"Plex server could not be reached: {exception.Message}";
            return true;
        }

        message = string.Empty;
        return false;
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
        if (
            string.Equals(
                response.ContentHeaders.ContentType?.MediaType,
                ContentType.TextHtml,
                StringComparison.OrdinalIgnoreCase
            )
        )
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
                ?.OfType<PlexErrorDTO>()
                .Select(error => new PlexError(error.Message) { Code = error.Code, Status = error.Status })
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
