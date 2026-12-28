namespace Reaparr.Application.UnitTests;

public class ClearCompletedDownloadTasksByDownloadTaskIdEndpointUnitTests
    : BaseEndpointUnitTest<ClearCompletedDownloadTasksByDownloadTaskIdEndpoint, List<Guid>, ResultDTO<CountResponseDTO>>
{
    [Test]
    public async Task ShouldRemoveOnlySpecifiedCompletedDownloadTasks_WhenCalledWithGuidList()
    {
        // Arrange
        await SetupDatabase(213132, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 10;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);

        downloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        await dbContext.SaveChangesAsync(CancellationToken);
        var selectedTasks = downloadTasks.Take(5).ToList();
        var retainedTasks = downloadTasks.Skip(5).ToList();
        var expectedSelectedIds = selectedTasks.Select(x => x.Id).Order().ToArray();
        var expectedSelectedKeys = selectedTasks.Select(x => x.ToKey()).OrderBy(x => x.Id).ToArray();
        var expectedRetainedIds = retainedTasks.Select(x => x.Id).Order().ToArray();
        var expectedRetainedFileIds = retainedTasks.SelectMany(x => x.Children).Select(x => x.Id).Order().ToArray();

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(k => k.Id).SequenceEqual(expectedSelectedKeys)
                    ),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(parents => parents.Count == 0),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.IsAny<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(), It.IsAny<CancellationToken>())
            )
            .Returns(
                (ClearCompletedDownloadTasksByDownloadTaskKeyCommand command, CancellationToken ct) =>
                    new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
                        dbContext,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CompletedDownloadsCleared(
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.Order().SequenceEqual(expectedSelectedIds)),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(downloadTaskKey => downloadTaskKey.Id).SequenceEqual(expectedSelectedKeys)
                    ),
                    It.Is<Result<int>>(r => r.IsSuccess && r.Value == 5)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(selectedTasks.Select(x => x.Id).ToList());
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull().Count.ShouldBe(5);
        (await dbContext.DownloadTaskMovie.Select(x => x.Id).Order().ToArrayAsync(CancellationToken)).ShouldBe(
            expectedRetainedIds
        );
        (await dbContext.DownloadTaskMovieFile.Select(x => x.Id).Order().ToArrayAsync(CancellationToken)).ShouldBe(
            expectedRetainedFileIds
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.IsAny<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldNotRemoveDownloadTasks_WhenTasksAreNotCompleted()
    {
        // Arrange
        await SetupDatabase(88341, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieDownloadTasksCount = 5;
        });

        var dbContext = IDbContext;
        var downloadTasks = await dbContext
            .DownloadTaskMovie.AsTracking()
            .Include(x => x.Children)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);

        downloadTasks.SetDownloadStatus(DownloadStatus.Downloading);
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedIds = downloadTasks.Select(x => x.Id).Order().ToArray();
        var expectedKeys = downloadTasks.Select(x => x.ToKey()).OrderBy(x => x.Id).ToArray();
        var expectedFileIds = downloadTasks.SelectMany(x => x.Children).Select(x => x.Id).Order().ToArray();

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.IsAny<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(), It.IsAny<CancellationToken>())
            )
            .Returns(
                (ClearCompletedDownloadTasksByDownloadTaskKeyCommand command, CancellationToken ct) =>
                    new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
                        dbContext,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            )
            .Verifiable(Times.Once());

        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CompletedDownloadsCleared(
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.Order().SequenceEqual(expectedIds)),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(downloadTaskKey => downloadTaskKey.Id).SequenceEqual(expectedKeys)
                    ),
                    It.Is<Result<int>>(r => r.IsSuccess && r.Value == 0)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(downloadTasks.Select(x => x.Id).ToList());
        var result = endpointResult.Response;

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldNotBeNull().Count.ShouldBe(0);
        (await dbContext.DownloadTaskMovie.Select(x => x.Id).Order().ToArrayAsync(CancellationToken)).ShouldBe(
            expectedIds
        );
        (await dbContext.DownloadTaskMovieFile.Select(x => x.Id).Order().ToArrayAsync(CancellationToken)).ShouldBe(
            expectedFileIds
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.IsAny<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<DeleteDownloadTasksByKeyCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldRemoveOrphanedTvShowParents_WhenLastCompletedEpisodeFileIsClearedById()
    {
        // Arrange
        await SetupDatabase(66812, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowDownloadTasksCount = 1;
            config.TvShowSeasonDownloadTasksCount = 1;
            config.TvShowEpisodeDownloadTasksCount = 2;
        });

        var dbContext = IDbContext;
        var tvShowDownloadTasks = await dbContext
            .DownloadTaskTvShow.AsTracking()
            .Include(x => x.Children)
                .ThenInclude(x => x.Children)
                    .ThenInclude(x => x.Children)
            .ToListAsync(CancellationToken);

        tvShowDownloadTasks.SetDownloadStatus(DownloadStatus.Completed);
        var show = tvShowDownloadTasks.Single();
        var season = show.Children.Single();
        season.Children.Count.ShouldBe(2);
        var orphan = season.Children.Last();
        dbContext.DownloadTaskTvShowEpisodeFile.Remove(orphan.Children.Single());
        await dbContext.SaveChangesAsync(CancellationToken);

        var file = await dbContext.DownloadTaskTvShowEpisodeFile.AsNoTracking().SingleAsync(CancellationToken);
        file.ParentId.ShouldBe(season.Children.Single(x => x.Id != orphan.Id).Id);
        file.DownloadStatus.ShouldBe(DownloadStatus.Completed);
        var fileKey = file.ToKey();
        var expectedDeleted = season
            .Children.Select(x => x.ToKey())
            .Append(season.ToKey())
            .Append(show.ToKey())
            .Append(fileKey)
            .OrderBy(x => x.Id)
            .ToArray();
        var requested = new List<Guid> { file.Id, Guid.Parse("223ac83e-2b72-4953-9e44-941fd79f4378"), file.Id };

        Mock.Mock<IDownloadTaskUpdateDispatcher>()
            .Setup(x =>
                x.OnTasksDeletedAsync(
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys =>
                        keys.OrderBy(k => k.Id).SequenceEqual(expectedDeleted)
                    ),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(parents => parents.Count == 0),
                    CancellationToken
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.IsAny<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(), It.IsAny<CancellationToken>())
            )
            .Returns(
                (ClearCompletedDownloadTasksByDownloadTaskKeyCommand command, CancellationToken ct) =>
                    new ClearCompletedDownloadTasksByDownloadTaskKeyCommandHandler(
                        dbContext,
                        Mock.Mock<IDownloadTaskUpdateDispatcher>().Object
                    ).ExecuteAsync(command, ct)
            );
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CompletedDownloadsCleared(
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(requested)),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.SequenceEqual(new[] { fileKey })),
                    It.Is<Result<int>>(r => r.IsSuccess && r.Value == 1)
                )
            )
            .Verifiable(Times.Once());

        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.CompletedDownloadsCleared(
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(requested)),
                    It.Is<IReadOnlyCollection<DownloadTaskKey>>(keys => keys.Count == 0),
                    It.Is<Result<int>>(r => r.IsSuccess && r.Errors.Count == 0 && r.Value == 0)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(requested.ToList());
        var replay = await TestEndpointHandleAsync(requested.ToList());

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        var result = endpointResult.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().Count.ShouldBe(1);
        var repeated = replay.Response.ShouldNotBeNull();
        (repeated.IsSuccess, repeated.Errors.Count, repeated.Value.ShouldNotBeNull().Count).ShouldBe((true, 0, 0));
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(), CancellationToken),
                Times.Once()
            );
        (await dbContext.DownloadTaskTvShow.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShowSeason.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShowEpisode.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await dbContext.DownloadTaskTvShowEpisodeFile.AnyAsync(CancellationToken)).ShouldBeFalse();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().Verify();
        Mock.Mock<IDownloadTaskUpdateDispatcher>().VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<ClearCompletedDownloadTasksByDownloadTaskKeyCommand>(c =>
                            c.DownloadTaskKeys.SequenceEqual(new[] { fileKey })
                        ),
                        CancellationToken
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }
}
