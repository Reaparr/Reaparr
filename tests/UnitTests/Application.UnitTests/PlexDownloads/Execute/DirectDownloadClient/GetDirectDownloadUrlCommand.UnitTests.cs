using System.Net;

namespace Reaparr.Application.UnitTests;

public class GetDirectDownloadUrlCommandUnitTests : BaseUnitTest<GetDirectDownloadUrlCommandHandler>
{
    [Test]
    public async Task ShouldReturnUrlWithoutDownloadQuery_WhenInitialProbeSucceeds()
    {
        // Arrange
        await SetupDatabase(90201, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var selectedAccount = await IDbContext.GetPlexServerTokenAsync(downloadTask.PlexServerId, CancellationToken);
        SetupHttpClientFactory(HttpStatusCode.OK);

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.DownloadUrl.ShouldNotContain("download=1");
        result.Errors.Count.ShouldBe(0);
        result.Value.PlexServerToken.PlexAccountId.ShouldBe(selectedAccount.Value.PlexAccountId);
        result.Value.PlexServerToken.PlexAccountDisplayName.ShouldBe(selectedAccount.Value.PlexAccountDisplayName);
        result.Value.DownloadUrl.ShouldContain(selectedAccount.Value.AuthToken);
        Mock.Mock<IHttpClientFactory>().Verify(x => x.CreateClient(It.IsAny<string>()), Times.Once());
    }

    [Test]
    public async Task ShouldReturnInitialUrlAndCancelFallbackProbe_WhenInitialProbeSucceeds()
    {
        // Arrange
        await SetupDatabase(90209, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var handler = new ParallelProbeHandler();
        var retryHandler = new DefaultHttpClientRetryHandler(new LoggerConfiguration().CreateLogger())
        {
            InnerHandler = handler,
        };
        var httpClient = new HttpClient(retryHandler);
        Mock.Mock<IHttpClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns(httpClient)
            .Verifiable(Times.Once());

        var sut = CreateSut();

        // Act
        var executeTask = sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        await Task.WhenAll(
            handler.DefaultProbeStarted.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken),
            handler.FallbackProbeStarted.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken)
        );
        handler.DefaultProbeResult.SetResult(HttpStatusCode.OK);

        var result = await executeTask;
        await handler.FallbackProbeCancelled.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        handler.DefaultProbeUrl.ShouldNotBeNull();
        result.Value.DownloadUrl.ShouldBe(handler.DefaultProbeUrl);
        Mock.Mock<IHttpClientFactory>().Verify();
    }

