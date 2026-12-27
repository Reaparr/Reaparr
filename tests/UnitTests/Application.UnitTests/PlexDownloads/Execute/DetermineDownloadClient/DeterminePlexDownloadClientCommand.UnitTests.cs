namespace Reaparr.Application.UnitTests;

public class DeterminePlexDownloadClientCommandUnitTests : BaseCommandUnitTest<DeterminePlexDownloadClientCommand>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnDirect_WhenStreamDownloaderIsDisabled(bool otherVideo)
    {
        // Arrange
        await SetupDatabase(91101, config =>
        {
            config.MovieDownloadTasksCount = otherVideo ? 0 : 1;
            config.OtherVideoDownloadTasksCount = otherVideo ? 1 : 0;
        });

        DownloadTaskFileBase downloadTask = otherVideo
            ? await IDbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken)
            : await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);

        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetAllowStreamDownloader(It.IsAny<string>()))
            .Returns(false)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexDownloadClientType>(
            new DeterminePlexDownloadClientCommand(downloadTask.ToKey(), new TranscodeDecisionRequest(downloadTask))
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(PlexDownloadClientType.Direct);
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetDashTranscodeDecisionCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldCancelBeforeRequestingAStream_WhenOtherVideoMetadataIsCancelled()
    {
        // Arrange
        await SetupDatabase(91106, config => config.OtherVideoDownloadTasksCount = 1);
        var file = await IDbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken);
        var machineId = await IDbContext.GetPlexServerMachineIdentifierById(file.PlexServerId);
        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetAllowStreamDownloader(machineId))
            .Returns(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetDashTranscodeDecisionCommand>(c =>
                        c.PlexServerId == file.PlexServerId
                        && c.PlexLibraryId == file.PlexLibraryId
                        && c.DecisionRequest == new TranscodeDecisionRequest(file)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                ResultExtensions
                    .TaskIsCancelled(nameof(GetDashTranscodeDecisionCommand))
                    .ToResult<GetDashTranscodeDecisionResult>()
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexDownloadClientType>(
            new DeterminePlexDownloadClientCommand(file.ToKey(), new TranscodeDecisionRequest(file))
        );

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnDirect_WhenTranscodeUrlSuggestsDirect()
    {
        // Arrange
        await SetupDatabase(91102, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var selection = new TranscodeDecisionRequest(downloadTask);

        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetAllowStreamDownloader(It.IsAny<string>()))
            .Returns(true)
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetDashTranscodeDecisionCommand>(c =>
                        c.PlexServerId == downloadTask.PlexServerId
                        && c.PlexLibraryId == downloadTask.PlexLibraryId
                        && c.DecisionRequest == selection
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDashTranscodeDecisionResult
                    {
                        MediaIndex = 1,
                        PartIndex = 2,
                        PlexAccountId = 1,
                        GeneralDecisionCode = "1000",
                        GeneralDecisionText = "Direct play",
                        TranscodeDecisionCode = "1000",
                        TranscodeDecisionText = "Direct play",
                        VideoDecision = "copy",
                        AudioDecision = "copy",
                        PartDecision = "directplay",
                        TranscodedQuality = VideoQuality.FullHD,
                        SuggestedClientType = PlexDownloadClientType.Direct,
                    }
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexDownloadClientType>(
            new DeterminePlexDownloadClientCommand(downloadTask.ToKey(), selection)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(PlexDownloadClientType.Direct);
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnDash_WhenTranscodeUrlDoesNotSuggestDirect(bool otherVideo)
    {
        // Arrange
        await SetupDatabase(91103, config =>
        {
            config.MovieDownloadTasksCount = otherVideo ? 0 : 1;
            config.OtherVideoDownloadTasksCount = otherVideo ? 1 : 0;
        });

        DownloadTaskFileBase downloadTask = otherVideo
            ? await IDbContext.DownloadTaskOtherVideoFiles.SingleAsync(CancellationToken)
            : await IDbContext.DownloadTaskMovieFile.FirstAsync(CancellationToken);
        var selection = new TranscodeDecisionRequest(downloadTask);

        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetAllowStreamDownloader(It.IsAny<string>()))
            .Returns(true)
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetDashTranscodeDecisionCommand>(c =>
                        c.PlexServerId == downloadTask.PlexServerId
                        && c.PlexLibraryId == downloadTask.PlexLibraryId
                        && c.DecisionRequest == selection
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new GetDashTranscodeDecisionResult
                    {
                        MediaIndex = 1,
                        PartIndex = 2,
                        PlexAccountId = 1,
                        GeneralDecisionCode = "1000",
                        GeneralDecisionText = "Transcode",
                        TranscodeDecisionCode = "1001",
                        TranscodeDecisionText = "Transcode required",
                        VideoDecision = "transcode",
                        AudioDecision = "copy",
                        PartDecision = "transcode",
                        TranscodedQuality = VideoQuality.HD,
                        SuggestedClientType = PlexDownloadClientType.Dash,
                    }
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexDownloadClientType>(
            new DeterminePlexDownloadClientCommand(downloadTask.ToKey(), selection)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(PlexDownloadClientType.Dash);
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnFailure_WhenTranscodeDecisionFails()
    {
        // Arrange
        await SetupDatabase(91104, config =>
        {
            config.PlexServerCount = 1;
            config.MovieDownloadTasksCount = 1;
        });

        var downloadTask = IDbContext.DownloadTaskMovieFile.First();
        var selection = new TranscodeDecisionRequest(downloadTask);

        Mock.Mock<IServerSettingsModule>()
            .Setup(x => x.GetAllowStreamDownloader(It.IsAny<string>()))
            .Returns(true)
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetDashTranscodeDecisionCommand>(c =>
                        c.PlexServerId == downloadTask.PlexServerId
                        && c.PlexLibraryId == downloadTask.PlexLibraryId
                        && c.DecisionRequest == selection
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Fail<GetDashTranscodeDecisionResult>("decision failed"))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexDownloadClientType>(
            new DeterminePlexDownloadClientCommand(downloadTask.ToKey(), selection)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Select(x => x.Message).ShouldBe(["decision failed"]);
        Mock.Mock<IServerSettingsModule>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }
}
