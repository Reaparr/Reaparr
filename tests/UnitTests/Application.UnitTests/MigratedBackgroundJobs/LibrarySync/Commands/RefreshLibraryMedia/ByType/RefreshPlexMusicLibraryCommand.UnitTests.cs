using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.Application.UnitTests;

public class RefreshPlexMusicLibraryCommandUnitTests : BaseCommandUnitTest<RefreshPlexMusicLibraryCommand>
{
    [Test]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    public async Task ShouldRejectOrphansBeforeChangingHierarchyOrSyncing_WhenDescendantParentIsMissing(
        PlexMediaType mediaType
    )
    {
        // Arrange
        var seed = new Seed(625630);
        var library = FakeData.GetPlexLibrary(seed, PlexMediaType.MusicArtist).Generate();
        library.Id = 17;
        library.Music.Clear();
        library.Albums.Clear();
        library.Tracks.Clear();
        var artist = FakeData.GetPlexMusicArtists(seed, x => x.MusicAlbumCount = 0).Generate();
        artist.PlexApiRatingKey = 100;
        var album = FakeData.GetPlexMusicAlbums(seed, x => x.MusicTrackCount = 0).Generate();
        album.PlexApiRatingKey = 101;
        album.ParentKey = mediaType == PlexMediaType.MusicAlbum ? 999 : artist.PlexApiRatingKey;
        album.PlexArtist = artist;
        var track = FakeData.GetPlexMusicTracks(seed).Generate();
        track.ParentKey = mediaType == PlexMediaType.MusicTrack ? 999 : album.PlexApiRatingKey;
        track.PlexAlbum = album;
        artist.Albums.Add(album);
        album.Tracks.Add(track);
        library.Music.Add(artist);
        library.Albums.Add(album);
        library.Tracks.Add(track);
        var artistState = (artist.ChildCount, artist.Duration, artist.MediaSize);
        var albumState = (album.ChildCount, album.Duration, album.MediaSize);
        var response = new InsertMediaMetaDataCommandResponse(library);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { library.Id })
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                        c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicAlbum
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new LibraryMetadata(library)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InsertMediaMetaDataCommand>(c =>
                        c.LibraryMetadata.Library == library && c.LibraryMetadata.Countries.Count == 0
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new InsertMediaMetaDataCommandResponse(library)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                        c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicTrack
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new LibraryMetadata(library)))
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateErrorAsync(library.Id, It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexLibrary>(new RefreshPlexMusicLibraryCommand(response));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        library.Music.ShouldBe([artist]);
        library.Albums.ShouldBe([album]);
        library.Tracks.ShouldBe([track]);
        artist.Albums.ShouldBe([album]);
        album.Tracks.ShouldBe([track]);
        album.PlexArtist.ShouldBeSameAs(artist);
        track.PlexAlbum.ShouldBeSameAs(album);
        (artist.ChildCount, artist.Duration, artist.MediaSize).ShouldBe(artistState);
        (album.ChildCount, album.Duration, album.MediaSize).ShouldBe(albumState);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<SyncPlexMusicCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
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
            p => p.SetProperty(x => x.Type, PlexMediaType.MusicArtist),
            CancellationToken
        );
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var response = new InsertMediaMetaDataCommandResponse(library);
        var failure = Result.Fail("catalog retrieval incomplete");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { library.Id })
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                        c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicAlbum
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new LibraryMetadata(library)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InsertMediaMetaDataCommand>(c =>
                        c.LibraryMetadata.Library == library && c.LibraryMetadata.Countries.Count == 0
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new InsertMediaMetaDataCommandResponse(library)))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                        c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicTrack
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new LibraryMetadata(library)))
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateErrorAsync(library.Id, It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1)))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<SyncPlexMusicCommand>(c => c.LibraryMetadata == response && !c.ForceMediaRefresh),
                    CancellationToken
                )
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexLibrary>(new RefreshPlexMusicLibraryCommand(response));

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
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(x => x.UpdateItemAsync(It.IsAny<int>(), It.IsAny<LibraryProgressItem>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }

    [Test]
    public async Task ShouldPreserveCancellationWithoutPublishingError_WhenAlbumMetadataInsertionIsCancelled()
    {
        await SetupDatabase(625625, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        await dbContext.PlexLibraries.ExecuteUpdateAsync(
            update => update.SetProperty(entity => entity.Type, PlexMediaType.MusicArtist),
            CancellationToken
        );
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var cancellation = ResultExtensions.TaskIsCancelled("album metadata");
        Mock.Mock<ICommandExecutor>()
            .Setup(executor =>
                executor.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(command =>
                        command.PlexLibrary == library && command.MediaType == PlexMediaType.MusicAlbum
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new LibraryMetadata(library)));
        Mock.Mock<ICommandExecutor>()
            .Setup(executor => executor.Send(It.IsAny<InsertMediaMetaDataCommand>(), CancellationToken))
            .ReturnsAsync(cancellation);

        var result = await TestHandlerExecuteAsync<PlexLibrary>(
            new RefreshPlexMusicLibraryCommand(new InsertMediaMetaDataCommandResponse(library))
        );

        result.IsCancelled.ShouldBeTrue();
        result.Errors.ShouldBe(cancellation.Errors);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(store => store.UpdateErrorAsync(It.IsAny<int>(), It.IsAny<Result>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                executor => executor.Send(It.IsAny<SyncPlexMusicCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(PlexMediaType.MusicAlbum, false)]
    [Arguments(PlexMediaType.MusicTrack, false)]
    [Arguments(PlexMediaType.MusicAlbum, true)]
    [Arguments(PlexMediaType.MusicTrack, true)]
    public async Task ShouldSkipReconciliationAndPreserveCancellation_WhenDescendantRetrievalFailsWithEmptyRoots(
        PlexMediaType mediaType,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(625624, x =>
        {
            x.PlexServerCount = 1;
            x.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        await dbContext.PlexLibraries.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.Type, PlexMediaType.MusicArtist),
            CancellationToken
        );
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        library.Music.ShouldBeEmpty();
        var response = new InsertMediaMetaDataCommandResponse(library);
        var failure = cancelled
            ? ResultExtensions.TaskIsCancelled("descendants")
            : Result.Fail("incomplete descendants");
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { library.Id })
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        if (mediaType == PlexMediaType.MusicTrack)
        {
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                            c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicAlbum
                        ),
                        CancellationToken
                    )
                )
                .ReturnsAsync(Result.Ok(new LibraryMetadata(library)))
                .Verifiable(Times.Once());
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<InsertMediaMetaDataCommand>(c =>
                            c.LibraryMetadata.Library == library && c.LibraryMetadata.Countries.Count == 0
                        ),
                        CancellationToken
                    )
                )
                .ReturnsAsync(Result.Ok(new InsertMediaMetaDataCommandResponse(library)))
                .Verifiable(Times.Once());
        }
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c => c.PlexLibrary == library && c.MediaType == mediaType),
                    CancellationToken
                )
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.UpdateErrorAsync(library.Id, It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1)))
            .Returns(Task.CompletedTask)
            .Verifiable(cancelled ? Times.Never() : Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PlexLibrary>(new RefreshPlexMusicLibraryCommand(response));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.Count.ShouldBe(1);
        result.Errors.ShouldBe(failure.Errors);
        if (mediaType == PlexMediaType.MusicAlbum)
            Mock.Mock<ICommandExecutor>()
                .Verify(
                    x =>
                        x.Send(
                            It.Is<GetLibraryMediaFromPlexApiCommand>(c => c.MediaType == PlexMediaType.MusicTrack),
                            It.IsAny<CancellationToken>()
                        ),
                    Times.Never()
                );
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<SyncPlexMusicCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ScheduleOptimizeDatabaseJobCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(x => x.UpdateItemAsync(It.IsAny<int>(), It.IsAny<LibraryProgressItem>()), Times.Never());
        if (cancelled)
            Mock.Mock<ILibrarySyncProgressStore>()
                .Verify(x => x.UpdateErrorAsync(It.IsAny<int>(), It.IsAny<Result>()), Times.Never());
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldBuildHierarchyWithoutDroppingTypedDescendants_WhenRefreshingMusic()
    {
        // Arrange
        await SetupDatabase(625625, x =>
        {
            x.PlexServerCount = 1;
            x.PlexMovieLibraryCount = 1;
        });
        var dbContext = IDbContext;
        await dbContext.PlexLibraries.ExecuteUpdateAsync(
            p => p.SetProperty(x => x.Type, PlexMediaType.MusicArtist),
            CancellationToken
        );
        var library = await dbContext.PlexLibraries.SingleAsync(CancellationToken);
        var seed = new Seed(625625);
        var artist = FakeData.GetPlexMusicArtists(seed, x => x.MusicAlbumCount = 0).Generate();
        library.Music.Add(artist);
        var albums = FakeData.GetPlexMusicAlbums(seed, x => x.MusicTrackCount = 0).Generate(2);
        foreach (var album in albums)
        {
            album.PlexArtist = null!;
            album.ParentKey = artist.PlexApiRatingKey;
            library.Albums.Add(album);
        }
        var track = FakeData.GetPlexMusicTracks(seed).Generate();
        track.PlexAlbum = null!;
        track.ParentKey = albums[0].PlexApiRatingKey;
        library.Tracks.Add(track);
        var albumCountry = new PlexCountry { Name = "Album Country", Key = "album-country" };
        var insertedAlbumCountry = new PlexCountry
        {
            Id = 501,
            Name = albumCountry.Name,
            Key = albumCountry.Key,
        };
        var albumMetadata = new LibraryMetadata(library) { Countries = [albumCountry] };
        var response = new InsertMediaMetaDataCommandResponse(library);
        InsertMediaMetaDataCommandResponse? captured = null;
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InvalidateLibraryComparisonJobsCommand>(c =>
                        c.PlexLibraryIds.SequenceEqual(new[] { library.Id })
                    ),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Never());

        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                        c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicAlbum
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(albumMetadata))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<InsertMediaMetaDataCommand>(c =>
                        c.LibraryMetadata.Library == library
                        && c.LibraryMetadata.Countries.Count == 1
                        && c.LibraryMetadata.Countries.Single().Key == albumCountry.Key
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new InsertMediaMetaDataCommandResponse(library)
                    {
                        PlexCountries = new Dictionary<string, PlexCountry>
                        {
                            [albumCountry.Key] = insertedAlbumCountry,
                        },
                    }
                )
            )
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetLibraryMediaFromPlexApiCommand>(c =>
                        c.PlexLibrary == library && c.MediaType == PlexMediaType.MusicTrack
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new LibraryMetadata(library)))
            .Verifiable(Times.Once());
        var report = new CrudMusicReport();
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackLibraryMediaChanged(It.Is<CrudMusicReport>(actual => actual == report)))
            .Returns(true)
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<SyncPlexMusicCommand>(c => c.LibraryMetadata == response && !c.ForceMediaRefresh),
                    CancellationToken
                )
            )
            .Callback<ICommand<Result<CrudMusicReport>>, CancellationToken>(
                (command, _) =>
                {
                    captured = ((SyncPlexMusicCommand)command).LibraryMetadata;
                    var incoming = captured.PlexLibrary;
                    incoming.Music.ShouldBe([artist]);
                    incoming.Albums.ShouldBe(albums);
                    incoming.Tracks.ShouldBe([track]);
                    incoming.Music.Add(artist);
                    incoming.Albums.AddRange(albums);
                    incoming.Tracks.Add(track);
                }
            )
            .ReturnsAsync(Result.Ok(report))
            .Verifiable(Times.Once());
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<ScheduleOptimizeDatabaseJobCommand>(c => c.ChangedItemCount == 0), CancellationToken)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.SetupCommand(() => new QueueMediaOverviewRebuildCommand(PlexMediaType.MusicArtist))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p =>
                        p.MediaType == PlexMediaType.MusicArtist
                        && p.Received == 1
                        && p.Total == 1
                        && p.TimeRemaining == TimeSpan.Zero
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p =>
                        p.MediaType == PlexMediaType.MusicAlbum
                        && p.Received == 2
                        && p.Total == 2
                        && p.TimeRemaining == TimeSpan.Zero
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateItemAsync(
                    library.Id,
                    It.Is<LibraryProgressItem>(p =>
                        p.MediaType == PlexMediaType.MusicTrack
                        && p.Received == 1
                        && p.Total == 1
                        && p.TimeRemaining == TimeSpan.Zero
                    )
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        using var capture = TestCorrelator.CreateContext();
        var result = await TestHandlerExecuteAsync<PlexLibrary>(new RefreshPlexMusicLibraryCommand(response));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (result.Value.Id, result.Value.Type).ShouldBe((library.Id, PlexMediaType.MusicArtist));
        captured.ShouldBeSameAs(response);
        captured.ShouldNotBeNull();
        response.PlexCountries.ContainsKey(albumCountry.Key).ShouldBeTrue();
        response.PlexCountries[albumCountry.Key].ShouldBeSameAs(insertedAlbumCountry);
        var synchronized = TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Single(e =>
                e.Properties.TryGetValue("EventName", out var name)
                && name is ScalarValue { Value: "LibrarySynchronized" }
            );
        synchronized.Properties["Received"].ShouldBeOfType<ScalarValue>().Value.ShouldBe(4);
        artist.Albums.ShouldBe(albums);
        albums[0].Tracks.ShouldBe([track]);
        albums.ShouldAllBe(x => x.PlexArtist == artist);
        track.PlexAlbum.ShouldBeSameAs(albums[0]);
        albums[1].Tracks.ShouldBeEmpty();
        (albums[0].ChildCount, albums[0].Duration, albums[0].MediaSize).ShouldBe((1, track.Duration, track.MediaSize));
        (artist.ChildCount, artist.Duration, artist.MediaSize).ShouldBe((2, track.Duration, track.MediaSize));
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(x => x.UpdateErrorAsync(It.IsAny<int>(), It.IsAny<Result>()), Times.Never());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
    }
}
