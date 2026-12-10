using Moq.Contrib.HttpClient;

namespace Reaparr.IntegrationTests;

public class ValidateCredentialsIntegrationTests : BaseIntegrationTests
{
    [Test]
    public async Task ShouldValidatePlexAccount_WhenGivenValidCredentials()
    {
        // Arrange
        var seed = new Seed(22453);
        using var container = await CreateContainer(seed, config =>
        {
            config.HttpClientOptions = (x, _) =>
            {
                x.SetupRequest(HttpMethod.Post, "https://plex.tv/api/v2/users/signin")
                    .ReturnsResponse(
                        HttpStatusCode.Created,
                        """{"id":42,"uuid":"example-account-42","username":"alex","title":"Alex","friendlyName":"Alex","email":"alex@example.test","authToken":"example-account-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false,"pastSubscriptions":[],"trials":[]}""",
                        "application/json"
                    );
            };
        });

        var plexAccount = FakeData.GetPlexAccount(26346).Generate();
        var plexAccountDTO = plexAccount.ToDTO();

        // Act
        var client = container.GetApiClient();
        await client.SignIn();

        var response = await client.POSTAsync<
            ValidatePlexCredentialsEndpoint,
            ValidatePlexCredentialsEndpointRequest,
            ResultDTO<ValidatePlexCredentialsDTO>
        >(
            new ValidatePlexCredentialsEndpointRequest
            {
                ClientId = Guid.NewGuid().ToString(),
                DisplayName = plexAccountDTO.DisplayName,
                Username = plexAccountDTO.Username,
                Password = plexAccountDTO.Password,
                VerificationCode = plexAccountDTO.VerificationCode,
            }
        );
        response.Response.StatusCode.ShouldBe(
            HttpStatusCode.OK,
            string.Join("; ", response.Result.Errors.Select(x => x.Message))
        );
        var result = response.Result;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.IsValidated.ShouldBeTrue();
        result.Value.IsUnAuthorized.ShouldBeFalse();
        result.Value.AuthenticationToken.ShouldBe("example-account-token");
    }

    [Test]
    public async Task ShouldReturnFailedResultWithErrorsButNot401_WhenGivenInValidCredentials()
    {
        // Arrange
        var seed = new Seed(4347564);
        using var container = await CreateContainer(seed, config =>
            config.HttpClientOptions = (x, _) =>
            {
                x.SetupRequest(HttpMethod.Post, "https://plex.tv/api/v2/users/signin")
                    .ReturnsAsync(
                        (HttpRequestMessage req, CancellationToken _) =>
                            FakePlexApiData
                                .PostUsersSignInDataResponse(HttpStatusCode.Unauthorized, seed, req)
                                .RawResponse
                    );
            }
        );

        var plexAccount = FakeData.GetPlexAccount(4347564).Generate();
        var plexAccountDTO = plexAccount.ToDTO();

        // Act
        var client = container.GetApiClient();
        await client.SignIn();

        var response = await client.POSTAsync<
            ValidatePlexCredentialsEndpoint,
            ValidatePlexCredentialsEndpointRequest,
            ResultDTO<ValidatePlexCredentialsDTO>
        >(
            new ValidatePlexCredentialsEndpointRequest
            {
                ClientId = Guid.NewGuid().ToString(),
                DisplayName = plexAccountDTO.DisplayName,
                Username = plexAccountDTO.Username,
                Password = plexAccountDTO.Password,
                VerificationCode = plexAccountDTO.VerificationCode,
            }
        );
        response.Response.IsSuccessStatusCode.ShouldBeTrue();
        var result = response.Result;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.IsUnAuthorized.ShouldBeTrue();
        response.Response.StatusCode.ShouldNotBe(HttpStatusCode.Unauthorized);
    }
}
