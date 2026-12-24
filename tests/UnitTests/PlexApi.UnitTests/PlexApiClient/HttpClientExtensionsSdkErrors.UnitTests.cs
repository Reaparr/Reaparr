using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Reaparr.PlexApi.Contracts;

namespace Reaparr.PlexApi.UnitTests;

public class HttpClientExtensionsSdkErrorsUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(1001)]
    [Arguments(PlexErrorCodes.EnterVerificationCode)]
    [Arguments(PlexErrorCodes.InvalidVerificationCode)]
    public async Task ShouldPreserveUnauthorizedAndPlexErrorCode_WhenGeneratedAuthenticationFails(int code)
    {
        // Arrange
        using var httpClientFixture = new PlexApiHttpClientFixture(Log);
        var factory = httpClientFixture.CreateFactory(new UnauthorizedHandler(code));
        using var client = factory.CreateTvClient(clientId: "test-client");

        // Act
        var result = await client
            .PlexTvV2Authentication.PostUsersSignInDataAsync(
                "test-user",
                "test-password",
                cancellationToken: CancellationToken
            )
            .ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(3);
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
        var error = result.Errors.OfType<PlexError>().Single();
        error.Code.ShouldBe(code);
        error.Status.ShouldBe(401);
        error.Message.ShouldBe("Authentication rejected");
        result.HasError<ExceptionalError>(out _).ShouldBeFalse();
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.BadGateway)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task ShouldPreserveStatusAndCompletion_WhenGeneratedSdkReceivesHtmlError(HttpStatusCode status)
    {
        // Arrange
        var terminal = new HtmlResponseHandler(status, "TeXt/HtMl");
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(terminal);
        using var client = factory.CreateTvClient(clientId: "html-regression");

        // Act
        var result = await client
            .PlexTvV2Authentication.PostUsersSignInDataAsync(
                "test-user",
                "test-password",
                cancellationToken: CancellationToken
            )
            .ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(3);
        if (status == HttpStatusCode.Unauthorized)
        {
            result.HasPlex401UnauthorizedError().ShouldBeTrue();
            result.HasError<ExceptionalError>(out _).ShouldBeFalse();
        }
        else
        {
            result.GetStatusCodeReason()!.Metadata[ResultExtensions.StatusCodeName].ShouldBe((int)status);
        }

        var error = result.Errors.OfType<PlexError>().Single();
        error.Code.ShouldBe((int)status);
        error.Status.ShouldBe((int)status);
        error.Message.ShouldBe("HTML upstream error");
        terminal.RequestCount.ShouldBe(1);
    }

    [Test]
    [Arguments("text/html")]
    [Arguments("TeXt/HtMl")]
    public async Task ShouldNotFabricateSuccess_WhenSuccessfulHttpResponseContainsHtml(string mediaType)
    {
        // Arrange
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(new HtmlResponseHandler(HttpStatusCode.OK, mediaType));
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(502).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldReturn502_WhenBodylessSuccessfulResponseContainsMixedCaseHtml()
    {
        // Arrange
        using var request = new HttpRequestMessage(HttpMethod.Delete, "http://plex.test/item");
        using var content = new StringContent("<html>proxy failure</html>", Encoding.UTF8, "TeXt/HtMl");
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Content = content;
        OpenPlexApi.Client.IApiResponse apiResponse = new OpenPlexApi.Client.ApiResponse(
            request,
            response,
            "<html>proxy failure</html>",
            "/item",
            DateTime.UtcNow,
            OpenPlexApi.Client.HostConfiguration.CreateDefaultJsonSerializerOptions()
        );

        // Act
        var result = await Task.FromResult(apiResponse).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(502).ShouldBeTrue();
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("null")]
    public async Task ShouldReturn502_WhenTypedSuccessResponseHasEmptyOrNullPayload(string body)
    {
        // Arrange
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(HttpStatusCode.OK, body);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Has502BadGatewayError().ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
    }

    [Test]
    [Arguments("Bad Gateway")]
    [Arguments("  502 Bad Gateway  ")]
    public async Task ShouldReturn502_WhenSuccessfulResponseContainsPlainProxyError(string body)
    {
        // Arrange
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(HttpStatusCode.OK, body);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Has502BadGatewayError().ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveUnauthorizedAndValidDetails_WhenErrorEntriesContainNull(bool includeValidError)
    {
        // Arrange
        var body = includeValidError
            ? """{"errors":[null,{"code":1001,"status":401,"message":"Authentication rejected"},null]}"""
            : """{"errors":[null]}""";
        using var fixture = new PlexApiHttpClientFixture(Log);
        var factory = fixture.CreateFactory(HttpStatusCode.Unauthorized, body);
        using var client = factory.CreateTvClient("test-token", "test-client");

        // Act
        var result = await client
            .PlexTvV2Authentication.GetTokenDetailsAsync(cancellationToken: CancellationToken)
            .ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(includeValidError ? 3 : 2);
        result.HasPlex401UnauthorizedError().ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
        result
            .Errors.OfType<PlexError>()
            .Select(error => (error.Code, error.Status, error.Message))
            .ShouldBe(includeValidError ? [(1001, 401, "Authentication rejected")] : []);
    }

    [Test]
    [Arguments(SocketError.ConnectionRefused)]
    [Arguments(SocketError.HostNotFound)]
    [Arguments(SocketError.TryAgain)]
    [Arguments(SocketError.HostUnreachable)]
    [Arguments(SocketError.NetworkUnreachable)]
    [Arguments(SocketError.TimedOut)]
    [Arguments(SocketError.ConnectionReset)]
    public async Task ShouldReturn502WithoutExceptionalError_WhenPlexTransportSocketFails(SocketError socketError)
    {
        // Arrange
        var exception = new HttpRequestException(
            $"Connection failed ({socketError})",
            new SocketException((int)socketError)
        );

        // Act
        var typedResult = await Task.FromException<OpenPlexApi.Client.IApiResponse<OpenPlexApi.Model.IdentityResponse>>(
                exception
            )
            .ToResponse();
        var bodylessResult = await Task.FromException<OpenPlexApi.Client.IApiResponse>(exception).ToResponse();

        // Assert
        foreach (var result in new[] { typedResult.ToResult(), bodylessResult })
        {
            result.IsFailed.ShouldBeTrue();
            result.Has502BadGatewayError().ShouldBeTrue();
            result.HasError<ExceptionalError>().ShouldBeFalse();
        }
    }

    [Test]
    [Arguments(HttpRequestError.NameResolutionError)]
    [Arguments(HttpRequestError.ConnectionError)]
    [Arguments(HttpRequestError.SecureConnectionError)]
    [Arguments(HttpRequestError.ProxyTunnelError)]
    [Arguments(HttpRequestError.ResponseEnded)]
    public async Task ShouldReturn502WithoutExceptionalError_WhenPlexHttpRequestErrorIsExpectedTransportFailure(
        HttpRequestError requestError
    )
    {
        // Arrange
        var exception = new HttpRequestException(requestError, $"Transport failed ({requestError})");

        // Act
        var typedResult = await Task.FromException<OpenPlexApi.Client.IApiResponse<OpenPlexApi.Model.IdentityResponse>>(
                exception
            )
            .ToResponse();
        var bodylessResult = await Task.FromException<OpenPlexApi.Client.IApiResponse>(exception).ToResponse();

        // Assert
        foreach (var result in new[] { typedResult.ToResult(), bodylessResult })
        {
            result.IsFailed.ShouldBeTrue();
            result.Has502BadGatewayError().ShouldBeTrue();
            result.HasError<ExceptionalError>().ShouldBeFalse();
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReturn502WithoutExceptionalError_WhenPlexTlsOrStreamTransportFails(bool tlsFailure)
    {
        // Arrange
        Exception inner = tlsFailure
            ? new AuthenticationException("The remote certificate is invalid")
            : new IOException("Unable to read data from the transport connection");
        var exception = new HttpRequestException("Transport error", inner);

        // Act
        var typedResult = await Task.FromException<OpenPlexApi.Client.IApiResponse<OpenPlexApi.Model.IdentityResponse>>(
                exception
            )
            .ToResponse();
        var bodylessResult = await Task.FromException<OpenPlexApi.Client.IApiResponse>(exception).ToResponse();

        // Assert
        foreach (var result in new[] { typedResult.ToResult(), bodylessResult })
        {
            result.IsFailed.ShouldBeTrue();
            result.Has502BadGatewayError().ShouldBeTrue();
            result.HasError<ExceptionalError>().ShouldBeFalse();
        }
    }

    private sealed class HtmlResponseHandler(HttpStatusCode status, string mediaType = "text/html") : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestCount++;
            var response = new HttpResponseMessage(status)
            {
                RequestMessage = request,
                ReasonPhrase = "HTML upstream error",
                Content = new StringContent("<html>upstream error</html>", Encoding.UTF8, mediaType),
            };
            return Task.FromResult(response);
        }
    }

    private sealed class UnauthorizedHandler(int code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    RequestMessage = request,
                    Content = new StringContent(
                        $"{{\"errors\":[{{\"code\":{code},\"message\":\"Authentication rejected\",\"status\":401}}]}}",
                        Encoding.UTF8,
                        "application/json"
                    ),
                }
            );
    }
}
