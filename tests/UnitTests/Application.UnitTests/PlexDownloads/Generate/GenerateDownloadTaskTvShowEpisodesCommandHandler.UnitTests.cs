using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class GenerateDownloadTaskTvShowEpisodesCommandHandlerUnitTests
    : BaseCommandUnitTest<GenerateDownloadTaskTvShowEpisodesCommand>
{
    private readonly DownloadTaskTvShowValidator _validator = new();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldLeaveNoEpisodeHierarchy_WhenQueueLogFailsOrSourceHasNoParts(bool rejectLog)
    {
        // Arrange
        await SetupDatabase(91336, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        await using var db = (ReaparrDbContext)IDbContext;
        var episode = await db.PlexTvShowEpisodes.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        var part = episode.MediaDataList.Single();
        (await db.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        if (rejectLog)
        {
            var table = db.Model.FindEntityType(typeof(DownloadTaskTvShowEpisodeFileLog))!.GetTableName()!;
            var sql =
                $"CREATE TRIGGER RejectLog BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'queue log rejected'); END;";
            await db.Database.ExecuteSqlRawAsync(sql, CancellationToken);
        }
        else
            (await db.PlexTvShowEpisodeData.Where(x => x.Id == part.Id).ExecuteDeleteAsync(CancellationToken)).ShouldBe(
                1
            );
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            MediaIds = [episode.Id],
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = episode.PlexLibraryId,
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowEpisodesCommand([selection])
        );

        // Assert
        if (rejectLog)
        {
            result.IsFailed.ShouldBeTrue();
            result.Errors.Single().Message.ShouldContain("queue log rejected");
        }
        else
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            result.Value.Total.ShouldBe(0);
            result.Value.RootTaskIds.ShouldBeEmpty();
        }
        using var after = IDbContext;
        (await after.PlexTvShowEpisodes.SingleAsync(CancellationToken)).Id.ShouldBe(episode.Id);
        (await after.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowEpisode.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowEpisodeFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await after.DownloadTaskTvShowEpisodeFileLogs.AnyAsync(CancellationToken)).ShouldBeFalse();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldQueueEverySelectedPartWithDistinctPaths_WhenEpisodeHasMultipleParts(
        bool generatedNames,
        bool sameOriginal
    )
    {
        // Arrange
        var seed = await SetupDatabase(91335, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });
        var dbContext = IDbContext;
        var episodes = await dbContext
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var episode = episodes[0];
        var singlePartEpisode = episodes[1];
        var firstPart = episode.MediaDataList.Single();
        dbContext
            .Entry(firstPart)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiMediaId = 81001L,
                    PlexApiPartId = 82001L,
                    Size = 1000L,
                    OriginalFilename = "episode.cd1.mkv",
                    GeneratedFilename = generatedNames ? "Episode.1080p.mkv" : null,
                    Key = "/library/parts/82001/file.mkv",
                }
            );
        var secondPart = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate();
        dbContext
            .Entry(secondPart)
            .CurrentValues.SetValues(
                new
                {
                    PlexTvShowEpisodeId = episode.Id,
                    episode.PlexServerId,
                    episode.PlexLibraryId,
                    episode.PlexApiRatingKey,
                    PlexApiMediaId = 81001L,
                    PlexApiPartId = 82002L,
                    Size = 2000L,
                    OriginalFilename = sameOriginal ? @"D:\second\episode.cd1.mkv" : "episode.cd2.mkv",
                    GeneratedFilename = generatedNames ? "Episode.1080p.mkv" : null,
                    Key = "/library/parts/82002/file.mkv",
                }
            );
        var otherQuality = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate();
        dbContext
            .Entry(otherQuality)
            .CurrentValues.SetValues(
                new
                {
                    PlexTvShowEpisodeId = episode.Id,
                    episode.PlexServerId,
                    episode.PlexLibraryId,
                    episode.PlexApiRatingKey,
                    PlexApiMediaId = 81002L,
                    PlexApiPartId = 82003L,
                }
            );
        dbContext.PlexTvShowEpisodeData.AddRange(secondPart, otherQuality);
        await dbContext.SaveChangesAsync(CancellationToken);
        var singlePart = singlePartEpisode.MediaDataList.Single();
        var request = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            MediaIds = [episode.Id, singlePartEpisode.Id],
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = episode.PlexLibraryId,
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaDataType = PlexMediaType.Episode,
                    MediaId = episode.Id,
                    DataId = firstPart.Id,
                    VideoQuality = firstPart.VideoQuality,
                },
            ],
        };
        (await dbContext.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken)).ShouldBeEmpty();
        episode.MediaDataList.Select(x => x.PlexApiPartId).Order().ShouldBe([82001, 82002, 82003]);

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowEpisodesCommand([
                request,
                request with
                {
                    MediaIds = [episode.Id],
                    Qualities = [],
                    KeepCompletedInDownloadFolder = true,
                },
            ])
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Episodes.ShouldBe(2);
        var tasks = await dbContext.DownloadTaskTvShowEpisode.Include(x => x.Children).ToListAsync(CancellationToken);
        var target = tasks.Single(x => x.PlexApiRatingKey == episode.PlexApiRatingKey);
        result.Value.RootTaskIds.ShouldBe(
            await dbContext.DownloadTaskTvShow.Select(x => x.Id).ToArrayAsync(CancellationToken)
        );
        var files = target.Children.OrderBy(x => x.PlexApiPartId).ToArray();
        files.Select(x => x.DirectoryMeta.KeepCompletedInDownloadFolder).ShouldBe([true, true]);
        files
            .Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.FileLocationUrl, x.DataTotal))
            .ShouldBe([
                (81001, 82001, "/library/parts/82001/file.mkv", 1000L),
                (81001, 82002, "/library/parts/82002/file.mkv", 2000L),
            ]);
        files
            .Select(x => x.FileName)
            .ShouldBe(
                generatedNames ? ["Episode.1080p.part82001.mkv", "Episode.1080p.part82002.mkv"]
                : sameOriginal ? ["episode.cd1.part82001.mkv", "episode.cd1.part82002.mkv"]
                : ["episode.cd1.mkv", "episode.cd2.mkv"]
            );
        files.Select(x => x.DownloadFilePath).Distinct().Count().ShouldBe(2);
        files.Select(x => x.DestinationFilePath).Distinct().Count().ShouldBe(2);
        files.Select(x => x.ParentId).ShouldBe([target.Id, target.Id]);
        target.Calculate().DataTotal.ShouldBe(3000L);
        files[0].DownloadStatus = DownloadStatus.Completed;
        target.Calculate();
        target.DownloadStatus.ShouldNotBe(DownloadStatus.Completed);
        files[1].DownloadStatus = DownloadStatus.Completed;
        target.Calculate();
        target.DownloadStatus.ShouldBe(DownloadStatus.Completed);
        var control = tasks.Single(x => x.PlexApiRatingKey == singlePartEpisode.PlexApiRatingKey).Children.Single();
        control.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBeFalse();
        (control.PlexApiPartId, control.FileName, control.DataTotal).ShouldBe(
            (singlePart.PlexApiPartId, singlePart.GetFileName, singlePart.Size)
        );
        (await dbContext.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(3);
        var logs = await dbContext
            .DownloadTaskTvShowEpisodeFileLogs.Where(x => x.DownloadTaskTvShowEpisodeId == target.Id)
            .OrderBy(x => x.DownloadTaskFileId)
            .Select(x => x.DownloadTaskFileId)
            .ToListAsync(CancellationToken);
        logs.ShouldBe(files.Select(x => x.Id).Order().ToList());

        var originalFiles = await dbContext
            .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.ParentId,
                x.FileName,
                x.DownloadStatus,
                x.PlexApiMediaId,
                x.PlexApiPartId,
            })
            .ToListAsync(CancellationToken);
        var originalLogIds = await dbContext
            .DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);

        // A second completed request must not create fresh file rows, paths, or queue logs.
        var repeated = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowEpisodesCommand([request])
        );
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.Count.ShouldBe(0);
        repeated.Value.Episodes.ShouldBe(0);
        (
            await dbContext
                .DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.ParentId,
                    x.FileName,
                    x.DownloadStatus,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(originalFiles);
        (
            await dbContext
                .DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(CancellationToken)
        ).ShouldBe(originalLogIds);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldAddOnlyMissingOwnedParts_WhenRequestsOverlapAndAnotherQualityIsSelected(bool differentOwner)
    {
        // Arrange
        var seed = await SetupDatabase(91336, config =>
        {
            config.PlexServerCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.SonarrIntegrationCount = 2;
        });
        var dbContext = IDbContext;
        var owners = await dbContext.SonarrIntegrations.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        owners.Count.ShouldBe(2);
        var firstOwner = new IntegrationIdentity(IntegrationType.Sonarr, owners[0].Id);
        var targetOwner = differentOwner ? new IntegrationIdentity(IntegrationType.Sonarr, owners[1].Id) : firstOwner;
        var episode = await dbContext
            .PlexTvShowEpisodes.AsTracking()
            .Include(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var firstPart = episode.MediaDataList.Single();
        dbContext
            .Entry(firstPart)
            .CurrentValues.SetValues(
                new
                {
                    PlexApiMediaId = 91001L,
                    PlexApiPartId = 92001L,
                    OriginalFilename = "episode.first.mkv",
                    GeneratedFilename = (string?)null,
                }
            );
        await dbContext.SaveChangesAsync(CancellationToken);
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            MediaIds = [episode.Id],
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = episode.PlexLibraryId,
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaDataType = PlexMediaType.Episode,
                    MediaId = episode.Id,
                    DataId = firstPart.Id,
                    VideoQuality = firstPart.VideoQuality,
                },
            ],
        };
        var firstResult = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowEpisodesCommand(
                new CreateDownloadTasksRequest([selection], integration: firstOwner)
            )
        );
        firstResult.IsSuccess.ShouldBeTrue();
        firstResult.Errors.Count.ShouldBe(0);
        firstResult.Value.Episodes.ShouldBe(1);
        var original = await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(CancellationToken);
        original.SonarrIntegrationId.ShouldBe(firstOwner.Id);
        (original.PlexApiMediaId, original.PlexApiPartId).ShouldBe((91001, 92001));
        await dbContext.SetDownloadStatus(original.ToKey(), DownloadStatus.Paused);
        var originalRootId = await dbContext.DownloadTaskTvShow.Select(x => x.Id).SingleAsync(CancellationToken);
        await dbContext.DownloadTaskTvShowEpisodeFile.ExecuteUpdateAsync(
            x => x.SetProperty(file => file.DataReceived, 512L),
            CancellationToken
        );
        firstPart.GeneratedFilename = "refreshed.mkv";
        var secondPart = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate();
        dbContext
            .Entry(secondPart)
            .CurrentValues.SetValues(
                new
                {
                    PlexTvShowEpisodeId = episode.Id,
                    episode.PlexServerId,
                    episode.PlexLibraryId,
                    episode.PlexApiRatingKey,
                    PlexApiMediaId = 91001L,
                    PlexApiPartId = 92002L,
                    OriginalFilename = "episode.second.mkv",
                    GeneratedFilename = original.FileName,
                }
            );
        var otherQuality = FakeData.GetPlexTvShowEpisodeMediaData(seed).Generate();
        dbContext
            .Entry(otherQuality)
            .CurrentValues.SetValues(
                new
                {
                    PlexTvShowEpisodeId = episode.Id,
                    episode.PlexServerId,
                    episode.PlexLibraryId,
                    episode.PlexApiRatingKey,
                    PlexApiMediaId = 91002L,
                    PlexApiPartId = 92001L,
                    OriginalFilename = "episode.other-quality.mkv",
                }
            );
        dbContext.PlexTvShowEpisodeData.AddRange(secondPart, otherQuality);
        await dbContext.SaveChangesAsync(CancellationToken);
        var overlappingRequest = new GenerateDownloadTaskTvShowEpisodesCommand(
            new CreateDownloadTasksRequest([selection], integration: targetOwner)
        );

        // Act
        var overlap = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(overlappingRequest);
        var repeated = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(overlappingRequest);

        // Assert — the overlap adds the missing part, not a duplicate of the retained first file.
        overlap.IsSuccess.ShouldBeTrue();
        overlap.Errors.Count.ShouldBe(0);
        overlap.Value.Episodes.ShouldBe(1);
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Errors.Count.ShouldBe(0);
        repeated.Value.Episodes.ShouldBe(0);
        var targetFiles = await dbContext
            .DownloadTaskTvShowEpisodeFile.Where(x => x.SonarrIntegrationId == targetOwner.Id)
            .OrderBy(x => x.PlexApiPartId)
            .ToListAsync(CancellationToken);
        targetFiles.Select(x => (x.PlexApiMediaId, x.PlexApiPartId)).ShouldBe([(91001, 92001), (91001, 92002)]);
        var retained = await dbContext.DownloadTaskTvShowEpisodeFile.SingleAsync(
            x => x.Id == original.Id,
            CancellationToken
        );
        (
            retained.ParentId,
            retained.FileName,
            retained.DownloadFilePath,
            retained.DestinationFilePath,
            retained.DownloadStatus
        ).ShouldBe(
            (
                original.ParentId,
                original.FileName,
                original.DownloadFilePath,
                original.DestinationFilePath,
                DownloadStatus.Paused
            )
        );
        if (differentOwner)
            targetFiles.Select(x => x.ParentId).ShouldNotContain(original.ParentId);
        retained.DataReceived.ShouldBe(512);
        var added = targetFiles.Single(x => x.PlexApiPartId == 92002L);
        added.FileName.ShouldBe(differentOwner ? original.FileName : "episode.first.part92002.mkv");
        added.Title.ShouldBe(added.FileName);
        added.FullTitle.ShouldBe($"{episode.FullTitle}/{added.FileName}");
        targetFiles.Select(x => x.DownloadFilePath).Distinct().Count().ShouldBe(2);
        targetFiles.Select(x => x.DestinationFilePath).Distinct().Count().ShouldBe(2);

        // Select the other quality with the same PartId: media identity must also be compared.
        var otherSelection = selection with
        {
            Qualities =
            [
                new PlexMediaQualityDTO
                {
                    MediaDataType = PlexMediaType.Episode,
                    MediaId = episode.Id,
                    DataId = otherQuality.Id,
                    VideoQuality = otherQuality.VideoQuality,
                },
            ],
        };
        var otherResult = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowEpisodesCommand(
                new CreateDownloadTasksRequest([otherSelection], integration: targetOwner)
            )
        );
        otherResult.IsSuccess.ShouldBeTrue();
        otherResult.Errors.Count.ShouldBe(0);
        otherResult.Value.Episodes.ShouldBe(1);
        var allFiles = await dbContext.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        allFiles
            .Where(x => x.SonarrIntegrationId == targetOwner.Id)
            .OrderBy(x => x.PlexApiMediaId)
            .ThenBy(x => x.PlexApiPartId)
            .Select(x => (x.PlexApiMediaId, x.PlexApiPartId))
            .ShouldBe([(91001, 92001), (91001, 92002), (91002, 92001)]);
        allFiles
            .Where(x => x.SonarrIntegrationId != targetOwner.Id)
            .Select(x => x.Id)
            .ShouldBe(differentOwner ? [original.Id] : []);
        var roots = await dbContext
            .DownloadTaskTvShow.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.SonarrIntegrationId })
            .ToListAsync(CancellationToken);
        roots.Single(x => x.Id == originalRootId).SonarrIntegrationId.ShouldBe(firstOwner.Id);
        roots
            .Select(x => x.SonarrIntegrationId)
            .Order()
            .ShouldBe(differentOwner ? new Guid?[] { firstOwner.Id, targetOwner.Id }.Order() : [firstOwner.Id]);
        (
            await dbContext
                .DownloadTaskTvShowEpisodeFileLogs.OrderBy(x => x.DownloadTaskFileId)
                .Select(x => x.DownloadTaskFileId)
                .ToListAsync(CancellationToken)
        ).ShouldBe(allFiles.Select(x => x.Id).ToList());
    }

    [Test]
    public void GenerateDownloadTaskTvShowEpisodesCommandValidator_ShouldRejectNullRequest()
    {
        // Arrange
        var command = new GenerateDownloadTaskTvShowEpisodesCommand((CreateDownloadTasksRequest)null!);
        var validator = new GenerateDownloadTaskTvShowEpisodesCommandValidator();

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(x => x.PropertyName == nameof(GenerateDownloadTaskTvShowEpisodesCommand.Request));
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenPlexTvShowsAreEmpty()
    {
        // Arrange
        await SetupDatabase(84901);
        var downloadMediaDtos = new List<DownloadMediaDTO>();

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldGenerateValidTvShowDownloadTaskWithEpisodeDownloadTask_WhenNoDownloadTasksExist()
    {
        // Arrange
        await SetupDatabase(47893, config =>
        {
            config.TvShowCount = 5;
            config.TvShowSeasonCount = 5;
            config.TvShowEpisodeCount = 5;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        var plexSeasons = plexTvShows.SelectMany(x => x.Seasons).ToList();
        var plexEpisodes = plexSeasons.SelectMany(x => x.Episodes).ToList();
        var expectedSeasonCount = plexSeasons.Count;
        var expectedEpisodeCount = plexEpisodes.Count;
        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var request = new CreateDownloadTasksRequest(downloadMediaDtos, 99);
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(request);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);
        downloadTaskTvShows.Count.ShouldBe(5);

        var downloadTaskSeasons = downloadTaskTvShows.SelectMany(x => x.Children).ToList();
        downloadTaskSeasons.Count.ShouldBe(expectedSeasonCount);

        var downloadTaskEpisodes = downloadTaskSeasons.SelectMany(x => x.Children).ToList();
        downloadTaskEpisodes.Count.ShouldBe(expectedEpisodeCount);

        var downloadTaskEpisodeFiles = downloadTaskEpisodes.SelectMany(x => x.Children).ToList();
        downloadTaskEpisodeFiles.Count.ShouldBe(expectedEpisodeCount);

        foreach (var downloadTaskTvShow in downloadTaskTvShows)
        {
            downloadTaskTvShow.Calculate();
            var validationResult = await _validator.ValidateAsync(downloadTaskTvShow, CancellationToken);

            // Ignore DownloadDirectory and DestinationDirectory errors as these are set in the DownloadJob
            var validErrors = validationResult.Errors.FindAll(x =>
                !x.PropertyName.Contains(nameof(DownloadTaskFileBase.DownloadDirectory))
                && !x.PropertyName.Contains(nameof(DownloadTaskFileBase.DestinationDirectory))
            );
            validErrors.ShouldBeEmpty();
        }

        foreach (var episodeFile in downloadTaskEpisodeFiles)
        {
            episodeFile.DestinationFolderPathId.ShouldBe(99);
        }
    }

    [Test]
    public async Task ShouldGenerateValidEpisodeDownloadTask_WhenTvShowParentDownloadTaskAlreadyExist()
    {
        // Arrange
        await SetupDatabase(52051, config =>
        {
            config.TvShowCount = 5;
            config.TvShowSeasonCount = 5;
            config.TvShowEpisodeCount = 5;
        });
        var dbContext = IDbContext;
        var plexTvShows = await dbContext.PlexTvShows.IncludeAll().ToListAsync(CancellationToken);
        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        var expectedTvShowCount = plexTvShows.Count;
        var expectedSeasonCount = plexTvShows.SelectMany(x => x.Seasons).Count();
        var expectedEpisodeCount = plexEpisodes.Count;

        // Create a download task for the TV-show
        var createdTvShowDownloadTask = plexTvShows.First().MapToDownloadTask(null);
        dbContext.DownloadTaskTvShow.Add(createdTvShowDownloadTask);
        await dbContext.SaveChangesAsync(CancellationToken);

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);
        downloadTaskTvShows.Count.ShouldBe(expectedTvShowCount);
        var downloadTaskSeasons = downloadTaskTvShows.SelectMany(x => x.Children).ToList();
        downloadTaskSeasons.Count.ShouldBe(expectedSeasonCount);
        var downloadTaskEpisodes = downloadTaskSeasons.SelectMany(x => x.Children).ToList();
        downloadTaskEpisodes.Count.ShouldBe(expectedEpisodeCount);
        var downloadTaskEpisodeFiles = downloadTaskEpisodes.SelectMany(x => x.Children).ToList();
        downloadTaskEpisodeFiles.Count.ShouldBe(expectedEpisodeCount);

        downloadTaskTvShows.FirstOrDefault(x => x.Id == createdTvShowDownloadTask.Id).ShouldNotBeNull();
    }

    [Test]
    public async Task ShouldIgnoreNonExistentEpisodeIds_WhenProcessingValidEpisodes()
    {
        // Arrange
        await SetupDatabase(34567, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 3;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        var validEpisodeIds = plexEpisodes.Select(x => x.Id).ToList();
        var invalidEpisodeIds = new List<int> { 99999, 88888, 77777 }; // Non-existent IDs

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = validEpisodeIds.Concat(invalidEpisodeIds).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);
        downloadTaskTvShows.Count.ShouldBe(1);

        var downloadTaskEpisodes = downloadTaskTvShows.SelectMany(x => x.Children).SelectMany(x => x.Children).ToList();
        downloadTaskEpisodes.Count.ShouldBe(3); // Only valid episodes should be processed
    }

    [Test]
    public async Task ShouldHandleDuplicateEpisodeIds_WithoutCreatingDuplicateDownloadTasks()
    {
        // Arrange
        await SetupDatabase(45678, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        var episodeIds = plexEpisodes.Select(x => x.Id).ToList();
        var duplicatedEpisodeIds = episodeIds.Concat(episodeIds).ToList(); // Duplicate all IDs

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = duplicatedEpisodeIds,
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);
        downloadTaskTvShows.Count.ShouldBe(1);

        var downloadTaskEpisodes = downloadTaskTvShows.SelectMany(x => x.Children).SelectMany(x => x.Children).ToList();
        downloadTaskEpisodes.Count.ShouldBe(2); // Should not create duplicates
    }

    [Test]
    public async Task ShouldCreateNewDownloadTasks_WhenSomeEpisodesAlreadyHaveDownloadTasks()
    {
        // Arrange
        await SetupDatabase(56789, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 2;
            config.TvShowEpisodeCount = 3;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 1;
        });

        var dbContext = IDbContext;
        var plexTvShow = await dbContext.PlexTvShows.IncludeAll().FirstOrDefaultAsync(CancellationToken);
        plexTvShow.ShouldNotBeNull();
        var plexEpisodes = plexTvShow.Seasons.SelectMany(x => x.Episodes).ToList();
        plexEpisodes.Count.ShouldBe(6);

        // Create a complete download task hierarchy for the first episode only
        var tvShowDownloadTask = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .IncludeAll()
            .FirstOrDefaultAsync(CancellationToken);
        tvShowDownloadTask.ShouldNotBeNull();

        // Copy tv-show key over to the download task
        tvShowDownloadTask.UpdateInitProperty(nameof(tvShowDownloadTask.PlexApiRatingKey), plexTvShow.PlexApiRatingKey);

        // Copy season key over to the download task
        var season = plexTvShow.Seasons.FirstOrDefault();
        var seasonDownloadTask = tvShowDownloadTask.Children.FirstOrDefault();
        season.ShouldNotBeNull();
        seasonDownloadTask.ShouldNotBeNull();

        seasonDownloadTask.UpdateInitProperty(nameof(seasonDownloadTask.PlexApiRatingKey), season.PlexApiRatingKey);

        // Copy episode key over to the download task
        var episode = season.Episodes.FirstOrDefault();
        var episodeDownloadTask = seasonDownloadTask.Children.FirstOrDefault();
        episode.ShouldNotBeNull();
        episodeDownloadTask.ShouldNotBeNull();
        episodeDownloadTask.UpdateInitProperty(nameof(episodeDownloadTask.PlexApiRatingKey), episode.PlexApiRatingKey);
        tvShowDownloadTask.SetDownloadStatus(DownloadStatus.Completed);

        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());

        dbContext = IDbContext;
        dbContext.DownloadTaskTvShow.Count().ShouldBe(1);
        dbContext.DownloadTaskTvShowSeason.Count().ShouldBe(2);
        dbContext.DownloadTaskTvShowEpisode.Count().ShouldBe(6);
        dbContext.DownloadTaskTvShowEpisodeFile.Count().ShouldBe(7);

        var downloadTaskEpisodes = await dbContext.DownloadTaskTvShowEpisode.ToListAsync(CancellationToken);

        // Verify the existing episode download task still exists
        downloadTaskEpisodes.ShouldContain(x => x.PlexApiRatingKey == episodeDownloadTask.PlexApiRatingKey);
        (await dbContext.GetDownloadStatusAsync(episodeDownloadTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(seasonDownloadTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(tvShowDownloadTask.ToKey())).ShouldBe(DownloadStatus.Queued);
        (await dbContext.GetDownloadStatusAsync(episodeDownloadTask.Children.Single().ToKey())).ShouldBe(
            DownloadStatus.Completed
        );
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Arguments(false, false, true)]
    [Arguments(true, true, true)]
    public async Task ShouldKeepTvTreesSeparate_WhenServersShareRatingKeys(
        bool reverse,
        bool existing,
        bool sameServer = false
    )
    {
        // Arrange
        await SetupDatabase(67891, config =>
        {
            config.PlexServerCount = sameServer ? 1 : 2;
            config.PlexTvShowLibraryCount = sameServer ? 2 : 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var shows = await db
            .PlexTvShows.AsTracking()
            .Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .OrderBy(x => x.PlexLibraryId)
            .ToArrayAsync(CancellationToken);
        shows.Select(x => x.PlexServerId).Distinct().Count().ShouldBe(sameServer ? 1 : 2);
        shows.Select(x => x.PlexLibraryId).Distinct().Count().ShouldBe(2);
        db.Entry(shows[1]).CurrentValues.SetValues(new { shows[0].PlexApiRatingKey });
        await db.SaveChangesAsync(CancellationToken);
        var selections = shows
            .Select(show => new DownloadMediaDTO
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                PlexServerId = show.PlexServerId,
                PlexLibraryId = show.PlexLibraryId,
                MediaIds = [show.Seasons.Single().Episodes.Single().Id],
                Qualities = [],
            })
            .ToList();
        if (reverse)
            selections.Reverse();
        Guid? previous = null;
        if (existing)
        {
            var initial = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
                new GenerateDownloadTaskTvShowEpisodesCommand([selections[0]])
            );
            initial.IsSuccess.ShouldBeTrue();
            previous = initial.Value.RootTaskIds.Single();
            var completed = await db.DownloadTaskTvShow.AsTracking().IncludeAll().SingleAsync(CancellationToken);
            completed.SetDownloadStatus(DownloadStatus.Completed);
            await db.SaveChangesAsync(CancellationToken);
        }

        var command = new GenerateDownloadTaskTvShowEpisodesCommand(selections);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);
        var repeat = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Episodes.ShouldBe(existing ? 1 : 2);
        repeat.IsSuccess.ShouldBeTrue();
        repeat.Errors.Count.ShouldBe(0);
        repeat.Value.Total.ShouldBe(0);
        using var after = IDbContext;
        var roots = await after
            .DownloadTaskTvShow.IncludeAll()
            .ToDictionaryAsync(x => x.PlexLibraryId, CancellationToken);
        roots.Keys.Order().ShouldBe(shows.Select(x => x.PlexLibraryId));
        var expectedIds = roots.Values.Select(x => x.Id).Order().ToArray();
        result.Value.RootTaskIds.Order().ShouldBe(expectedIds);
        repeat.Value.RootTaskIds.Order().ShouldBe(expectedIds);
        if (previous.HasValue)
            roots[selections[0].PlexLibraryId].Id.ShouldBe(previous.Value);
        var logs = await after.DownloadTaskTvShowEpisodeFileLogs.ToDictionaryAsync(
            x => x.DownloadTaskFileId,
            CancellationToken
        );
        logs.Count.ShouldBe(2);
        var snapshots = await after.GetDownloadSnapshotByServerAsync(cancellationToken: CancellationToken);
        snapshots.Count.ShouldBe(sameServer ? 1 : 2);
        foreach (var show in shows)
        {
            var root = roots[show.PlexLibraryId];
            var season = root.Children.Single();
            var episode = season.Children.Single();
            var file = episode.Children.Single();
            var expectedStatus = root.Id == previous ? DownloadStatus.Completed : DownloadStatus.Queued;
            foreach (var node in new DownloadTaskBase[] { root, season, episode, file })
                (node.PlexServerId, node.PlexLibraryId, node.DownloadStatus).ShouldBe(
                    (show.PlexServerId, show.PlexLibraryId, expectedStatus)
                );
            root.PlexApiRatingKey.ShouldBe(show.PlexApiRatingKey);
            episode.PlexApiRatingKey.ShouldBe(show.Seasons.Single().Episodes.Single().PlexApiRatingKey);
            var log = logs[file.Id];
            (log.DownloadTaskTvShowId, log.DownloadTaskTvShowSeasonId, log.DownloadTaskTvShowEpisodeId).ShouldBe(
                (root.Id, season.Id, episode.Id)
            );
            var snapshot = snapshots.Single(x => x.Id == show.PlexServerId).Downloads.Single(x => x.Id == root.Id);
            (snapshot.Id, snapshot.Status, snapshot.MediaId).ShouldBe((root.Id, expectedStatus, (int?)show.Id));
            snapshot.Children.Single().Children.Single().Children.Single().Id.ShouldBe(file.Id);
        }
    }

    [Test]
    public async Task ShouldGenerateDownloadTasksForMultipleTvShows_WhenEpisodesFromDifferentShowsRequested()
    {
        // Arrange
        await SetupDatabase(67890, config =>
        {
            config.TvShowCount = 3;
            config.TvShowSeasonCount = 2;
            config.TvShowEpisodeCount = 2;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        plexTvShows.Count.ShouldBe(3);

        // Select episodes from all 3 TV shows
        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        plexEpisodes.Count.ShouldBe(12); // 3 shows × 2 seasons × 2 episodes each

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);
        downloadTaskTvShows.Count.ShouldBe(3); // One for each TV show

        var downloadTaskSeasons = downloadTaskTvShows.SelectMany(x => x.Children).ToList();
        downloadTaskSeasons.Count.ShouldBe(6); // 3 shows × 2 seasons each

        var downloadTaskEpisodes = downloadTaskSeasons.SelectMany(x => x.Children).ToList();
        downloadTaskEpisodes.Count.ShouldBe(12); // 3 shows × 2 seasons × 2 episodes each

        var downloadTaskEpisodeFiles = downloadTaskEpisodes.SelectMany(x => x.Children).ToList();
        downloadTaskEpisodeFiles.Count.ShouldBe(12); // One file per episode

        // Verify each TV show has correct structure
        foreach (var tvShow in downloadTaskTvShows)
        {
            tvShow.Children.Count.ShouldBe(2); // 2 seasons per show
            foreach (var season in tvShow.Children)
            {
                season.Children.Count.ShouldBe(2); // 2 episodes per season
            }
        }
    }

    [Test]
    public async Task ShouldIgnoreNonEpisodeMediaTypes_WhenMixedMediaTypesProvided()
    {
        // Arrange
        await SetupDatabase(78901, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
            config.MovieCount = 2;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);
        var plexMovies = await IDbContext.PlexMovies.ToListAsync(CancellationToken);

        plexTvShows.Count.ShouldBe(1);
        plexMovies.Count.ShouldBe(2);

        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        plexEpisodes.Count.ShouldBe(2);

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = plexTvShows.Single().PlexServerId,
                PlexLibraryId = plexTvShows.Single().PlexLibraryId,
                Qualities = [],
            },
            new()
            {
                Type = PlexMediaType.Movie, // This should be ignored by the episode handler
                SelectionKind = null,
                MediaIds = plexMovies.Select(x => x.Id).ToList(),
                PlexServerId = plexMovies[0].PlexServerId,
                PlexLibraryId = plexMovies[0].PlexLibraryId,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);
        downloadTaskTvShows.Count.ShouldBe(1); // Only TV show download tasks should be created

        var downloadTaskEpisodes = downloadTaskTvShows.SelectMany(x => x.Children).SelectMany(x => x.Children).ToList();
        downloadTaskEpisodes.Count.ShouldBe(2); // Only episode download tasks should be created

        // Verify no movie download tasks were created
        var movieDownloadTasks = await IDbContext.DownloadTaskMovie.ToListAsync(CancellationToken);
        movieDownloadTasks.Count.ShouldBe(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldValidateOnlyLibraryIdsBeforeWriting_WhenLibraryOrItsServerIsUnavailable(bool disableServer)
    {
        // Arrange
        await SetupDatabase(89010, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
        });
        using var db = IDbContext;
        var episode = await db.PlexTvShowEpisodes.SingleAsync(CancellationToken);
        if (disableServer)
            await db
                .PlexServers.Where(x => x.Id == episode.PlexServerId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);
        var requestedId = disableServer ? episode.PlexLibraryId : int.MaxValue;
        var readCommands = new List<string>();
        var name = db.DatabaseName;
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(name, SqliteOpenMode.Memory);
        options
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .LogTo(readCommands.Add, [RelationalEventId.CommandExecuted]);
        SetupDependencies(builder =>
            builder
                .Register(c => new ReaparrDbContext(
                    options.Options,
                    c.Resolve<ILogger>(),
                    c.Resolve<IPathProvider>(),
                    c.Resolve<IAppRuntimeInfo>(),
                    name
                ))
                .As<IReaparrDbContext>()
                .SingleInstance()
        );
        var selection = new DownloadMediaDTO
        {
            Type = PlexMediaType.Episode,
            SelectionKind = null,
            MediaIds = [episode.Id],
            PlexServerId = episode.PlexServerId,
            PlexLibraryId = requestedId,
            Qualities = [],
        };

        // Act
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(
            new GenerateDownloadTaskTvShowEpisodesCommand([selection])
        );

        // Assert
        result.Errors.Single().Message.ShouldContain(requestedId.ToString());
        var sql = readCommands.Single(x => x.Contains("FROM \"PlexLibraries\"", StringComparison.Ordinal));
        var start = sql.IndexOf("SELECT ", StringComparison.Ordinal) + "SELECT ".Length;
        var projection = sql[start..sql.IndexOf("FROM \"PlexLibraries\"", start, StringComparison.Ordinal)].Trim();
        projection.ShouldEndWith(".\"Id\"");
        projection.ShouldNotContain(",");
        sql.ShouldNotContain("FolderPaths");
        (await db.DownloadTaskTvShow.CountAsync(CancellationToken)).ShouldBe(0);
        (await db.DownloadTaskTvShowEpisodeFile.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Test]
    public async Task ShouldSetCorrectDestinationFolderPathId_WhenCustomDestinationFolderProvided()
    {
        // Arrange
        await SetupDatabase(89012, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        plexEpisodes.Count.ShouldBe(2);

        var customDestinationFolderId = 12345;

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var request = new CreateDownloadTasksRequest(downloadMediaDtos, customDestinationFolderId);
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(request);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskEpisodeFiles = await IDbContext.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken);
        downloadTaskEpisodeFiles.Count.ShouldBe(2);

        foreach (var episodeFile in downloadTaskEpisodeFiles)
        {
            episodeFile.DestinationFolderPathId.ShouldBe(customDestinationFolderId);
            episodeFile.DirectoryMeta.DestinationSource.ShouldBe(DownloadDestinationSource.SavedFolder);
        }
    }

    [Test]
    public async Task ShouldSetCustomDestinationFolderPath_WhenRequestContainsCustomDestinationFolderPath()
    {
        // Arrange
        await SetupDatabase(89013, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 2;
        });

        var dbContext = IDbContext;

        var plexTvShows = await dbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        plexEpisodes.Count.ShouldBe(2);

        const string customPath = "/custom/destination/path";

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var request = new CreateDownloadTasksRequest(downloadMediaDtos, null, customPath);
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(request);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskEpisodeFiles = await dbContext.DownloadTaskTvShowEpisodeFile.ToListAsync(CancellationToken);
        downloadTaskEpisodeFiles.Count.ShouldBe(2);

        foreach (var episodeFile in downloadTaskEpisodeFiles)
        {
            episodeFile.DirectoryMeta.DestinationRootPath.ShouldBe(customPath);
            episodeFile.DirectoryMeta.DestinationSource.ShouldBe(DownloadDestinationSource.Custom);
        }
    }

    [Test]
    public async Task ShouldHaveFailedResult_WhenEmptyMediaIdsList()
    {
        // Arrange
        await SetupDatabase(90123);

        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = new List<int>(), // Empty list
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldCalculateDownloadTaskPropertiesCorrectly_WhenDownloadTasksGenerated()
    {
        // Arrange
        await SetupDatabase(91234, config =>
        {
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 3;
        });

        var plexTvShows = await IDbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
            .ToListAsync(CancellationToken);

        var plexEpisodes = plexTvShows.SelectMany(x => x.Seasons).SelectMany(x => x.Episodes).ToList();
        var downloadMediaDtos = new List<DownloadMediaDTO>
        {
            new()
            {
                Type = PlexMediaType.Episode,
                SelectionKind = null,
                MediaIds = plexEpisodes.Select(x => x.Id).ToList(),
                PlexServerId = 1,
                PlexLibraryId = 1,
                Qualities = [],
            },
        };

        // Act
        var command = new GenerateDownloadTaskTvShowEpisodesCommand(downloadMediaDtos);
        var result = await TestHandlerExecuteAsync<DownloadTaskCreationReport>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        var downloadTaskTvShows = await IDbContext.DownloadTaskTvShow.IncludeAll().ToListAsync(CancellationToken);

        foreach (var tvShow in downloadTaskTvShows)
        {
            tvShow.Calculate();

            // Verify calculated properties
            tvShow.DataReceived.ShouldBeGreaterThanOrEqualTo(0);
            tvShow.DataTotal.ShouldBeGreaterThan(0);
            tvShow.FileTransferSpeed.ShouldBeGreaterThanOrEqualTo(0);
            tvShow.Percentage.ShouldBeGreaterThanOrEqualTo(0);
            tvShow.Percentage.ShouldBeLessThanOrEqualTo(100);

            // Verify parent-child relationships
            foreach (var season in tvShow.Children)
            {
                season.ParentId.ShouldBe(tvShow.Id);
                foreach (var episode in season.Children)
                {
                    episode.ParentId.ShouldBe(season.Id);
                    foreach (var episodeFile in episode.Children)
                    {
                        episodeFile.ParentId.ShouldBe(episode.Id);
                    }
                }
            }
        }
    }
}
