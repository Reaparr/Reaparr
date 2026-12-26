namespace Reaparr.Application.UnitTests;

public class GenerateDownloadTaskTvShowSeasonsCommandUnitTests
    : BaseCommandUnitTest<GenerateDownloadTaskTvShowSeasonsCommand>
{
    [Test]
    public void GenerateDownloadTaskTvShowSeasonsCommandValidator_ShouldRejectNullRequest()
    {
        // Arrange
        var command = new GenerateDownloadTaskTvShowSeasonsCommand(null!);
        var validator = new GenerateDownloadTaskTvShowSeasonsCommandValidator();

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(x => x.PropertyName == nameof(GenerateDownloadTaskTvShowSeasonsCommand.Request));
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenCreatingEpisodeDownloadTasksFails()
    {
        // Arrange
        await SetupDatabase(5957, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });

        var plexSeasons = await IDbContext.PlexTvShowSeason.IncludeAll().ToListAsync(CancellationToken);

        var seasons = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Season,
                SelectionKind = null,
                MediaIds = plexSeasons.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("Episode task generation failed"));

        // Act
        var command = new GenerateDownloadTaskTvShowSeasonsCommand(new CreateDownloadTasksRequest(seasons));
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldBe("Episode task generation failed");
        using var after = IDbContext;
        (await after.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();

        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), It.IsAny<CancellationToken>()),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldForwardDirectEpisodeQualityWithoutAddingDefaultQuality()
    {
        // Arrange
        await SetupDatabase(5959, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var dbContext = IDbContext;
        var episodes = await dbContext
            .PlexTvShowEpisodes.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var selectedEpisode = episodes[0];
        var unselectedEpisode = episodes[1];
        var defaultQuality = selectedEpisode.MediaDataList.Single();
        var directQuality = FakeData.GetPlexTvShowEpisodeMediaData(new Seed(5961)).Generate();
        dbContext
            .Entry(directQuality)
            .CurrentValues.SetValues(
                new
                {
                    PlexTvShowEpisodeId = selectedEpisode.Id,
                    selectedEpisode.PlexServerId,
                    selectedEpisode.PlexLibraryId,
                    selectedEpisode.PlexApiRatingKey,
                    PlexApiMediaId = defaultQuality.PlexApiMediaId + 1,
                    PlexApiPartId = defaultQuality.PlexApiPartId + 1,
                    VideoQuality = VideoQuality.SD,
                    OriginalFilename = "episode.480p.mkv",
                }
            );
        dbContext.PlexTvShowEpisodeData.Add(directQuality);
        await dbContext.SaveChangesAsync(CancellationToken);
        var season = await dbContext.PlexTvShowSeason.Include(x => x.Episodes).SingleAsync(CancellationToken);
        var directSelection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            MediaIds = [selectedEpisode.Id],
            PlexServerId = selectedEpisode.PlexServerId,
            PlexLibraryId = selectedEpisode.PlexLibraryId,
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaDataType = PlexMediaType.Episode,
                    MediaId = selectedEpisode.Id,
                    DataId = directQuality.Id,
                    VideoQuality = directQuality.VideoQuality,
                },
            ],
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowSeasonsCommand(
                new CreateDownloadTasksRequest([
                    new DownloadMediaDTO
                    {
                        Type = PlexMediaType.Season,
                        SelectionKind = null,
                        MediaIds = [season.Id],
                        PlexServerId = season.PlexServerId,
                        PlexLibraryId = season.PlexLibraryId,
                        Qualities = [],
                    },
                    directSelection,
                ])
            )
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<GenerateDownloadTaskTvShowEpisodesCommand>(command =>
                            command.Request.DownloadMedias.Count == 2
                            && command.Request.DownloadMedias.Any(dto =>
                                dto.MediaIds.SequenceEqual(new[] { selectedEpisode.Id })
                                && dto.Qualities.SequenceEqual(directSelection.Qualities)
                            )
                            && command.Request.DownloadMedias.Any(dto =>
                                dto.MediaIds.SequenceEqual(new[] { unselectedEpisode.Id }) && dto.Qualities.Count == 0
                            )
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
    }

    [Test]
    public async Task ShouldExcludeEpisodesWithQueuedFilesFromInheritedExpansion()
    {
        // Arrange
        await SetupDatabase(5962, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var dbContext = IDbContext;
        var season = await dbContext
            .PlexTvShowSeason.Include(x => x.Episodes)
                .ThenInclude(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var episodes = season.Episodes.OrderBy(x => x.Id).ToArray();
        var alreadyQueuedEpisode = episodes[0];
        var inheritedEpisode = episodes[1];
        var episodeTask = alreadyQueuedEpisode.MapToDownloadTask(null);
        episodeTask.ParentId = Guid.NewGuid();
        var part = alreadyQueuedEpisode.MediaDataList.First();
        var queuedFile = new DownloadTaskTvShowEpisodeFile
        {
            Id = Guid.NewGuid(),
            PlexApiMediaId = part.PlexApiMediaId,
            PlexApiPartId = part.PlexApiPartId,
            FileName = part.GetFileName,
            HashId = null,
            DownloadStatus = DownloadStatus.Queued,
            CreatedAt = DateTime.UtcNow,
            FullTitle = part.OriginalFilename,
            PlexApiRatingKey = part.PlexApiRatingKey,
            Title = part.GetFileName,
            VideoQuality = part.VideoQuality,
            PlexServerId = alreadyQueuedEpisode.PlexServerId,
            PlexLibraryId = alreadyQueuedEpisode.PlexLibraryId,
            FileLocationUrl = part.Key,
            DirectoryMeta = new DownloadTaskDirectory
            {
                DownloadRootPath = string.Empty,
                DestinationRootPath = string.Empty,
                MovieFolder = string.Empty,
                TvShowFolder = string.Empty,
                SeasonFolder = string.Empty,
                MusicArtistFolder = string.Empty,
                MusicAlbumFolder = string.Empty,
                PhotoFolder = string.Empty,
                OtherVideoFolder = string.Empty,
                KeepCompletedInDownloadFolder = false,
            },
            DataTotal = part.Size,
            DataReceived = 0,
            DownloadSpeed = 0,
            DirectDownloadSnapshot = null,
            DownloadClientType = PlexDownloadClientType.Direct,
            FileTransferSpeed = 0,
            FileDataTransferred = 0,
            TimeRemaining = 0,
            DestinationFolderPathId = null,
            Parent = episodeTask,
            ParentId = episodeTask.Id,
        };
        episodeTask.Children.Add(queuedFile);
        var seasonTask = season.MapToDownloadTask(null);
        seasonTask.ParentId = Guid.NewGuid();
        seasonTask.Children.Add(episodeTask);
        episodeTask.ParentId = seasonTask.Id;
        var show = await dbContext.PlexTvShows.SingleAsync(CancellationToken);
        var showTask = show.MapToDownloadTask(null);
        showTask.Children.Add(seasonTask);
        seasonTask.ParentId = showTask.Id;
        dbContext.DownloadTaskTvShow.Add(showTask);
        await dbContext.SaveChangesAsync(CancellationToken);
        var queuedFileId = queuedFile.Id;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(It.IsAny<GenerateDownloadTaskTvShowEpisodesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new DownloadTaskCreationReport()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowSeasonsCommand(
                new CreateDownloadTasksRequest([
                    new DownloadMediaDTO
                    {
                        Type = PlexMediaType.Season,
                        SelectionKind = null,
                        MediaIds = [season.Id],
                        PlexServerId = season.PlexServerId,
                        PlexLibraryId = season.PlexLibraryId,
                        Qualities = [],
                    },
                ])
            )
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<GenerateDownloadTaskTvShowEpisodesCommand>(command =>
                            command.Request.DownloadMedias.Count == 1
                            && command
                                .Request.DownloadMedias.Single()
                                .MediaIds.SequenceEqual(new[] { inheritedEpisode.Id })
                            && command.Request.DownloadMedias.Single().Qualities.Count == 0
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        (
            await dbContext
                .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.ParentId,
                    x.PlexApiRatingKey,
                    x.DownloadStatus,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe([
            new
            {
                Id = queuedFileId,
                ParentId = episodeTask.Id,
                PlexApiRatingKey = alreadyQueuedEpisode.PlexApiRatingKey,
                DownloadStatus = DownloadStatus.Queued,
            },
        ]);
    }
}
