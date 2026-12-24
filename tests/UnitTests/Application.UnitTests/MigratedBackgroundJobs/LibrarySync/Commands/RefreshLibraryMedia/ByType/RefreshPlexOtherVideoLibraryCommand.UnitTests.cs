namespace Reaparr.Application.UnitTests;

public class RefreshPlexOtherVideoLibraryCommandUnitTests : BaseCommandUnitTest<RefreshPlexOtherVideoLibraryCommand>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldTrackZeroChangeReport_WhenSyncSucceeds(bool force)
    {
        // Arrange
        await SetupDatabase(force ? 625625 : 625624, x => x.PlexMovieLibraryCount = 1);
        var dbContext = IDbContext;
        await dbContext.PlexLibraries.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.Type, PlexMediaType.OtherVideos),
            CancellationToken
        );
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var response = new InsertMediaMetaDataCommandResponse(library);
        var report = new CrudOtherVideosReport();
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<SyncPlexOtherVideosCommand>(c =>
                        c.LibraryMetadata == response && c.ForceMediaRefresh == force
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(report))
            .Verifiable(Times.Once());
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackLibraryMediaChanged(It.Is<CrudOtherVideosReport>(actual => actual == report)))
            .Returns(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<ScheduleOptimizeDatabaseJobCommand>(c => c.ChangedItemCount == 0), CancellationToken)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateItemAsync(library.Id, It.IsAny<LibraryProgressItem>()))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand(PlexMediaType.OtherVideos))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexLibrary>(
            new RefreshPlexOtherVideoLibraryCommand(response, force)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Id.ShouldBe(library.Id);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRollbackVideosWithoutPublishingChanges_WhenActorWriteFails(bool force)
    {
        // Arrange
        await SetupDatabase(625298, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        var db = IDbContext;
        var library = await db.PlexLibraries.SingleAsync(CancellationToken);
        var videos = await db
            .PlexOtherVideos.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.Title,
                x.UpdatedAt,
            })
            .ToListAsync(CancellationToken);
        var files = await db
            .PlexOtherVideoData.OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.PlexOtherVideoId,
                x.PlexApiPartId,
            })
            .ToListAsync(CancellationToken);
        videos.Count.ShouldBe(2);
        files.Select(x => x.PlexOtherVideoId).Order().ShouldBe(videos.Select(x => x.Id));
        var video = await db
            .PlexOtherVideos.Include(x => x.MediaDataList)
            .SingleAsync(x => x.Id == videos[0].Id, CancellationToken);
        var actor = new PlexActor { Key = "video-actor", Name = "New actor" };
        db.PlexActors.Add(actor);
        await db.SaveChangesAsync(CancellationToken);
        video.Id = 0;
        video.MediaDataList.Single().Id = 0;
        video.MediaDataList.Single().PlexOtherVideoId = 0;
        video.Title = "Replacement video";
        video.UpdatedAt = video.UpdatedAt?.AddDays(1) ?? DateTime.UnixEpoch;
        video.Actors.Add(actor);
        library.OtherVideos.Add(video);
        var metadata = new InsertMediaMetaDataCommandResponse(library) { PlexActors = new() { [actor.Key] = actor } };
        await ((DbContext)db).Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER FailVideoActor BEFORE INSERT ON PlexOtherVideoActors BEGIN SELECT RAISE(ABORT, 'video actor failed'); END;",
            CancellationToken
        );
        var handler = Mock.Create<SyncPlexOtherVideosCommandHandler>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<SyncPlexOtherVideosCommand>(c =>
                        c.LibraryMetadata == metadata && c.ForceMediaRefresh == force
                    ),
                    CancellationToken
                )
            )
            .Returns(
                (ICommand<Result<CrudOtherVideosReport>> request, CancellationToken ct) =>
                {
                    var sync = (SyncPlexOtherVideosCommand)request;
                    return new ValidationPipeline<SyncPlexOtherVideosCommand, Result<CrudOtherVideosReport>>([
                        new SyncPlexOtherVideosCommandValidator(),
                    ]).ExecuteAsync(sync, () => handler.ExecuteAsync(sync, ct), ct);
                }
            )
            .Verifiable(Times.Once());
        Result? progressError = null;
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateErrorAsync(library.Id, It.IsAny<Result>()))
            .Callback<int, Result>((_, error) => progressError = error)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexLibrary>(
            new RefreshPlexOtherVideoLibraryCommand(metadata, force)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].ShouldBeOfType<ExceptionalError>().Exception.Message.ShouldContain("video actor failed");
        progressError.ShouldNotBeNull();
        progressError.Errors.Single().ShouldBeSameAs(result.Errors[0]);
        var persisted = IDbContext;
        (
            await persisted
                .PlexOtherVideos.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.Title,
                    x.UpdatedAt,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(videos);
        (
            await persisted
                .PlexOtherVideoData.OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.PlexOtherVideoId,
                    x.PlexApiPartId,
                })
                .ToListAsync(CancellationToken)
        ).ShouldBe(files);
        (
            await persisted.PlexOtherVideoActors.Where(x => x.PlexActorId == actor.Id).ToListAsync(CancellationToken)
        ).ShouldBeEmpty();
        var metrics = await persisted.PlexLibraries.SingleAsync(CancellationToken);
        (metrics.OtherVideoCount, metrics.MediaSize).ShouldBe((library.OtherVideoCount, library.MediaSize));
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPublishStructuredErrorAndSkipOptimization_WhenSyncFails()
    {
        // Arrange
        await SetupDatabase(625623, x =>
        {
            x.PlexServerCount = 1;
            x.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        await dbContext.PlexLibraries.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.Type, PlexMediaType.OtherVideos),
            CancellationToken
        );
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var response = new InsertMediaMetaDataCommandResponse(library);
        var failure = Result.Fail("catalog retrieval incomplete");

        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateErrorAsync(library.Id, It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<SyncPlexOtherVideosCommand>(c => c.LibraryMetadata == response && !c.ForceMediaRefresh),
                    CancellationToken
                )
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexLibrary>(new RefreshPlexOtherVideoLibraryCommand(response));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors.ShouldBe(failure.Errors);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ScheduleOptimizeDatabaseJobCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueMediaOverviewRebuildCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(x => x.UpdateItemAsync(It.IsAny<int>(), It.IsAny<LibraryProgressItem>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }
}
