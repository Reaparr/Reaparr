using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.FluentResultExtension.UnitTests;

public class ResultExtensionsLoggingTests : BaseUnitTest
{
    #region Setup/Teardown

    #endregion

    [Test]
    public void ShouldHaveDebugLoggedWithParameterName_WhenLogDebugIsCalled()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.IsNull(parameterName).LogDebug();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Debug);
        }
    }

    [Test]
    public void ShouldHaveDebugLoggedWithParameterName_WhenLogDebugIsCalledOnResultT()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.Create201CreatedResult(100, parameterName).LogDebug();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Debug);
        }
    }

    [Test]
    public void ShouldHaveErrorLoggedWithParameterName_WhenLogErrorIsCalled()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.IsNull(parameterName).LogError();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Error);
        }
    }

    [Test]
    public void ShouldHaveErrorLoggedWithParameterName_WhenLogErrorIsCalledOnResultT()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.Create201CreatedResult(100, parameterName).LogError();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Error);
        }
    }

    [Test]
    public void ShouldBoundLargeResponseMetadataWithoutChangingTheError()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        var body = new string('x', 8192) + "end-of-response";
        var error = new Error("Plex deserialization failed")
            .WithMetadata("json body", body)
            .WithMetadata("StatusCode", 502);

        // Act
        Result.Fail(error).LogError();

        // Assert
        var entry = TestCorrelator.GetLogEventsFromContextId(context.Id).Single();
        entry.MessageTemplate.Text.ShouldContain("Plex deserialization failed");
        entry.MessageTemplate.Text.ShouldContain("StatusCode - 502");
        entry.MessageTemplate.Text.ShouldNotContain("end-of-response");
        entry.MessageTemplate.Text.Length.ShouldBeLessThan(1200);
        error.Metadata["json body"].ShouldBeSameAs(body);
    }

    [Test]
    public void ShouldRenderSafeHttpResponseSummary_WhenLoggingFailureMetadata()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://plex.test/library/items?token=private-token#private-fragment");
        request.Headers.Add("Authorization", "Bearer private-header");
        request.Options.Set(new HttpRequestOptionsKey<int>("Reaparr.RetriesPerformed"), 2);
        request.Options.Set(new HttpRequestOptionsKey<double>("Reaparr.ElapsedMilliseconds"), 125.5);
        using var response = new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway)
        {
            RequestMessage = request,
            Content = new StringContent("private-response-body"),
            ReasonPhrase = "Upstream unavailable",
        };
        response.Headers.Add("X-Private", "private-response-header");
        var error = new Error("Request failed").WithMetadata("HttpResponseMessage", response);
        var result = Result.Fail(error);

        // Act
        result.LogError();

        // Assert
        var rendered = TestCorrelator.GetLogEventsFromContextId(context.Id).Single().RenderMessage();
        rendered.ShouldContain("GET /library/items 502 Upstream unavailable");
        rendered.ShouldContain("retries 2");
        rendered.ShouldContain("elapsed 125.5 ms");
        rendered.ShouldNotContain("private-token");
        rendered.ShouldNotContain("private-fragment");
        rendered.ShouldNotContain("private-header");
        rendered.ShouldNotContain("private-response-header");
        rendered.ShouldNotContain("private-response-body");
        error.Metadata["HttpResponseMessage"].ShouldBeSameAs(response);
    }

    [Test]
    public void ShouldKeepTimeoutAsWarning_WhenForwardingTypedFailure()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        var result = ResultExtensions.Create408RequestTimeoutError("Plex request timed out").ToResult<int>();

        // Act
        new FluentResultLogger().Log(string.Empty, null, result, Microsoft.Extensions.Logging.LogLevel.Error);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().GetStatusCode().ShouldBe(408);
        TestCorrelator.GetLogEventsFromContextId(context.Id).Single().Level.ShouldBe(LogEventLevel.Warning);
    }

    [Test]
    public void ShouldKeepUnrelatedFailureAtError_WhenMergedWithCancellation()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        var result = ResultExtensions.TaskIsCancelled("ToResponse").WithError("Failed to cancel pending work");

        // Act
        new FluentResultLogger().Log(string.Empty, null, result, Microsoft.Extensions.Logging.LogLevel.Error);

        // Assert
        var events = TestCorrelator.GetLogEventsFromContextId(context.Id).ToList();
        events.Select(x => x.Level).ShouldBe([LogEventLevel.Warning, LogEventLevel.Error]);
        events[0].Exception.ShouldBeOfType<OperationCanceledException>();
    }

    [Test]
    public void ShouldNotEscalateTimeoutOrTaskCancellation_WhenLoggedAsErrors()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        var cancellation = new TaskCanceledException();
        var result = ResultExtensions.Create408RequestTimeoutError().WithError(new ExceptionalError(cancellation));

        // Act
        result.LogError();

        // Assert
        var events = TestCorrelator.GetLogEventsFromContextId(context.Id).ToList();
        events.Select(x => x.Level).ShouldBe([LogEventLevel.Warning, LogEventLevel.Warning]);
        events[1].Exception.ShouldBeSameAs(cancellation);
    }

    [Test]
    public void ShouldHaveExceptionErrorLogged_WhenResultHasExceptionalError()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var exceptionError = new ExceptionalError("Test Exceptional Error #1", new Exception("Test Exception #1"));
            var result = Result.Fail(exceptionError);

            // Act
            result.LogError();

            // Assert
            var logContext = TestCorrelator.GetLogEventsFromCurrentContext().ToList();

            var logEvent = logContext.First();
            logEvent.Level.ShouldBe(LogEventLevel.Error);
            logEvent.MessageTemplate.Text.ShouldContain("Test Exceptional Error #1");
            logEvent.Exception.ShouldNotBeNull();
            logEvent.Exception.Message.ShouldBe("Test Exception #1");
        }
    }

    [Test]
    public void ShouldHaveFatalLoggedWithParameterName_WhenLogFatalIsCalled()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.IsNull(parameterName).LogFatal();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Fatal);
        }
    }

    [Test]
    public void ShouldHaveFatalLoggedWithParameterName_WhenLogFatalIsCalledOnResultT()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.Create201CreatedResult(100, parameterName).LogFatal();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Fatal);
        }
    }

    [Test]
    public void ShouldHaveInformationLoggedWithParameterName_WhenLogInformationIsCalled()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.IsNull(parameterName).LogInformation();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Information);
        }
    }

    [Test]
    public void ShouldHaveInformationLoggedWithParameterName_WhenLogInformationIsCalledOnResultT()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.Create201CreatedResult(100, parameterName).LogInformation();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Information);
        }
    }

    [Test]
    public void ShouldHaveMultipleErrorsLogged_WhenResultHasMultipleErrors()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var result = Result.Fail("Test Error #1").WithError("Test Error #2").WithError("Test Error #3");

            // Act
            result.LogError();

            // Assert
            var logContext = TestCorrelator.GetLogEventsFromCurrentContext().ToList();

            for (var i = 0; i < logContext.Count; i++)
            {
                logContext[i].Level.ShouldBe(LogEventLevel.Error);
                logContext[i].MessageTemplate.Text.ShouldContain($"Test Error #{i + 1}");
            }
        }
    }

    [Test]
    public void ShouldHaveMultipleNestedErrorsAndMetadataLogged_WhenResultHasMultipleNestedErrorsAndMetadata()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var numberOfErrors = 5;
            var numberOfMetadata = 5;
            var result = Result.Fail("Test Error #1");

            for (var i = 1; i <= numberOfErrors; i++)
            {
                var error = new Error($"Nested Error #{i}");

                for (var j = 1; j <= numberOfMetadata; j++)
                    error.WithMetadata($"Key{j}", $"Value{j}");

                result.Errors.First().Reasons.Add(error);
            }

            // Act
            result.LogError();

            // Assert
            var logContext = TestCorrelator.GetLogEventsFromCurrentContext().ToList();

            var logEvent = logContext.First();
            logEvent.Level.ShouldBe(LogEventLevel.Error);
            logEvent.MessageTemplate.Text.ShouldContain("Test Error #1");

            for (var i = 1; i <= numberOfErrors; i++)
            {
                logEvent.MessageTemplate.Text.ShouldContain($"Nested Error #{i}");
                for (var j = 1; j <= numberOfMetadata; j++)
                    logEvent.MessageTemplate.Text.ShouldContain($"Key{j} - Value{j}");
            }
        }
    }

    [Test]
    public void ShouldHaveMultipleNestedErrorsLogged_WhenResultHasMultipleNestedErrors()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var result = Result.Fail("Test Error #1");

            result.AddNestedErrors([
                new Error("Error #1"),
                new Error("Error #2"),
                new Error("Error #3"),
                new Error("Error #4"),
                new Error("Error #5"),
            ]);

            // Act
            result.LogError();

            // Assert
            var logContext = TestCorrelator.GetLogEventsFromCurrentContext().ToList();

            logContext.First().Level.ShouldBe(LogEventLevel.Error);
            logContext.First().MessageTemplate.Text.ShouldContain("Test Error #1");

            for (var i = 1; i < logContext.Count; i++)
            {
                logContext[i].Level.ShouldBe(LogEventLevel.Error);
                logContext[i].MessageTemplate.Text.ShouldContain($"--Error #{i}");
            }
        }
    }

    [Test]
    public void ShouldHaveMultipleNestedMetadataLogged_WhenResultHasMultipleNestedMetadata()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var result = Result.Fail("Test Error #1");
            for (var i = 1; i < 5; i++)
                result.Errors.First().Metadata.Add($"Key{i}", $"Value{i}");

            // Act
            result.LogError();

            // Assert
            var logContext = TestCorrelator.GetLogEventsFromCurrentContext().ToList();

            var logEvent = logContext.First();
            logEvent.Level.ShouldBe(LogEventLevel.Error);
            logEvent.MessageTemplate.Text.ShouldContain("Test Error #1");

            for (var i = 1; i < 5; i++)
                logEvent.MessageTemplate.Text.ShouldContain($"Key{i} - Value{i}");
        }
    }

    [Test]
    public void ShouldHaveVerboseLoggedWithParameterName_WhenLogVerboseIsCalled()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.IsNull(parameterName).LogVerbose();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Verbose);
        }
    }

    [Test]
    public void ShouldHaveVerboseLoggedWithParameterName_WhenLogVerboseIsCalledOnResultT()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.Create201CreatedResult(100, parameterName).LogVerbose();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Verbose);
        }
    }

    [Test]
    public void ShouldHaveWarningLoggedWithParameterName_WhenLogWarningIsCalled()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.IsNull(parameterName).LogWarning();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Warning);
        }
    }

    [Test]
    public void ShouldHaveWarningLoggedWithParameterName_WhenLogWarningIsCalledOnResultT()
    {
        using (TestCorrelator.CreateContext())
        {
            // Arrange
            var parameterName = "ParameterXYZ";

            // Act
            ResultExtensions.Create201CreatedResult(100, parameterName).LogWarning();

            // Assert
            var logEvent = TestCorrelator.GetLogEventsFromCurrentContext().First();
            logEvent.MessageTemplate.Text.ShouldContain(parameterName);
            logEvent.Level.ShouldBe(LogEventLevel.Warning);
        }
    }
}
