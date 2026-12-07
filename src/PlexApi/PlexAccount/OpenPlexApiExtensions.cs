using System.Net;
using Microsoft.Kiota.Abstractions;
using OpenPlexApi.Models;
using Polly.Timeout;

namespace Reaparr.PlexApi;

internal static class OpenPlexApiExtensions
{
    internal static async Task<Result<T>> ToResponse<T>(this Task<T?> operation, CancellationToken ct)
        where T : UserPlexAccount
    {
        try
        {
            var account = await operation.ConfigureAwait(false);
            return account is null
                ? Result.Fail<T>("Plex returned no account").Add502BadGatewayError()
                : Result.Ok(account);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ResultExtensions.TaskIsCancelled(nameof(ToResponse)).ToResult<T>();
        }
        catch (ApiException error) when (error.ResponseStatusCode >= 300)
        {
            var result = (HttpStatusCode)error.ResponseStatusCode switch
            {
                HttpStatusCode.Unauthorized => Result.Fail<T>("Unauthorized").AddPlex401UnauthorizedError(),
                HttpStatusCode.RequestTimeout => Result.Fail<T>("Request timed out").Add408RequestTimeoutError(),
                var code => Result.Fail<T>("Request failed").AddStatusCode(code),
            };
            var errors = error switch
            {
                UnauthorizedErrorResponse unauthorized => unauthorized.Errors,
                BadRequestErrorResponse badRequest => badRequest.Errors,
                _ => null,
            };
            if (errors is not null)
                foreach (var item in errors)
                    result.WithError(
                        new PlexError(item.Message ?? "Plex request failed")
                        {
                            Code = item.Code.GetValueOrDefault(),
                            Status = item.Status ?? error.ResponseStatusCode,
                        }
                    );
            return result;
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutRejectedException)
        {
            return Result.Fail<T>("Plex request timed out").Add408RequestTimeoutError();
        }
        catch (Exception)
        {
            return Result.Fail<T>("Plex response could not be read").Add502BadGatewayError();
        }
    }
}