    [Test]
    public async Task ShouldAppendDownloadQuery_WhenInitialProbeIsForbidden()
    {
        // Arrange
        await SetupDatabase(90202, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        SetupHttpClientFactory(HttpStatusCode.Forbidden, HttpStatusCode.OK);

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.DownloadUrl.ShouldContain("download=1");
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<Mode>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IHttpClientFactory>().Verify(x => x.CreateClient(It.IsAny<string>()), Times.Once());
    }

    [Test]
    public async Task ShouldPublishRejectedAccount_WhenFallbackProbeReturnsUnauthorized()
    {
        // Arrange
        await SetupDatabase(90211, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var selectedAccount = await IDbContext.GetPlexServerTokenAsync(downloadTask.PlexServerId, CancellationToken);
        SetupHttpClientFactory(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<PlexAccountInvalidatedNotification>(notification =>
                        notification.PlexAccountId == selectedAccount.Value.PlexAccountId
                        && notification.PlexAccountDisplayName == selectedAccount.Value.PlexAccountDisplayName
                    ),
                    Mode.WaitForAll,
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ToResult().FindStatusCode().ShouldBe((int)HttpStatusCode.Unauthorized);
        Mock.Mock<IEventPublisher>().Verify();
    }

    [Test]
    [Arguments(true, true, HttpStatusCode.Forbidden)]
    [Arguments(true, false, HttpStatusCode.Forbidden)]
    [Arguments(false, true, HttpStatusCode.Forbidden)]
    [Arguments(false, false, HttpStatusCode.Forbidden)]
    [Arguments(true, false, HttpStatusCode.OK)]
    public async Task ShouldOnlyReportMissingPassForExplicitDenials_WhenNeitherProbeSucceeds(
        bool initialRequiresPass,
        bool fallbackRequiresPass,
        HttpStatusCode fallbackStatus
    )
    {
        await SetupDatabase(90213, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        const string denial =
            "Downloading requires a Remote Watch Pass or Plex Pass. Visit plex.tv/plans to purchase one.";
        const string other = "Downloads disabled by server owner.";
        var handler = new SequenceStatusCodeHandler(HttpStatusCode.Forbidden, fallbackStatus)
        {
            InitialBody = initialRequiresPass ? denial : other,
            FallbackBody = fallbackRequiresPass ? denial : other,
        };
        using var client = new HttpClient(handler);
        Mock.Mock<IHttpClientFactory>().Setup(x => x.CreateClient(It.IsAny<string>())).Returns(client);

        var result = await CreateSut()
            .ExecuteAsync(new GetDirectDownloadUrlCommand(file.PlexServerId, file.FileLocationUrl), CancellationToken);

        handler.RequestCount.ShouldBe(2);
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
        if (fallbackStatus == HttpStatusCode.OK)
        {
            result.IsSuccess.ShouldBeTrue();
            result.Value.DownloadUrl.ShouldContain("download=1");
            return;
        }

        result.IsFailed.ShouldBeTrue();
        result.ToResult().FindStatusCode().ShouldBe(403);
        var error = result.Errors.ShouldHaveSingleItem();
        if (initialRequiresPass || fallbackRequiresPass)
        {
            error.ShouldBeOfType<PlexPassRequiredError>();
            error.Message.ShouldBe("Downloading requires a Remote Watch Pass or Plex Pass.");
        }
        else
            error.Message.ShouldContain("probe failed for both");
    }

    [Test]
    public async Task ShouldReturnFailedResult_WhenForbiddenAndFallbackAlsoFails()
    {
        // Arrange
        await SetupDatabase(90203, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        SetupHttpClientFactory(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        Mock.Mock<IHttpClientFactory>().Verify(x => x.CreateClient(It.IsAny<string>()), Times.Once());
    }

    [Test]
    public async Task ShouldAdd404NotFoundError_WhenInitialProbeReturnsNotFound()
    {
        // Arrange
        await SetupDatabase(90207, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        SetupHttpClientFactory(HttpStatusCode.NotFound, HttpStatusCode.NotFound);

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();
        result.ToResult().FindStatusCode().ShouldBe((int)HttpStatusCode.NotFound);
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<Mode>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldAdd404NotFoundError_WhenFallbackProbeReturnsNotFound()
    {
        // Arrange
        await SetupDatabase(90208, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        SetupHttpClientFactory(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.Has404NotFoundError().ShouldBeTrue();
        result.ToResult().FindStatusCode().ShouldBe((int)HttpStatusCode.NotFound);
        Mock.Mock<IEventPublisher>()
            .Verify(
                x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<Mode>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPublishRejectedAccount_WhenInitialProbeReturnsUnauthorized()
    {
        // Arrange
        await SetupDatabase(90210, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 2;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var accountsBefore = await IDbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .Select(x => new { x.PlexAccountId, x.AuthToken })
            .ToListAsync(CancellationToken);
        var selectedAccount = await IDbContext.GetPlexServerTokenAsync(downloadTask.PlexServerId, CancellationToken);
        selectedAccount.IsSuccess.ShouldBeTrue();
        selectedAccount.Errors.Count.ShouldBe(0);
        var selectedDisplayName = selectedAccount.Value.PlexAccountDisplayName;
        SetupHttpClientFactory(HttpStatusCode.Unauthorized);
        Mock.Mock<IEventPublisher>()
            .Setup(x =>
                x.PublishAsync(
                    It.Is<PlexAccountInvalidatedNotification>(notification =>
                        notification.PlexAccountId == selectedAccount.Value.PlexAccountId
                        && notification.PlexAccountDisplayName == selectedDisplayName
                    ),
                    Mode.WaitForAll,
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        result.ToResult().FindStatusCode().ShouldBe((int)HttpStatusCode.Unauthorized);
        Mock.Mock<IEventPublisher>().Verify();
        var accountsAfter = await IDbContext
            .PlexAccountServers.OrderBy(x => x.PlexAccountId)
            .Select(x => new { x.PlexAccountId, x.AuthToken })
            .ToListAsync(CancellationToken);
        accountsAfter.ShouldBe(accountsBefore);
    }

    [Test]
    public async Task ShouldRetryTransientProbeFailuresAndReturnUrl_WhenProbeEventuallySucceeds()
    {
        // Arrange
        await SetupDatabase(90204, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var handler = new DefaultProbeTransientSequenceHandler(
            HttpStatusCode.InternalServerError,
            HttpStatusCode.InternalServerError,
            HttpStatusCode.OK
        );
        var retryHandler = new DefaultHttpClientRetryHandler(new LoggerConfiguration().CreateLogger())
        {
            InnerHandler = handler,
        };
        var httpClient = new HttpClient(retryHandler);
        Mock.Mock<IHttpClientFactory>().Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        handler.DefaultProbeRequestCount.ShouldBe(3);
        Mock.Mock<IHttpClientFactory>().Verify(x => x.CreateClient(It.IsAny<string>()), Times.Once());
    }

    [Test]
    public async Task ShouldReturnFailedResult_AfterConfiguredTransientRetriesAreExhausted()
    {
        // Arrange
        await SetupDatabase(90205, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var handler = new ExhaustedTransientRetryHandler();
        var retryHandler = new DefaultHttpClientRetryHandler(new LoggerConfiguration().CreateLogger())
        {
            InnerHandler = handler,
        };
        var httpClient = new HttpClient(retryHandler);
        Mock.Mock<IHttpClientFactory>()
            .Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns(httpClient)
            .Verifiable(Times.Once());

        var sut = CreateSut();

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        handler.DefaultProbeRequestCount.ShouldBe(4);
        handler.FallbackProbeRequestCount.ShouldBe(1);
        Mock.Mock<IHttpClientFactory>().Verify(x => x.CreateClient(It.IsAny<string>()), Times.Once());
    }

    [Test]
    public async Task ShouldStartDefaultAndFallbackProbeRequestsInParallel()
    {
        // Arrange
        await SetupDatabase(90206, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var handler = new ParallelProbeHandler();
        var retryHandler = new DefaultHttpClientRetryHandler(new LoggerConfiguration().CreateLogger())
        {
            InnerHandler = handler,
        };
        var httpClient = new HttpClient(retryHandler);
        Mock.Mock<IHttpClientFactory>().Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var sut = CreateSut();

        // Act
        var executeTask = sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        await Task.WhenAll(
            handler.DefaultProbeStarted.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken),
            handler.FallbackProbeStarted.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken)
        );

        handler.DefaultProbeResult.SetResult(HttpStatusCode.Forbidden);
        handler.FallbackProbeResult.SetResult(HttpStatusCode.OK);

        var result = await executeTask;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.DownloadUrl.ShouldContain("download=1");
    }

    [Test]
    [Arguments(false, "transport")]
    [Arguments(true, "transport")]
    [Arguments(false, "http")]
    [Arguments(true, "http")]
    [Arguments(false, "cancel")]
    [Arguments(true, "cancel")]
    public async Task ShouldDistinguishCallerCancellationFromRetryableTimeout_WhenProbing(bool fallback, string outcome)
    {
        await SetupDatabase(90212, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });
        var file = await IDbContext.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var handler = new ParallelProbeHandler();
        using var client = new HttpClient(handler);
        Mock.Mock<IHttpClientFactory>().Setup(x => x.CreateClient(It.IsAny<string>())).Returns(client);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        if (fallback)
            handler.DefaultProbeResult.SetResult(HttpStatusCode.Forbidden);
        var execution = CreateSut()
            .ExecuteAsync(new GetDirectDownloadUrlCommand(file.PlexServerId, file.FileLocationUrl), caller.Token);
        await Task.WhenAll(handler.DefaultProbeStarted.Task, handler.FallbackProbeStarted.Task)
            .WaitAsync(CancellationToken);
        var selected = fallback ? handler.FallbackProbeResult : handler.DefaultProbeResult;
        if (outcome == "cancel")
            await caller.CancelAsync();
        else if (outcome == "http")
            selected.SetResult(HttpStatusCode.RequestTimeout);
        else
            selected.SetException(new TaskCanceledException("Request timed out"));

        var result = await execution;

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(outcome == "cancel");
        result.IsServerUnreachable().ShouldBe(outcome != "cancel");
        result.ToResult().FindStatusCode().ShouldBe(outcome == "cancel" ? 0 : 408);
        result.HasError<ExceptionalError>().ShouldBe(outcome == "cancel");
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldReportRetryableTimeout_WhenProbeExceedsProbeTimeout(bool fallback, bool stalledBody)
    {
        // Arrange
        await SetupDatabase(90214, config =>
        {
            config.PlexServerCount = 1;
            config.PlexAccountCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var handler = new HangingProbeHandler(fallback ? HttpStatusCode.Forbidden : null, stalledBody);
        using var httpClient = new HttpClient(handler);
        Mock.Mock<IHttpClientFactory>().Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);
        var sut = Mock.Create<GetDirectDownloadUrlCommandHandler>(
            new TypedParameter(typeof(IReaparrDbContext), IDbContext),
            new TypedParameter(typeof(TimeSpan?), (TimeSpan?)TimeSpan.FromMilliseconds(200))
        );

        // Act
        var result = await sut.ExecuteAsync(
            new GetDirectDownloadUrlCommand(downloadTask.PlexServerId, downloadTask.FileLocationUrl),
            CancellationToken
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.IsServerUnreachable().ShouldBeTrue();
        result.ToResult().FindStatusCode().ShouldBe((int)HttpStatusCode.RequestTimeout);
        result.Errors.ShouldContain(x => x.Message.Contains("Direct download URL probe timed out"));
        result.HasError<ExceptionalError>().ShouldBeFalse();
        Mock.Mock<IEventPublisher>().VerifyNoOtherCalls();
    }

    private GetDirectDownloadUrlCommandHandler CreateSut() =>
        Mock.Create<GetDirectDownloadUrlCommandHandler>(new TypedParameter(typeof(IReaparrDbContext), IDbContext));

    private void SetupHttpClientFactory(params HttpStatusCode[] statuses)
    {
        var handler = new SequenceStatusCodeHandler(statuses);
        var retryHandler = new DefaultHttpClientRetryHandler(new LoggerConfiguration().CreateLogger())
        {
            InnerHandler = handler,
        };
        var httpClient = new HttpClient(retryHandler);
        Mock.Mock<IHttpClientFactory>().Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);
    }

    private sealed class SequenceStatusCodeHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _statuses = new(statuses);

        public int RequestCount { get; private set; }
        public string? InitialBody { get; init; }
        public string? FallbackBody { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestCount++;

            if (_statuses.Count == 0)
            {
                throw new InvalidOperationException(
                    $"{nameof(SequenceStatusCodeHandler)} was exhausted while probing {request.RequestUri}."
                );
            }

            var statusCode = _statuses.Dequeue();
            var response = new HttpResponseMessage(statusCode) { RequestMessage = request };
            var body = RequestCount == 1 ? InitialBody : FallbackBody;
            if (body is not null)
                response.Content = new StringContent(body);
            return Task.FromResult(response);
        }
    }

    private sealed class ParallelProbeHandler : HttpMessageHandler
    {
        public TaskCompletionSource DefaultProbeStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FallbackProbeStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FallbackProbeCancelled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpStatusCode> DefaultProbeResult { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpStatusCode> FallbackProbeResult { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? DefaultProbeUrl { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var hasDownloadFlag = request.RequestUri?.Query.Contains("download=1", StringComparison.Ordinal) == true;

            if (hasDownloadFlag)
            {
                FallbackProbeStarted.TrySetResult();
                HttpStatusCode statusCode;
                try
                {
                    statusCode = await FallbackProbeResult.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    FallbackProbeCancelled.TrySetResult();
                    throw;
                }
                return new HttpResponseMessage(statusCode) { RequestMessage = request };
            }

            DefaultProbeUrl = request.RequestUri?.ToString();
            DefaultProbeStarted.TrySetResult();
            var defaultStatusCode = await DefaultProbeResult.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(defaultStatusCode) { RequestMessage = request };
        }
    }

    private sealed class StalledDenialContent : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 1;
            return true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("Expected a cancellable body read.");

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken token
        ) => Task.Delay(Timeout.InfiniteTimeSpan, token);
    }

    private sealed class HangingProbeHandler(HttpStatusCode? initialStatus = null, bool stalledBody = false)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var hasDownloadFlag = request.RequestUri?.Query.Contains("download=1", StringComparison.Ordinal) == true;
            if (!hasDownloadFlag && initialStatus is { } status)
                return new HttpResponseMessage(status) { RequestMessage = request };
            if (stalledBody)
            {
                if (hasDownloadFlag && initialStatus is null)
                    return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
                return new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    RequestMessage = request,
                    Content = new StalledDenialContent(),
                };
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Probe should have been cancelled by its timeout.");
        }
    }

    private sealed class ExhaustedTransientRetryHandler : HttpMessageHandler
    {
        public int DefaultProbeRequestCount { get; private set; }

        public int FallbackProbeRequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var hasDownloadFlag = request.RequestUri?.Query.Contains("download=1", StringComparison.Ordinal) == true;

            if (hasDownloadFlag)
            {
                FallbackProbeRequestCount++;

                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

                throw new InvalidOperationException("Fallback probe should be cancelled before completing.");
            }

            DefaultProbeRequestCount++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { RequestMessage = request };
        }
    }

    private sealed class DefaultProbeTransientSequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _defaultProbeStatuses = new(statuses);

        public int DefaultProbeRequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var hasDownloadFlag = request.RequestUri?.Query.Contains("download=1", StringComparison.Ordinal) == true;

            if (hasDownloadFlag)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = request });
            }

            DefaultProbeRequestCount++;

            if (_defaultProbeStatuses.Count == 0)
            {
                throw new InvalidOperationException(
                    $"{nameof(DefaultProbeTransientSequenceHandler)} was exhausted while probing {request.RequestUri}."
                );
            }

            var statusCode = _defaultProbeStatuses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(statusCode) { RequestMessage = request });
        }
    }
}
