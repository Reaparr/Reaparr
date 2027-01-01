using System.Collections.Concurrent;
using System.Net;
using System.Text;
using OpenPlexApi.Client;
using OpenPlexApi.Model;
using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.PlexApi.UnitTests;

public class PlexApiClientFactoryExecutionUnitTests : BaseUnitTest
{
    private readonly PlexApiHttpClientFixture _httpClientFixture;

    public PlexApiClientFactoryExecutionUnitTests()
    {
        _httpClientFixture = new PlexApiHttpClientFixture(Log);
    }

    [After(Test)]
    public void CleanupHttpClientFixture() => _httpClientFixture.Dispose();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReportFinalAccountOutcome_WhenFirstAttemptReturns503(bool retryTimesOut)
    {
        // Arrange
        var transport = new SequenceHandler(attempt =>
            attempt switch
            {
                0 => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                _ when retryTimesOut => throw new Polly.Timeout.TimeoutRejectedException("attempt timeout"),
                _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"id":42,"uuid":"user-42","username":"alex","title":"Alex","friendlyName":"Alex","email":"alex@example.test","authToken":"returned-token","joinedAt":1577836800,"hasPassword":true,"twoFactorEnabled":false}""",
                        Encoding.UTF8,
                        "application/json"
                    ),
                },
            }
        );
        var factory = _httpClientFixture.CreateFactory(transport);

        // Act
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        // Assert
        transport.Requests.Count.ShouldBe(retryTimesOut ? 4 : 2);
        result.IsSuccess.ShouldBe(!retryTimesOut);
        if (retryTimesOut)
            result.HasStatusCode(408).ShouldBeTrue();
        else
            result.Value.AuthenticationToken.ShouldBe("returned-token");
        result.HasStatusCode(503).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldRetryTokenValidationUsingDefaultPollyPolicy_WhenServiceUnavailablePersists()
    {
        // Arrange
        var transport = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var factory = _httpClientFixture.CreateFactory(transport);

        // Act
        var result = await new ValidatePlexTvTokenCommandHandler(Log, factory).ExecuteAsync(
            new ValidatePlexTokenCommand("auth-token"),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(503).ShouldBeTrue();
        transport.Requests.Count.ShouldBe(4);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldNotReplaySignInPost_WhenServiceUnavailableOrTransportFails(bool throwTransportError)
    {
        // Arrange
        var transport = new SequenceHandler(_ =>
            throwTransportError
                ? throw new HttpRequestException("transient network failure")
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("""{"errors":[{"code":503,"status":503,"message":"Unavailable"}]}"""),
                }
        );
        var factory = _httpClientFixture.CreateFactory(transport);

        // Act
        var result = await new PlexSignInCommandHandler(Log, factory).ExecuteAsync(
            new PlexSignInCommand
            {
                ClientId = "sample-client",
                Username = "login@example.test",
                Password = "fixture-password",
                VerificationCode = string.Empty,
            },
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        transport.Requests.Count.ShouldBe(1);
        transport.Requests.Single().Method.ShouldBe(HttpMethod.Post);
        if (throwTransportError)
        {
            result.HasStatusCode(502).ShouldBeTrue();
            result
                .Errors.OfType<ExceptionalError>()
                .Single()
                .Exception.Message.ShouldContain("transient network failure");
        }
        else
        {
            result.HasStatusCode(503).ShouldBeTrue();
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReturn408AndLogRequestedLevel_WhenPlexRequestTimesOut(bool pollyTimeout)
    {
        // Arrange
        Exception exception = pollyTimeout
            ? new Polly.Timeout.TimeoutRejectedException("attempt timeout")
            : new TaskCanceledException("transport timeout");
        using var logContext = TestCorrelator.CreateContext();

        // Act
        var result = await Task.FromException<IApiResponse<LibrarySectionListingResponse>>(exception).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Has408RequestTimeout().ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
        TestCorrelator.GetLogEventsFromCurrentContext().Select(x => x.Level).ShouldBe([LogEventLevel.Warning]);
    }

    [Test]
    [Arguments(408)]
    [Arguments(502)]
    public async Task ShouldKeepTransportStatusWithoutWarning_WhenIdentityProbeFails(int status)
    {
        using var logContext = TestCorrelator.CreateContext();
        Exception failure =
            status == 408
                ? new Polly.Timeout.TimeoutRejectedException("probe timeout")
                : new HttpRequestException(HttpRequestError.ConnectionError, "probe failed");

        var result = await Task.FromException<IApiResponse<IdentityResponse>>(failure).ToResponse();

        result.IsFailed.ShouldBeTrue();
        result.GetStatusCode().ShouldBe(status);
        result.HasError<ExceptionalError>().ShouldBeFalse();
        TestCorrelator.GetLogEventsFromCurrentContext().Where(x => x.Level >= LogEventLevel.Warning).ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldReturnSuccessfulSdkResponseAndStatusMetadata_WhenIdentityEndpointSucceeds()
    {
        // Arrange
        var handler = new SequenceHandler(_ => CreateIdentityResponse(HttpStatusCode.OK));
        var factory = _httpClientFixture.CreateFactory(handler);

        // Act
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull();
        result.GetStatusCodeReason()!.GetStatusCode().ShouldBe((int)HttpStatusCode.OK);
        handler.Requests.Count.ShouldBe(1);
        var sentRequest = handler.Requests.Single();
        sentRequest.RequestUri!.AbsolutePath.ShouldBe("/identity");
        sentRequest.Headers.Contains("X-Plex-Token").ShouldBeFalse();
    }

    [Test]
    public async Task ShouldKeepEveryLibraryItem_WhenOriginalTitleFlagsIncludeTheInheritedValue()
    {
        // Arrange
        const string listing = """
            {"MediaContainer":{"size":3,"Metadata":[
                {"ratingKey":"41","type":"movie","title":"Inherited","useOriginalTitle":"-1"},
                {"ratingKey":"42","type":"movie","title":"Disabled","useOriginalTitle":"0"},
                {"ratingKey":"43","type":"movie","title":"Enabled","useOriginalTitle":"1"}
            ]}}
            """;
        var factory = _httpClientFixture.CreateFactory(HttpStatusCode.OK, listing);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.Content.ListContentAsync(1, cancellationToken: CancellationToken).ToResponse();

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var items = result.Value.MediaContainer.ShouldNotBeNull().Metadata.ShouldNotBeNull();
        items.Select(x => x.ToMediaItemDTO().RatingKey).ShouldBe([41, 42, 43]);
    }

    [Test]
    public async Task ShouldNotReplayUnsafeOperation_WhenAuthenticatedPostFails()
    {
        // Arrange
        var handler = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("{\"error\":\"offline\"}", Encoding.UTF8, "application/json"),
        });
        var factory = _httpClientFixture.CreateFactory(handler);

        // Act
        using var client = factory.CreateTvClient("token-a", "client-id");
        var result = await client
            .PlexTvV2Authentication.PostUsersSignInDataAsync("user", "pass", cancellationToken: CancellationToken)
            .ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(2);
        result
            .GetStatusCodeReason()!
            .Metadata[ResultExtensions.StatusCodeName]
            .ShouldBe((int)HttpStatusCode.ServiceUnavailable);
        handler.Requests.Count.ShouldBe(1);
        handler.Requests.Single().Method.ShouldBe(HttpMethod.Post);
    }

    [Test]
    public async Task ShouldPreserveOriginalException_WhenDefaultRetryBudgetIsExhausted()
    {
        // Arrange
        var handler = new SequenceHandler(_ => throw new HttpRequestException("sentinel transport failure"));
        var factory = _httpClientFixture.CreateFactory(handler);

        // Act
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.HasStatusCode(502).ShouldBeTrue();
        result.Errors.OfType<ExceptionalError>().Single().Exception.Message.ShouldContain("sentinel transport failure");
        handler.Requests.Count.ShouldBe(4);
    }

    [Test]
    public async Task ShouldObserveCallerCancellationDuringBodyRead()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var bodyCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new CancellationObservingContent(bodyCancelled);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        var handler = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        var factory = _httpClientFixture.CreateFactory(handler);
        using var client = factory.CreateClient(
            new PlexApiClientOptions { ConnectionUrl = "http://plex.test", Timeout = 30 }
        );
        var operation = client.General.GetIdentityAsync(cancellation.Token).ToResponse();

        // Act
        await cancellation.CancelAsync();
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(2));

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        handler.CancellationTokens.ShouldContain(token => token.CanBeCanceled);
        await bodyCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        handler.Requests.Count.ShouldBe(1);
    }

    [Test]
    public async Task ShouldNotAllowAdditionalQueryToOverrideProtectedCredentialsOrPagingKeys()
    {
        // Arrange
        var handler = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"MediaContainer":{"size":0}}""", Encoding.UTF8, "application/json"),
        });
        var factory = _httpClientFixture.CreateFactory(handler);
        using var client = factory.CreateClient(
            "real-token",
            new PlexApiClientOptions
            {
                ConnectionUrl = "http://plex.test",
                AdditionalQuery =
                [
                    new("X-Plex-Token", "injected-token"),
                    new("token", "injected-token"),
                    new("authToken", "injected-token"),
                    new("X-Plex-Container-Start", "999"),
                    new("X-Plex-Container-Size", "5"),
                    new("view", "full"),
                    new("view", "thumb"),
                ],
            }
        );

        // Act
        var response = await client.Library.GetSectionFolderAsync(
            7,
            xPlexContainerStart: 10,
            xPlexContainerSize: 100,
            parent: new Option<string>("3706"),
            cancellationToken: CancellationToken
        );

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var sentRequest = handler.Requests.Single();
        sentRequest.Headers.GetValues("X-Plex-Token").Single().ShouldBe("real-token");
        var query = System.Web.HttpUtility.ParseQueryString(sentRequest.RequestUri!.Query);
        query["X-Plex-Token"].ShouldBeNull();
        query["token"].ShouldBeNull();
        query["authToken"].ShouldBeNull();
        query["X-Plex-Container-Start"].ShouldBe("10");
        query["X-Plex-Container-Size"].ShouldBe("100");
        query["parent"].ShouldBe("3706");
        query.GetValues("view").ShouldBe(["full", "thumb"]);
    }

    [Test]
    public async Task ShouldKeepServerUrlsIsolated_WhenOperationsRunConcurrently()
    {
        // Arrange
        var handler = new SequenceHandler(_ => CreateIdentityResponse(HttpStatusCode.OK));
        var factory = _httpClientFixture.CreateFactory(handler);
        var progressA = new List<HttpRequestRetryProgress>();
        var progressB = new List<HttpRequestRetryProgress>();

        async Task<Result<IdentityResponse>> SendAsync(string url, Action<HttpRequestRetryProgress> onProgress)
        {
            using var client = factory.CreateClient(
                new PlexApiClientOptions { ConnectionUrl = url, RetryProgressAction = onProgress }
            );
            return await client.General.GetIdentityAsync(CancellationToken).ToResponse();
        }

        // Act
        var results = await Task.WhenAll(
            SendAsync("http://plex-a.test", progressA.Add),
            SendAsync("http://plex-b.test", progressB.Add)
        );

        // Assert
        results.ShouldAllBe(result => result.IsSuccess && result.Errors.Count == 0);
        handler.Requests.Count.ShouldBe(2);
        handler.Requests.Select(request => request.RequestUri!.Host).Order().ShouldBe(["plex-a.test", "plex-b.test"]);
        progressA.Count.ShouldBe(1);
        progressA.Single().Completed.ShouldBeTrue();
        progressA.Single().RequestUri.ShouldBe("http://plex-a.test/identity");
        progressB.Count.ShouldBe(1);
        progressB.Single().Completed.ShouldBeTrue();
        progressB.Single().RequestUri.ShouldBe("http://plex-b.test/identity");
    }

    [Test]
    public async Task ShouldHonorCustomRetryCountAndRetryProgressAction_WhenConfiguredOnClient()
    {
        // Arrange
        var handler = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var factory = _httpClientFixture.CreateFactory(handler);
        var progressEvents = new List<HttpRequestRetryProgress>();

        using var client = factory.CreateClient(
            new PlexApiClientOptions
            {
                ConnectionUrl = "http://plex.test",
                RetryCount = 1,
                RetryProgressAction = progressEvents.Add,
            }
        );

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(503).ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
        progressEvents.Count.ShouldBe(2);
        progressEvents[0].Completed.ShouldBeFalse();
        progressEvents[0].RetryAttemptIndex.ShouldBe(1);
        progressEvents[0].RetryAttemptCount.ShouldBe(1);
        progressEvents[1].Completed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldMapHttpClientTimeoutTo408_WithoutPassingCancellationTokenToToResponse()
    {
        // Arrange
        using var internalTimeoutCts = new CancellationTokenSource();
        await internalTimeoutCts.CancelAsync();
        var innerTimeout = new TimeoutException("The request timed out.");
        var timeoutException = new TaskCanceledException(
            "The request was canceled due to the configured HttpClient.Timeout.",
            innerTimeout,
            internalTimeoutCts.Token
        );

        // Act
        var result = await Task.FromException<IApiResponse<IdentityResponse>>(timeoutException).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Has408RequestTimeout().ShouldBeTrue();
        result.HasError<ExceptionalError>().ShouldBeFalse();
    }

    [Test]
    public async Task ShouldMapCallerCancellationToCancelled_WithoutPassingCancellationTokenToToResponse()
    {
        // Arrange
        using var callerCts = new CancellationTokenSource();
        await callerCts.CancelAsync();
        var cancelException = new TaskCanceledException("Cancelled by caller", null, callerCts.Token);

        // Act
        var result = await Task.FromException<IApiResponse<IdentityResponse>>(cancelException).ToResponse();

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.IsFailed.ShouldBeTrue();
        result.Has408RequestTimeout().ShouldBeFalse();
    }

    [Test]
    [Arguments("\"9511\"", 9511)]
    [Arguments("\"14719\"", 14719)]
    [Arguments("\"54567\"", 54567)]
    [Arguments("95.5", 95.5)]
    public void ShouldPreserveSubtitleScoreValue_WhenPlexReturnsQuotedOrNumericScore(string score, double expected)
    {
        // Arrange
        var json =
            "{\"id\":10867633,\"streamType\":3,\"codec\":\"srt\",\"providerTitle\":\"OpenSubtitles\",\"score\":"
            + score
            + "}";

        // Act
        var stream = System.Text.Json.JsonSerializer.Deserialize<MetadataStream>(
            json,
            HostConfiguration.CreateDefaultJsonSerializerOptions()
        );

        // Assert
        stream.ShouldNotBeNull();
        var encoded = System
            .Text.Json.JsonSerializer.SerializeToElement(stream, HostConfiguration.CreateDefaultJsonSerializerOptions())
            .GetProperty("score");
        var actual =
            encoded.ValueKind == System.Text.Json.JsonValueKind.String
                ? decimal.Parse(encoded.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                : encoded.GetDecimal();
        actual.ShouldBe((decimal)expected);
        stream.Id.ShouldBe(10867633);
    }

    [Test]
    [Arguments("userID", "\"119239044\"", "119239044")]
    [Arguments("userID", "119239044", "119239044")]
    [Arguments("albumGain", "\"-12.20\"", "-12.20")]
    [Arguments("albumGain", "-12.20", "-12.20")]
    [Arguments("albumPeak", "\"2.004918\"", "2.004918")]
    [Arguments("albumPeak", "2.004918", "2.004918")]
    [Arguments("albumRange", "\"7.571787\"", "7.571787")]
    [Arguments("albumRange", "7.571787", "7.571787")]
    [Arguments("gain", "\"-12.20\"", "-12.20")]
    [Arguments("gain", "-12.20", "-12.20")]
    [Arguments("minLines", "\"3\"", "3")]
    [Arguments("minLines", "3", "3")]
    [Arguments("loudness", "\"-7.54\"", "-7.54")]
    [Arguments("lra", "\"7.29\"", "7.29")]
    [Arguments("peak", "\"1.000000\"", "1.000000")]
    public void ShouldPreserveNumericStreamValue_WhenPlexReturnsQuotedOrNumericEncoding(
        string property,
        string value,
        string expected
    )
    {
        // Arrange
        var json = "{\"id\":82136,\"" + property + "\":" + value + "}";
        var options = HostConfiguration.CreateDefaultJsonSerializerOptions();

        // Act
        var stream = System.Text.Json.JsonSerializer.Deserialize<MetadataStream>(json, options);

        // Assert
        stream.ShouldNotBeNull();
        var encoded = System.Text.Json.JsonSerializer.SerializeToElement(stream, options).GetProperty(property);
        var actual =
            encoded.ValueKind == System.Text.Json.JsonValueKind.String
                ? decimal.Parse(encoded.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                : encoded.GetDecimal();
        actual.ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
        stream.Id.ShouldBe(82136);
    }

    [Test]
    public void ShouldDecodeEntireAudioAndLyricStreams_WhenPlexQuotesReplayGainAndLyricFields()
    {
        // Arrange
        const string json =
            """[{"id":1,"streamType":2,"codec":"mp3","albumGain":"-12.20","albumPeak":"1.000000","albumRange":"7.571787","gain":"-12.20","loudness":"-7.54","lra":"7.29","peak":"1.000000","samplingRate":44100},{"id":2,"streamType":4,"codec":"lrc","minLines":"3","timed":"1"}]""";
        var options = HostConfiguration.CreateDefaultJsonSerializerOptions();

        // Act
        var streams = System.Text.Json.JsonSerializer.Deserialize<List<MetadataStream>>(json, options);

        // Assert
        streams.ShouldNotBeNull();
        streams.Select(x => x.Id).ShouldBe([1, 2]);
        var encoded = System.Text.Json.JsonSerializer.SerializeToElement(streams, options);
        encoded[0].GetProperty("albumPeak").ToString().ShouldBe("1.000000");
        encoded[0].GetProperty("gain").ToString().ShouldBe("-12.20");
        encoded[1].GetProperty("minLines").ToString().ShouldBe("3");
    }

    [Test]
    [Arguments("\"0\"", false)]
    [Arguments("\"1\"", true)]
    [Arguments("0", false)]
    [Arguments("1", true)]
    [Arguments("true", true)]
    [Arguments("false", false)]
    [Arguments("\"true\"", true)]
    [Arguments("\"false\"", false)]
    [Arguments("\"invalid\"", null)]
    [Arguments("2", null)]
    public async Task ShouldAcceptOnlyBooleanCreditsSettings_WhenListingShows(string value, bool? expected)
    {
        // Arrange
        var factory = _httpClientFixture.CreateFactory(
            HttpStatusCode.OK,
            $$$"""
            {"MediaContainer":{"Metadata":[
              {"title":"First","type":"show","enableCreditsMarkerGeneration":{{{value}}},"ratingKey":"42"},
              {"title":"Second","type":"show","ratingKey":"43"}
            ]}}
            """
        );
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.Content.ListContentAsync(1, cancellationToken: CancellationToken).ToResponse();

        // Assert
        if (expected is null)
        {
            result.IsFailed.ShouldBeTrue();
            result
                .Errors.OfType<ExceptionalError>()
                .Single()
                .Exception.ShouldBeOfType<System.Text.Json.JsonException>();
            return;
        }

        result.IsSuccess.ShouldBeTrue(result.ToString());
        var items = result.Value.MediaContainer!.Metadata!;
        items.Select(x => x.RatingKey).ShouldBe(["42", "43"]);
        items[0].EnableCreditsMarkerGeneration.ShouldBe(expected);
        items[1].Title.ShouldBe("Second");
    }

    [Test]
    [Arguments("\"-1\"")]
    [Arguments("-1")]
    public async Task ShouldLeaveCreditsMarkerPreferenceUnset_WhenListingShowsWithInheritSentinel(string value)
    {
        // Arrange
        var factory = _httpClientFixture.CreateFactory(
            HttpStatusCode.OK,
            $$$"""
            {"MediaContainer":{"Metadata":[
              {"title":"Inherited","type":"show","enableCreditsMarkerGeneration":{{{value}}},"ratingKey":"42"},
              {"title":"Second","type":"show","ratingKey":"43"}
            ]}}
            """
        );
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.Content.ListContentAsync(1, cancellationToken: CancellationToken).ToResponse();

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        var items = result.Value.MediaContainer!.Metadata!;
        items.Select(x => x.RatingKey).ShouldBe(["42", "43"]);
        items[0].EnableCreditsMarkerGeneration.ShouldBeNull();
        items[1].Title.ShouldBe("Second");
    }

    [Test]
    [Arguments("\"0\"", false)]
    [Arguments("\"1\"", true)]
    [Arguments("\"-1\"", null)]
    public async Task ShouldNormalizeCreditsMarkerPreferences_WhenReadingDetailAndBrowseMetadata(
        string value,
        bool? expected
    )
    {
        // Arrange
        var body = $$$"""
            {"MediaContainer":{"Metadata":[
              {"title":"Show","type":"show","enableCreditsMarkerGeneration":{{{value}}},"ratingKey":"42"}
            ]}}
            """;
        var factory = _httpClientFixture.CreateFactory(HttpStatusCode.OK, body);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var detailResult = await client
            .Content.GetMetadataItemAsync("42", cancellationToken: CancellationToken)
            .ToResponse();
        var browseResult = await client
            .Library.GetMetadataChildrenAsync(42, cancellationToken: CancellationToken)
            .ToResponse();

        // Assert
        detailResult.IsSuccess.ShouldBeTrue(detailResult.ToString());
        detailResult.Errors.ShouldBeEmpty();
        var detailItem = detailResult.Value.MediaContainer!.Metadata!.Single();
        detailItem.RatingKey.ShouldBe("42");
        detailItem.EnableCreditsMarkerGeneration.ShouldBe(expected);

        browseResult.IsSuccess.ShouldBeTrue(browseResult.ToString());
        browseResult.Errors.ShouldBeEmpty();
        var browseItem = browseResult.Value.MediaContainer!.Metadata!.Single();
        browseItem.RatingKey.ShouldBe("42");
        browseItem.EnableCreditsMarkerGeneration.ShouldBe(expected);
    }

    [Test]
    public async Task ShouldAcceptQuotedNumericFields_WhenReadingTranscodeDecision()
    {
        // Arrange
        var body = """
            {
              "MediaContainer": {
                "Metadata": [
                  {
                    "title": "Decision Movie",
                    "type": "movie",
                    "ratingKey": "42",
                    "addedAt": "1700000000",
                    "updatedAt": "1700000500",
                    "year": "2024",
                    "skipCount": "3",
                    "audienceRating": "8.7",
                    "enableCreditsMarkerGeneration": "-1",
                    "Media": [
                      {
                        "id": "12345",
                        "aspectRatio": "1.78",
                        "bitrate": "8000",
                        "width": "1920",
                        "height": "1080",
                        "duration": "5400000",
                        "audioChannels": "6",
                        "Part": [
                          {
                            "id": "99",
                            "size": "1048576",
                            "duration": "5400000",
                            "decision": "transcode",
                            "Stream": [
                              {
                                "id": "7",
                                "streamType": "1",
                                "bitrate": "7500",
                                "frameRate": "23.976",
                                "width": "1920",
                                "height": "1080",
                                "decision": "copy"
                              }
                            ]
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """;
        var factory = _httpClientFixture.CreateFactory(HttpStatusCode.OK, body);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client
            .Transcoder.MakeDecisionAsync(
                MakeDecisionTranscodeTypeParameter.Video,
                cancellationToken: CancellationToken
            )
            .ToResponse();

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        var metadata = result.Value.MediaContainer!.Metadata!.Single();
        metadata.AddedAt.ShouldBe(1700000000L);
        metadata.UpdatedAt.ShouldBe(1700000500L);
        metadata.Year.ShouldBe(2024);
        metadata.SkipCount.ShouldBe(3);
        metadata.AudienceRating.ShouldBe(8.7f);
        metadata.EnableCreditsMarkerGeneration.ShouldBeNull();
        var media = metadata.Media!.Single();
        media.Id.ShouldBe(12345L);
        media.AspectRatio.ShouldBe(1.78f);
        media.Bitrate.ShouldBe(8000);
        media.Width.ShouldBe(1920);
        media.Height.ShouldBe(1080);
        media.AudioChannels.ShouldBe(6);
        var part = media.Part!.Single();
        part.Id.ShouldBe(99L);
        part.Size.ShouldBe(1048576L);
        var stream = part.Stream!.Single();
        stream.Id.ShouldBe(7);
        stream.StreamType.ShouldBe(1);
        stream.Bitrate.ShouldBe(7500);
        stream.FrameRate.ShouldBe(23.976f);
    }

    [Test]
    [Arguments("""{"title":"Bad","type":"movie","addedAt":"never"}""")]
    [Arguments("""{"title":"Bad","type":"movie","Media":[{"id":"abc"}]}""")]
    [Arguments("""{"title":"Bad","type":"movie","Media":[{"aspectRatio":"wide"}]}""")]
    [Arguments("""{"title":"Bad","type":"movie","Media":[{"aspectRatio":"NaN"}]}""")]
    public async Task ShouldRejectNonNumericQuotedFields_WhenReadingTranscodeDecision(string metadataJson)
    {
        // Arrange
        var body = $$$"""{"MediaContainer":{"Metadata":[{{{metadataJson}}}]}}""";
        var factory = _httpClientFixture.CreateFactory(HttpStatusCode.OK, body);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client
            .Transcoder.MakeDecisionAsync(
                MakeDecisionTranscodeTypeParameter.Video,
                cancellationToken: CancellationToken
            )
            .ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeOfType<System.Text.Json.JsonException>();
    }

    [Test]
    public async Task ShouldReturnPlainFailedResultWithout502_WhenResponseJsonIsMalformed()
    {
        // Arrange
        using var logContext = TestCorrelator.CreateContext();
        var handler = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"padding\":\"" + new string('é', 4096) + "\",\"machineIdentifier\":",
                Encoding.UTF8,
                "application/json"
            ),
        });
        var factory = _httpClientFixture.CreateFactory(handler);
        using var client = factory.CreateClient(new PlexApiClientOptions { ConnectionUrl = "http://plex.test" });

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.HasStatusCode(502).ShouldBeFalse();
        result.Errors.OfType<ExceptionalError>().Single().Exception.ShouldBeOfType<System.Text.Json.JsonException>();
        var diagnostic = TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Single(x => x.Properties.ContainsKey("JsonBytePosition"));
        diagnostic.Exception.ShouldBeNull();
        diagnostic.Properties.Keys.ShouldNotContain("JsonExcerpt");
        diagnostic.RenderMessage().ShouldNotContain("machineIdentifier");
        diagnostic.RenderMessage().ShouldNotContain("é");
        diagnostic.Properties["ResponseType"].ToString().ShouldContain(nameof(IdentityResponse));
        diagnostic
            .Properties["JsonBytePosition"]
            .ShouldBeOfType<ScalarValue>()
            .Value.ShouldBeOfType<long>()
            .ShouldBeGreaterThan(0);
    }

    [Test]
    public async Task ShouldConvertBodylessApiResponseToNonGenericResultWithStatusCode()
    {
        // Arrange
        using var request = new HttpRequestMessage(HttpMethod.Delete, "http://plex.test/library/metadata/42");
        using var httpResponse = new HttpResponseMessage(HttpStatusCode.NoContent);
        httpResponse.RequestMessage = request;
        IApiResponse apiResponse = new ApiResponse(
            request,
            httpResponse,
            string.Empty,
            "/library/metadata/42",
            DateTime.UtcNow,
            HostConfiguration.CreateDefaultJsonSerializerOptions()
        );

        // Act
        var result = await Task.FromResult(apiResponse).ToResponse();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.GetStatusCodeReason()!.GetStatusCode().ShouldBe((int)HttpStatusCode.NoContent);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveFinalSdkOutcome_WhenRateLimited(bool exhausted)
    {
        // Arrange
        var handler = new SequenceHandler(attempt =>
            attempt == 0 || exhausted
                ? new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                : CreateIdentityResponse(HttpStatusCode.OK)
        );
        var factory = _httpClientFixture.CreateFactory(handler);
        using var client = factory.CreateClient(
            new PlexApiClientOptions { ConnectionUrl = "http://plex.test", RetryCount = 1 }
        );

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsSuccess.ShouldBe(!exhausted);
        result.Errors.Count.ShouldBe(exhausted ? 2 : 0);
        result.GetStatusCode().ShouldBe(exhausted ? 429 : 200);
        handler.Requests.Count.ShouldBe(2);
    }

    [Test]
    [Arguments(false, "application/json")]
    [Arguments(true, "application/json")]
    [Arguments(false, "Application/JSON")]
    public async Task ShouldRetryBodyReadAndDisposeFailedResponse_WhenJsonTransferIsTruncated(
        bool exhausted,
        string mediaType
    )
    {
        // Arrange
        var failedBodies = new List<TruncatedJsonContent>();
        var handler = new SequenceHandler(attempt =>
        {
            if (attempt > 0 && !exhausted)
                return CreateIdentityResponse(HttpStatusCode.OK);

            var body = new TruncatedJsonContent();
            body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
            failedBodies.Add(body);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = body };
        });
        var factory = _httpClientFixture.CreateFactory(handler);
        using var client = factory.CreateClient(
            new PlexApiClientOptions { ConnectionUrl = "http://plex.test", RetryCount = 1 }
        );

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        handler.Requests.Count.ShouldBe(2);
        failedBodies.Count.ShouldBe(exhausted ? 2 : 1);
        failedBodies.ShouldAllBe(body => body.WasDisposed);
        result.IsSuccess.ShouldBe(!exhausted);
        result.Errors.Count.ShouldBe(exhausted ? 2 : 0);
        result.GetStatusCode().ShouldBe(exhausted ? 502 : 200);
        if (!exhausted)
            result.Value.ShouldNotBeNull();
    }

    [Test]
    public async Task ShouldApplyFactoryTimeoutToEachAttempt_WhenFirstAttemptStalls()
    {
        // Arrange
        var attempts = 0;
        var factory = _httpClientFixture.CreateFactory(
            async (_, token) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return CreateIdentityResponse(HttpStatusCode.OK);
            }
        );
        var progress = new List<HttpRequestRetryProgress>();
        using var client = factory.CreateClient(
            new PlexApiClientOptions
            {
                ConnectionUrl = "http://plex.test",
                Timeout = 1,
                RetryCount = 1,
                RetryProgressAction = progress.Add,
            }
        );

        // Act
        var result = await client.General.GetIdentityAsync(CancellationToken).ToResponse();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        attempts.ShouldBe(2);
        progress.Select(item => item.Completed).ShouldBe([false, true]);
        progress.Last().ConnectionSuccessful.ShouldBeTrue();
    }

    private sealed class TruncatedJsonContent : HttpContent
    {
        public TruncatedJsonContent()
        {
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        public bool WasDisposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(new IOException("Truncated JSON transfer"));

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken
        ) => Task.FromException(new IOException("Truncated JSON transfer"));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }

    private static HttpResponseMessage CreateIdentityResponse(HttpStatusCode statusCode) =>
        FakePlexApiData.GetPlexServerIdentityResponse(statusCode, new Seed(9921)).RawResponse;

    private sealed class SequenceHandler(Func<int, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        private int _requestCount;
        public ConcurrentBag<HttpRequestMessage> Requests { get; } = [];
        public ConcurrentBag<CancellationToken> CancellationTokens { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            CancellationTokens.Add(cancellationToken);
            Requests.Add(request);
            var response = responseFactory(Interlocked.Increment(ref _requestCount) - 1);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private sealed class CancellationObservingContent(TaskCompletionSource cancelled) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new BlockingReadStream(cancelled));

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            await Task.Delay(Timeout.InfiniteTimeSpan);

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken
        )
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }

    private sealed class BlockingReadStream(TaskCompletionSource cancelled) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return 0;
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
