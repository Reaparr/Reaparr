namespace Reaparr.Application.UnitTests;

public class GenerateDownloadTaskTvShowsCommandHandlerUnitTests
    : BaseUnitTest<GenerateDownloadTaskTvShowsCommandHandler>
{
    [Test]
    public void GenerateDownloadTaskTvShowsCommandValidator_ShouldRejectNullRequest()
    {
        // Arrange
        var validator = new GenerateDownloadTaskTvShowsCommandValidator();
        var command = new GenerateDownloadTaskTvShowsCommand((CreateDownloadTasksRequest)null!);

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(x => x.PropertyName == nameof(GenerateDownloadTaskTvShowsCommand.Request));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLeaveExistingRootAlone_WhenShowHasNoEpisodes(bool keepSeason)
    {
        await SetupDatabase(5958, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        var db = IDbContext;
        var show = await db.PlexTvShows.SingleAsync(CancellationToken);
        var root = show.MapToDownloadTask(null);
        root.DownloadStatus = DownloadStatus.Paused;
        db.DownloadTaskTvShow.Add(root);
        await db.SaveChangesAsync(CancellationToken);
        if (keepSeason)
            (await db.PlexTvShowEpisodes.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
        else
            (await db.PlexTvShowSeason.ExecuteDeleteAsync(CancellationToken)).ShouldBe(1);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.TvShow,
            SelectionKind = null,
            PlexLibraryId = show.PlexLibraryId,
            PlexServerId = show.PlexServerId,
            MediaIds = [show.Id],
            Qualities = [],
        };
        var validator = new GenerateDownloadTaskTvShowsCommandValidator();
        var command = new GenerateDownloadTaskTvShowsCommand([selection]);
        (await validator.ValidateAsync(command, CancellationToken)).IsValid.ShouldBeTrue();
        var invalid = new GenerateDownloadTaskTvShowsCommand([selection with { MediaIds = [] }]);
        (await validator.ValidateAsync(invalid, CancellationToken)).IsValid.ShouldBeFalse();

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Total.ShouldBe(0);
        result.Value.RootTaskIds.ShouldBeEmpty();
        using var after = IDbContext;
        var retained = await after.DownloadTaskTvShow.SingleAsync(CancellationToken);
        (retained.Id, retained.DownloadStatus).ShouldBe((root.Id, DownloadStatus.Paused));
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldHaveInsertedValidDownloadTaskTvShowsInDatabase_WhenGivenValidPlexTvShows()
    {
        // Arrange
        await SetupDatabase(5954, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 5;
            config.TvShowSeasonCount = 3;
            config.TvShowEpisodeCount = 3;
        });
        var plexTvShows = await IDbContext.PlexTvShows.IncludeAll().ToListAsync(CancellationToken);
        plexTvShows.ShouldNotBeEmpty();

        var firstTvShow = plexTvShows.First();
        var plexServerId = firstTvShow.PlexServerId;
        var plexLibraryId = firstTvShow.PlexLibraryId;

        var tvShows = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.TvShow,
                SelectionKind = null,
                MediaIds = plexTvShows.Select(x => x.Id).ToList(),
                PlexServerId = plexServerId,
                PlexLibraryId = plexLibraryId,
                Qualities = [],
            },
        };

        Mock.SetupCommand(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>)
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()));

        // Act
        var command = new GenerateDownloadTaskTvShowsCommand(tvShows);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var downloadTaskTvShows = await IDbContext.GetAllDownloadTasksByServerAsync(
            cancellationToken: CancellationToken
        );

        downloadTaskTvShows.Count.ShouldBe(5);

        foreach (var downloadTaskTvShow in downloadTaskTvShows)
        {
            downloadTaskTvShow.Id.ShouldNotBe(Guid.Empty);
            downloadTaskTvShow.RatingKey.ShouldBeGreaterThan(0);
            downloadTaskTvShow.Title.ShouldNotBeEmpty();
            downloadTaskTvShow.FullTitle.ShouldNotBeEmpty();
            downloadTaskTvShow.DownloadStatus.ShouldBe(DownloadStatus.Queued);

            downloadTaskTvShow.PlexServerId.ShouldBe(plexServerId);
            downloadTaskTvShow.PlexLibraryId.ShouldBe(plexLibraryId);

            downloadTaskTvShow.DownloadTaskType.ShouldBe(DownloadTaskType.TvShow);
            downloadTaskTvShow.MediaType.ShouldBe(PlexMediaType.TvShow);
            downloadTaskTvShow.Children.ShouldBeEmpty();
        }

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldForwardDirectEpisodeSelectionIntoSeasonExpansion()
    {
        // Arrange
        await SetupDatabase(5958, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var dbContext = IDbContext;
        var show = await dbContext.PlexTvShows.Include(x => x.Seasons).SingleAsync(CancellationToken);
        var seasonIds = show.Seasons.Select(x => x.Id).ToList();
        var directSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            MediaIds = [12345],
            PlexServerId = show.PlexServerId,
            PlexLibraryId = show.PlexLibraryId,
            Qualities = [],
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()))
            .Verifiable(Times.Once());

        // Act
        var result = await Sut.ExecuteAsync(
            new GenerateDownloadTaskTvShowsCommand(
                new CreateDownloadTasksRequest([
                    new DownloadMediaDTO
                    {
                        Type = PlexMediaType.TvShow,
                        SelectionKind = null,
                        MediaIds = [show.Id],
                        PlexServerId = show.PlexServerId,
                        PlexLibraryId = show.PlexLibraryId,
                        Qualities = [],
                    },
                    directSelection,
                ])
            ),
            CancellationToken
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<GenerateDownloadTaskTvShowSeasonsCommand>(generated =>
                            generated.Request.DownloadMedias.Any(dto =>
                                dto.Type == PlexMediaType.Season && dto.MediaIds.SequenceEqual(seasonIds)
                            )
                            && generated.Request.DownloadMedias.Any(dto =>
                                dto.Type == PlexMediaType.Episode
                                && dto.MediaIds.SequenceEqual(directSelection.MediaIds)
                                && dto.Qualities.SequenceEqual(directSelection.Qualities)
                            )
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldForwardCustomDestinationFolderPath_WhenCreatingSeasonsCommand()
    {
        // Arrange
        await SetupDatabase(5955, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        var plexTvShows = await IDbContext.PlexTvShows.IncludeAll().ToListAsync(CancellationToken);
        plexTvShows.ShouldNotBeEmpty();

        var firstTvShow = plexTvShows.First();

        var tvShows = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.TvShow,
                SelectionKind = null,
                MediaIds = plexTvShows.Select(x => x.Id).ToList(),
                PlexServerId = firstTvShow.PlexServerId,
                PlexLibraryId = firstTvShow.PlexLibraryId,
                Qualities = [],
            },
        };

        const string customPath = "/custom/destination/path";
        Mock.SetupCommand(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>)
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()));

        // Act
        var request = new CreateDownloadTasksRequest(tvShows, null, customPath);
        var command = new GenerateDownloadTaskTvShowsCommand(request);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<GenerateDownloadTaskTvShowSeasonsCommand>(cmd =>
                            cmd.Request.CustomDestinationFolderPath == customPath
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenCreatingSeasonDownloadTasksFails()
    {
        // Arrange
        await SetupDatabase(5956, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        var plexTvShows = await IDbContext.PlexTvShows.IncludeAll().ToListAsync(CancellationToken);
        plexTvShows.ShouldNotBeEmpty();

        var firstTvShow = plexTvShows.First();

        var tvShows = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.TvShow,
                SelectionKind = null,
                MediaIds = plexTvShows.Select(x => x.Id).ToList(),
                PlexServerId = firstTvShow.PlexServerId,
                PlexLibraryId = firstTvShow.PlexLibraryId,
                Qualities = [],
            },
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("Season task generation failed"));

        // Act
        var command = new GenerateDownloadTaskTvShowsCommand(tvShows);
        var result = await Sut.ExecuteAsync(command, CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldContain(x => x.Message.Contains("Season task generation failed"));

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GenerateDownloadTaskTvShowSeasonsCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }
}
