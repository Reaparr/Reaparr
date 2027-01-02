using Reaparr.Application.Contracts;
using Reaparr.PlexApi.Contracts;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.PlexApi.UnitTests;

public class GetLibraryMediaFromPlexApiCommandHandlerUnitTests : BaseCommandUnitTest<GetLibraryMediaFromPlexApiCommand>
{
    [Test]
    public async Task ShouldRejectMissingLibraryBeforeRetrieval()
    {
        // Arrange
        var command = new GetLibraryMediaFromPlexApiCommand(null!);

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Has400BadRequestError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
        Mock.Mock<IPlexApiClientFactory>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReportCancellationWithoutContactingPlex_WhenAlreadyCancelled()
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.Movie);
        var handler = Mock.Create<GetLibraryMediaFromPlexApiCommandHandler>();
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        Result? published = null;
        progress
            .Setup(x => x.StartAsync(library.Id, library.Type, null))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        progress
            .Setup(x => x.UpdateErrorAsync(library.Id, It.IsAny<Result>()))
            .Callback<int, Result>((_, error) => published = error)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await handler.ExecuteAsync(
            new GetLibraryMediaFromPlexApiCommand(library),
            new CancellationToken(canceled: true)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        published.ShouldNotBeNull().Errors.Single().ShouldBeSameAs(result.Errors[0]);
        library.Movies.ShouldBeEmpty();
        progress.Verify();
        progress.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<IPlexApiClientFactory>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldPublishOriginalErrorWithoutFetchingMedia_WhenSectionRetrievalFails()
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.Movie);
        using var capture = TestCorrelator.CreateContext();
        var error = new Error("Section request failed");
        Mock.SetupCommand(() => It.Is<GetLibrarySectionsCommand>(x => x.PlexServerId == library.PlexServerId))
            .ReturnsAsync(Result.Fail<List<PlexLibrary>>(error).LogError())
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.StartAsync(library.Id, library.Type))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateErrorAsync(
                    library.Id,
                    It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1 && r.Errors[0] == error)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(library));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldBe([error]);
        TestCorrelator
            .GetLogEventsFromContextId(capture.Id)
            .Where(entry => entry.RenderMessage().Contains(error.Message))
            .ShouldHaveSingleItem();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetAllMediaByTypeFromPlexApiCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReportNotFoundWithoutFetchingMedia_WhenSectionDisappears()
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.Movie);
        Mock.SetupCommand(() => It.Is<GetLibrarySectionsCommand>(x => x.PlexServerId == library.PlexServerId))
            .ReturnsAsync(Result.Ok(new List<PlexLibrary>()))
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.StartAsync(library.Id, library.Type))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateErrorAsync(library.Id, It.Is<Result>(r => r.Has404NotFoundError() && r.Errors.Count == 1))
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(library));

        // Assert
        result.Has404NotFoundError().ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetAllMediaByTypeFromPlexApiCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldPublishFailureWithoutReturningPartialMetadata_WhenMediaRetrievalFails()
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.Movie);
        var error = new Error("Media request failed");
        Mock.SetupCommand(() => It.Is<GetLibrarySectionsCommand>(x => x.PlexServerId == library.PlexServerId))
            .ReturnsAsync(Result.Ok(new List<PlexLibrary> { library }))
            .Verifiable(Times.Once());

        SetupProgressTotalsCommand(library);

        Mock.SetupCommand(() =>
                It.Is<GetAllMediaByTypeFromPlexApiCommand>(x =>
                    x.PlexLibrary.Id == library.Id && x.MediaType == PlexMediaType.Movie
                )
            )
            .ReturnsAsync(Result.Fail<List<LibraryMediaItemDTO>>(error))
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateErrorAsync(
                    library.Id,
                    It.Is<Result>(r => r.IsFailed && r.Errors.Count == 1 && r.Errors[0] == error)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(library));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldBe([error]);
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetDetailMetadataByRatingKeysCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldInitializeProgressBeforeReportingCancellation_WhenPreflightDoesNotComplete(
        bool duringTotals
    )
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.Movie);
        var cancelled = ResultExtensions.TaskIsCancelled("library preflight");
        var executor = Mock.Mock<ICommandExecutor>();
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        var sections = executor.Setup(x =>
            x.Send(
                new GetLibrarySectionsCommand(library.PlexServerId) { PlexLibraryId = library.Id },
                CancellationToken
            )
        );
        if (duringTotals)
        {
            sections.ReturnsAsync(Result.Ok(new List<PlexLibrary> { library })).Verifiable(Times.Once());
            executor
                .Setup(x => x.Send(new GetLibraryMediaTotalsCommand(library), CancellationToken))
                .ReturnsAsync(cancelled.ToResult<IReadOnlyDictionary<PlexMediaType, int>>())
                .Verifiable(Times.Once());
        }
        else
            sections.ReturnsAsync(cancelled.ToResult<List<PlexLibrary>>()).Verifiable(Times.Once());

        var updates = new List<string>();
        progress
            .Setup(x => x.StartAsync(library.Id, library.Type, null))
            .Callback(() => updates.Add("start"))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        progress
            .Setup(x =>
                x.UpdateErrorAsync(
                    library.Id,
                    It.Is<Result>(r => r.Errors.Count == 1 && r.Errors[0] == cancelled.Errors[0])
                )
            )
            .Callback(() => updates.Add("error"))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(library));

        // Assert
        result.IsCancelled.ShouldBeTrue();
        result.Errors.ShouldBe(cancelled.Errors);
        library.Movies.ShouldBeEmpty();
        updates.ShouldBe(["start", "error"]);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        progress.Verify();
        progress.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRetrieveSelectedSectionWithUnknownTotals_WhenOnlyPreflightFails()
    {
        // Arrange
        var original = CreateLibrary(PlexMediaType.Movie);
        var unrelated = CreateLibrary(PlexMediaType.Movie);
        unrelated.Key = "18";
        var selected = CreateLibrary(PlexMediaType.Movie);
        selected.Id = 0;
        selected.PlexServerId = 0;
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    new GetLibrarySectionsCommand(original.PlexServerId) { PlexLibraryId = original.Id },
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new List<PlexLibrary> { unrelated, selected }))
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new GetLibraryMediaTotalsCommand(selected), CancellationToken))
            .ReturnsAsync(Result.Fail<IReadOnlyDictionary<PlexMediaType, int>>("Totals unavailable"))
            .Verifiable(Times.Once());
        var movie = FakeData.GetLibraryMediaItemDTO(new Seed(9121), mediaType: PlexMediaType.Movie).Generate();
        executor
            .Setup(x =>
                x.Send(new GetAllMediaByTypeFromPlexApiCommand(selected, PlexMediaType.Movie), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(new List<LibraryMediaItemDTO> { movie }))
            .Verifiable(Times.Once());
        var progress = Mock.Mock<ILibrarySyncProgressStore>();
        progress
            .Setup(x =>
                x.StartAsync(
                    original.Id,
                    original.Type,
                    It.Is<IReadOnlyDictionary<PlexMediaType, int>>(t => t.Count == 0)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(original));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Library.ShouldBeSameAs(selected);
        selected.Movies.Single().PlexApiRatingKey.ShouldBe(movie.RatingKey);
        (selected.Id, selected.PlexServerId).ShouldBe((original.Id, original.PlexServerId));
        unrelated.Movies.ShouldBeEmpty();
        original.Movies.ShouldBeEmpty();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        progress.Verify();
        progress.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotPublishDescendants_WhenCancellationArrivesWithSuccessfulInventory()
    {
        // Arrange
        var item = FakeData.GetLibraryMediaItemDTO(new Seed(9122)).Generate() with
        {
            Type = PlexMediaType.MusicTrack,
            RatingKey = 202,
            ParentRatingKey = "101",
        };
        var library = CreateDescendantLibrary(PlexMediaType.MusicTrack, item);
        var existing = library.Tracks.Single();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var token = cancellation.Token;
        var handler = Mock.Create<GetLibraryMediaFromPlexApiCommandHandler>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.MusicTrack), token))
            .Callback(cancellation.Cancel)
            .ReturnsAsync(Result.Ok(new List<LibraryMediaItemDTO> { item }))
            .Verifiable(Times.Once());

        // Act
        var result = await handler.ExecuteAsync(
            new GetLibraryMediaFromPlexApiCommand(library, PlexMediaType.MusicTrack),
            token
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        library.Tracks.Single().ShouldBeSameAs(existing);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldReturnNaturallySortedRootsWithoutFetchingDescendants_WhenLibraryIsSupported(
        PlexMediaType type
    )
    {
        // Arrange
        var original = CreateLibrary(type);
        var section = CreateLibrary(type);
        section.Id = 0;
        section.PlexServerId = 0;
        var sources = FakeData
            .GetLibraryMediaItemDTO(new Seed(9101), mediaType: type)
            .RuleFor(x => x.Title, "Root")
            .RuleFor(x => x.Guid, string.Empty)
            .Generate(3);
        sources[0] = sources[0] with { Title = "Item 10", SortTitle = "Item 10", RatingKey = 110 };
        sources[1] = sources[1] with { Title = "Item 2", SortTitle = "Item 2", RatingKey = 102 };
        sources[2] = sources[2] with { Title = "Item 1", SortTitle = "Item 1", RatingKey = 101 };
        var genres = sources.SelectMany(x => x.Genre).ToArray();
        var actors = sources.SelectMany(x => x.Role).ToArray();
        Mock.SetupCommand(() => new GetLibrarySectionsCommand(original.PlexServerId) { PlexLibraryId = original.Id })
            .ReturnsAsync(Result.Ok(new List<PlexLibrary> { section }))
            .Verifiable(Times.Once());

        SetupProgressTotalsCommand(original);

        Mock.SetupCommand(() =>
                It.Is<GetAllMediaByTypeFromPlexApiCommand>(x =>
                    x.PlexLibrary.Id == original.Id
                    && x.PlexLibrary.PlexServerId == original.PlexServerId
                    && x.MediaType == type
                )
            )
            .ReturnsAsync(Result.Ok(sources))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(original));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Library.Id.ShouldBe(original.Id);
        result.Value.Library.PlexServerId.ShouldBe(original.PlexServerId);
        if (type == PlexMediaType.MusicArtist)
        {
            result
                .Value.GenresAudio.Select(x => (x.Key, x.Name))
                .ShouldBe(genres.Select(x => (x.Key, x.Name)), ignoreOrder: true);
            result.Value.GenresVideo.ShouldBeEmpty();
        }
        else
        {
            result
                .Value.GenresVideo.Select(x => (x.Key, x.Name))
                .ShouldBe(genres.Select(x => (x.Key, x.Name)), ignoreOrder: true);
            result.Value.GenresAudio.ShouldBeEmpty();
        }
        result
            .Value.Actors.Select(x => (x.Key, x.Name))
            .ShouldBe(actors.Select(x => (x.Key, x.Name)), ignoreOrder: true);
        var library = result.Value.Library;
        var media = type switch
        {
            PlexMediaType.Movie => library.Movies.Select(x => (x.PlexApiRatingKey, x.Title, x.SortIndex)),
            PlexMediaType.TvShow => library.TvShows.Select(x => (x.PlexApiRatingKey, x.Title, x.SortIndex)),
            PlexMediaType.MusicArtist => library.Music.Select(x => (x.PlexApiRatingKey, x.Title, x.SortIndex)),
            _ => library.OtherVideos.Select(x => (x.PlexApiRatingKey, x.Title, x.SortIndex)),
        };
        media.ShouldBe([(101, "Item 1", 1), (102, "Item 2", 2), (110, "Item 10", 3)]);
        library.Albums.ShouldBeEmpty();
        library.Tracks.ShouldBeEmpty();
        library.PhotoMediaData.ShouldBeEmpty();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<GetAllMediaByTypeFromPlexApiCommand>(c => c.MediaType != type),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Never()
            );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetDetailMetadataByRatingKeysCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(x => x.UpdateErrorAsync(It.IsAny<int>(), It.IsAny<Result>()), Times.Never());
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldReturnEmptyRootsWithoutFetchingDescendants_WhenRootCollectionIsEmpty(PlexMediaType type)
    {
        // Arrange
        var library = CreateLibrary(type);
        Mock.SetupCommand(() => It.Is<GetLibrarySectionsCommand>(x => x.PlexServerId == library.PlexServerId))
            .ReturnsAsync(Result.Ok(new List<PlexLibrary> { library }))
            .Verifiable(Times.Once());

        SetupProgressTotalsCommand(library);

        Mock.SetupCommand(() =>
                It.Is<GetAllMediaByTypeFromPlexApiCommand>(x => x.PlexLibrary.Id == library.Id && x.MediaType == type)
            )
            .ReturnsAsync(Result.Ok(new List<LibraryMediaItemDTO>()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(library));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.Library.Type.ShouldBe(type);
        result.Value.Library.Movies.ShouldBeEmpty();
        result.Value.Library.TvShows.ShouldBeEmpty();
        result.Value.Library.Music.ShouldBeEmpty();
        result.Value.Library.Albums.ShouldBeEmpty();
        result.Value.Library.Tracks.ShouldBeEmpty();
        result.Value.Library.PhotoAlbums.ShouldBeEmpty();
        result.Value.Library.PhotoMediaData.ShouldBeEmpty();
        result.Value.Library.OtherVideos.ShouldBeEmpty();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetDetailMetadataByRatingKeysCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
        Mock.Mock<ILibrarySyncProgressStore>()
            .Verify(x => x.UpdateErrorAsync(It.IsAny<int>(), It.IsAny<Result>()), Times.Never());
    }

    private static LibraryMediaItemStreamDTO FlacStream() =>
        FakeData.GetLibraryMediaItemStreamDTO(new Seed(68910), StreamType.Audio).Generate() with
        {
            Id = 913,
            Codec = "flac",
            Format = "flac",
            BitDepth = 24,
            SamplingRate = 96000,
            BitrateMode = "vbr",
        };

    [Test]
    public async Task ShouldRepairOnlyMatchingIncompleteParts_InBoundedLibraryScopedBatches()
    {
        // Arrange
        await SetupDatabase(68911, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMusicLibraryCount = 1;
        });
        var library = IDbContext.PlexLibraries.Single();
        var template = FakeData
            .GetLibraryMediaItemDTO(new Seed(68912), mediaType: PlexMediaType.MusicTrack)
            .RuleFor(x => x.Title, "Inventory track")
            .Generate();
        var media = template.Media.Single() with { Id = 88, AudioCodec = "flac" };
        var part = media.Parts.Single() with { Id = 99 };
        var lyrics = FakeData.GetLibraryMediaItemStreamDTO(new Seed(68913), StreamType.Lyrics).Generate() with
        {
            Id = 914,
        };
        var audio = FlacStream();
        LibraryMediaItemDTO Track(int key, params LibraryMediaItemStreamDTO[] streams) =>
            template with
            {
                RatingKey = key,
                Title = $"Track {key}",
                ParentRatingKey = "77",
                Media = [media with { Parts = [part with { Stream = streams.ToList() }] }],
            };
        var inventory = Enumerable.Range(1, 101).Select(key => Track(key, lyrics)).ToList();
        inventory[0] = Track(1, lyrics, audio with { BitDepth = null });
        var selected = audio with { Selected = true, BitDepth = null };
        var alternate = audio with { Id = 915, Selected = false, BitDepth = 16, SamplingRate = 44100 };
        inventory[4] = Track(5, selected, alternate);
        inventory[5] = Track(6, selected, lyrics, alternate);
        inventory[6] = Track(7, selected);
        inventory.Add(Track(102, audio));
        var details = new List<LibraryMediaItemDTO>
        {
            Track(1, audio) with
            {
                Title = "Not an inventory title",
            },
            Track(2, audio) with
            {
                Type = PlexMediaType.MusicAlbum,
            },
            Track(3, audio) with
            {
                Media = [media with { Id = 87, Parts = [part with { Stream = [audio] }] }],
            },
            Track(4, audio) with
            {
                Media = [media with { Parts = [part with { Id = 98, Stream = [audio] }] }],
            },
            Track(5, alternate),
            Track(6, alternate with { Selected = true }, audio with { Selected = false, SamplingRate = null }),
            Track(7, audio with { SamplingRate = 44100 }),
            Track(8, audio) with
            {
                Media = [media with { Parts = [part with { Duration = part.Duration + 1, Stream = [audio] }] }],
            },
            Track(9, audio),
            Track(9, audio),
            Track(101, audio),
        };
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.MusicTrack), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(inventory))
            .Verifiable(Times.Once());
        var firstKeys = Enumerable.Range(1, 100).Select(key => key.ToString()).ToArray();
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GetDetailMetadataByRatingKeysCommand>(c =>
                        c.PlexServerId == library.PlexServerId
                        && c.MusicSyncLibraryId == library.Id
                        && c.RatingKeys.SequenceEqual(firstKeys)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(details))
            .Verifiable(Times.Once());
        executor
            .Setup(x =>
                x.Send(
                    It.Is<GetDetailMetadataByRatingKeysCommand>(c =>
                        c.PlexServerId == library.PlexServerId
                        && c.MusicSyncLibraryId == library.Id
                        && c.RatingKeys.Length == 1
                        && c.RatingKeys[0] == "101"
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Fail("Partial Plex outage").ToResult<List<LibraryMediaItemDTO>>())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(
            new GetLibraryMediaFromPlexApiCommand(library, PlexMediaType.MusicTrack)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue(result.ToString());
        result.Errors.ShouldBeEmpty();
        var tracks = result.Value.Library.Tracks.OrderBy(x => x.PlexApiRatingKey).ToList();
        tracks.Select(x => x.PlexApiRatingKey).ShouldBe(Enumerable.Range(1, 102));
        tracks[0].Title.ShouldBe("Track 1");
        tracks[0].MediaDataList.Single().Streams.Select(x => x.PlexApiStreamId).ShouldBe([914, 913]);
        var partial = tracks[4].MediaDataList.Single();
        (partial.AudioStreamId, partial.AudioBitDepth).ShouldBe((913, (int?)null));
        var repaired = tracks[5].MediaDataList.Single();
        (
            repaired.AudioStreamId,
            repaired.AudioStreamSelected,
            repaired.AudioBitDepth,
            repaired.AudioSampleRateHz
        ).ShouldBe((913, true, 24, 96000));
        repaired.Streams.Select(x => x.PlexApiStreamId).ShouldBe([913, 914, 915]);
        tracks[8].MediaDataList.Single().Streams.Select(x => x.PlexApiStreamId).ShouldBe([914, 913]);
        tracks
            .Select(x => x.MediaDataList.Single().AudioQuality)
            .ShouldBe(
                Enumerable
                    .Range(1, 102)
                    .Select(key => key is 1 or 6 or 9 or 102 ? AudioQuality.FLAC_24Bit_96kHz : AudioQuality.Unknown)
            );
        executor.Verify();
        executor.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReuseOnlyUnchangedAudio_AndPropagateCancelledRepair(bool changed)
    {
        // Arrange
        await SetupDatabase(68914, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var db = IDbContext;
        var library = db.PlexLibraries.Single();
        var stored = db.PlexMusicTrackData.Include(x => x.PlexTrack).Single();
        await db.PlexMusicTrackData.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.AudioStreamId, 913).SetProperty(x => x.AudioBitrateMode, "vbr"),
            CancellationToken
        );
        var template = FakeData
            .GetLibraryMediaItemDTO(new Seed(68915), mediaType: PlexMediaType.MusicTrack)
            .RuleFor(x => x.Title, "Cached track")
            .Generate();
        var media = template.Media.Single();
        var part = media.Parts.Single() with
        {
            Id = stored.PlexApiPartId,
            File = stored.OriginalFilename,
            Duration = stored.Duration,
            Size = stored.Size + (changed ? 1 : 0),
            Stream = [],
        };
        var track = template with
        {
            RatingKey = stored.PlexApiRatingKey,
            UpdatedAt = stored.PlexTrack!.UpdatedAt,
            Media = [media with { Id = stored.PlexApiMediaId, AudioCodec = "flac", Parts = [part] }],
        };
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(new GetAllMediaByTypeFromPlexApiCommand(library, PlexMediaType.MusicTrack), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(new List<LibraryMediaItemDTO> { track }))
            .Verifiable(Times.Once());
        if (changed)
            executor
                .Setup(x =>
                    x.Send(
                        It.Is<GetDetailMetadataByRatingKeysCommand>(c =>
                            c.MusicSyncLibraryId == library.Id
                            && c.RatingKeys.Length == 1
                            && c.RatingKeys[0] == track.RatingKey.ToString()
                        ),
                        CancellationToken
                    )
                )
                .ReturnsAsync(ResultExtensions.TaskIsCancelled("details").ToResult<List<LibraryMediaItemDTO>>())
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(
            new GetLibraryMediaFromPlexApiCommand(library, PlexMediaType.MusicTrack)
        );

        // Assert
        result.IsCancelled.ShouldBe(changed);
        result.Errors.Count.ShouldBe(changed ? 1 : 0);
        if (changed)
            library.Tracks.ShouldBeEmpty();
        else
        {
            result.IsSuccess.ShouldBeTrue(result.ToString());
            var file = result.Value.Library.Tracks.Single().MediaDataList.Single();
            (file.AudioStreamId, file.AudioBitrateMode, file.AudioBitDepth, file.AudioSampleRateHz).ShouldBe(
                (913, "vbr", 16, 44100)
            );
            file.AudioQuality.ShouldBe(AudioQuality.FLAC_16Bit_44_1kHz);
        }
        executor.Verify();
        executor.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldMapMusicTrackInventoryWithoutRequestingDetailMetadata()
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.MusicArtist);
        var source = FakeData
            .GetLibraryMediaItemDTO(new Seed(9110), mediaType: PlexMediaType.MusicTrack)
            .RuleFor(x => x.Title, "Inventory track")
            .RuleFor(x => x.Guid, "local://track/300")
            .Generate() with
        {
            RatingKey = 300,
            ParentRatingKey = "200",
        };
        source.Media.Single().Parts.Single().Stream.Clear();
        source.Media.Single().Parts.Single().Stream.Add(FlacStream());
        Mock.SetupCommand(() =>
                It.Is<GetAllMediaByTypeFromPlexApiCommand>(x =>
                    x.PlexLibrary == library && x.MediaType == PlexMediaType.MusicTrack
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new List<LibraryMediaItemDTO>
                    {
                        source with
                        {
                            SortTitle = "Track 10",
                        },
                        source with
                        {
                            RatingKey = 301,
                            ParentRatingKey = "201",
                            SortTitle = "Track 3",
                        },
                        source with
                        {
                            RatingKey = 302,
                            SortTitle = "Track 2",
                        },
                    }
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(
            new GetLibraryMediaFromPlexApiCommand(library, PlexMediaType.MusicTrack)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result
            .Value.Library.Tracks.Select(x => (x.PlexApiRatingKey, x.ParentKey, x.SortIndex))
            .ShouldBe([(302, 200, 1), (301, 201, 1), (300, 200, 2)]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<GetDetailMetadataByRatingKeysCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    public async Task ShouldRankSiblingsByMappedParent_WhenPlexMixesLocalGuidsAndRatingKeys(PlexMediaType type)
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.MusicArtist);
        var template = FakeData.GetLibraryMediaItemDTO(new Seed(9123)).Generate() with { Type = type };
        template.Media.Single().Parts.Single().Stream.Clear();
        template.Media.Single().Parts.Single().Stream.Add(FlacStream());
        var inventory = new List<LibraryMediaItemDTO>
        {
            template with
            {
                RatingKey = 10,
                SortTitle = "Item 10",
                ParentRatingKey = "",
                ParentGuid = "local://200",
            },
            template with
            {
                RatingKey = 4,
                SortTitle = "Item 4",
                ParentRatingKey = "0200",
            },
            template with
            {
                RatingKey = 3,
                SortTitle = "Item 3",
                ParentRatingKey = "",
                ParentGuid = "local://201",
            },
            template with
            {
                RatingKey = 2,
                SortTitle = "Item 2",
                ParentRatingKey = "200",
            },
        };
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetAllMediaByTypeFromPlexApiCommand(library, type), CancellationToken))
            .ReturnsAsync(Result.Ok(inventory))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(
            new GetLibraryMediaFromPlexApiCommand(library, type)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var ranks =
            type == PlexMediaType.MusicAlbum
                ? library.Albums.Select(x => (x.PlexApiRatingKey, x.ParentKey, x.SortIndex))
                : library.Tracks.Select(x => (x.PlexApiRatingKey, x.ParentKey, x.SortIndex));
        ranks.ShouldBe([(2, 200, 1), (3, 201, 1), (4, 200, 2), (10, 200, 3)]);
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("invalid")]
    [Arguments("17")]
    public async Task ShouldReportPhotoFailureBeforeReadingInventory_WhenSectionOrClientIsUnavailable(string key)
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.PhotoAlbum);
        library.Key = key;
        var factory = Mock.Mock<IPlexApiClientFactory>();
        var expectedError = key == "invalid" ? "Photo library key 'invalid' is not numeric" : "Client unavailable";
        Mock.SetupCommand(() => It.Is<GetLibrarySectionsCommand>(x => x.PlexServerId == library.PlexServerId))
            .ReturnsAsync(Result.Ok(new List<PlexLibrary> { library }))
            .Verifiable(Times.Once());
        SetupProgressTotalsCommand(library);
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x =>
                x.UpdateErrorAsync(
                    library.Id,
                    It.Is<Result>(r => r.Errors.Count == 1 && r.Errors[0].Message == expectedError)
                )
            )
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
        if (key == "17")
            factory
                .Setup(x =>
                    x.CreateClientAsync(
                        library.PlexServerId,
                        new PlexApiClientOptions
                        {
                            PlexLibraryId = library.Id,
                            Timeout = 30,
                            RetryCount = 1,
                        },
                        CancellationToken
                    )
                )
                .ReturnsAsync(Result.Fail<OpenPlexApi.Client.IPlexClient>(expectedError))
                .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(new GetLibraryMediaFromPlexApiCommand(library));

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldBe(expectedError);
        library.PhotoMediaData.ShouldBeEmpty();
        library.PhotoAlbums.ShouldBeEmpty();
        factory.Verify();
        factory.VerifyNoOtherCalls();
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().Verify();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.PhotoImage)]
    public async Task ShouldReturnOnlyRequestedPhotoInventory_WithoutRefreshingTheSection(PlexMediaType type)
    {
        // Arrange
        var library = CreateLibrary(PlexMediaType.PhotoAlbum);
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(9124)).Generate();
        var items = new List<LibraryMediaItemDTO>
        {
            source with
            {
                RatingKey = 10,
                SortTitle = "Photo 10",
                Type = type,
            },
            source with
            {
                RatingKey = 2,
                SortTitle = "Photo 2",
                Type = type == PlexMediaType.PhotoImage ? PlexMediaType.OtherVideos : type,
            },
        };
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new GetAllMediaByTypeFromPlexApiCommand(library, type), CancellationToken))
            .ReturnsAsync(Result.Ok(items))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(
            new GetLibraryMediaFromPlexApiCommand(library, type)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.Library.ShouldBeSameAs(library);
        if (type == PlexMediaType.PhotoAlbum)
        {
            library.PhotoAlbums.Select(x => x.PlexApiRatingKey).ShouldBe([2, 10]);
            library.PhotoMediaData.ShouldBeEmpty();
            result.Value.PhotoClipCount.ShouldBe(0);
        }
        else
        {
            library.PhotoAlbums.ShouldBeEmpty();
            library
                .PhotoMediaData.Select(x => (x.PlexApiRatingKey, x.AssetKind))
                .ShouldBe([(2, PhotoAssetKind.VideoClip), (10, PhotoAssetKind.Image)]);
            result.Value.PhotoClipCount.ShouldBe(1);
        }
        executor.Verify();
        executor.VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
        Mock.Mock<IPlexApiClientFactory>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(PlexMediaType.MusicAlbum, false)]
    [Arguments(PlexMediaType.MusicAlbum, true)]
    [Arguments(PlexMediaType.MusicTrack, false)]
    [Arguments(PlexMediaType.MusicTrack, true)]
    [Arguments(PlexMediaType.PhotoImage, false)]
    [Arguments(PlexMediaType.PhotoImage, true)]
    public async Task ShouldPreserveDescendantsAndCancellation_WhenRetrievalFails(
        PlexMediaType mediaType,
        bool cancelled
    )
    {
        // Arrange
        var template = FakeData.GetLibraryMediaItemDTO(new Seed(625628)).Generate();
        var library = CreateDescendantLibrary(mediaType, template);
        var albums = library.Albums.ToArray();
        var tracks = library.Tracks.ToArray();
        var photos = library.PhotoMediaData.ToArray();
        var failure = cancelled ? ResultExtensions.TaskIsCancelled("descendants") : Result.Fail("incomplete page");
        Mock.SetupCommand(() =>
                It.Is<GetAllMediaByTypeFromPlexApiCommand>(x => x.PlexLibrary == library && x.MediaType == mediaType)
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<LibraryMetadata>(
            new GetLibraryMediaFromPlexApiCommand(library, mediaType)
        );

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldBe(failure.Errors);
        library.Albums.ShouldBe(albums);
        library.Tracks.ShouldBe(tracks);
        library.PhotoMediaData.ShouldBe(photos);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ILibrarySyncProgressStore>().VerifyNoOtherCalls();
    }

    private static PlexLibrary CreateDescendantLibrary(PlexMediaType mediaType, LibraryMediaItemDTO template)
    {
        var library = CreateLibrary(
            mediaType == PlexMediaType.PhotoImage ? PlexMediaType.PhotoAlbum : PlexMediaType.MusicArtist
        );
        if (mediaType == PlexMediaType.PhotoImage)
        {
            var album = (template with { RatingKey = 100, Type = PlexMediaType.PhotoAlbum }).ToPlexPhotoAlbum();
            library.PhotoAlbums.Add(album);
            var photo = (template with { RatingKey = 201, Type = PlexMediaType.PhotoImage }).ToPlexPhotoMediaData();
            photo.PlexApiRatingKey = 201;
            photo.PlexLibraryId = library.Id;
            photo.PlexServerId = library.PlexServerId;
            library.PhotoMediaData.Add(photo);
        }
        else
        {
            var artist = (template with { RatingKey = 100, Type = PlexMediaType.MusicArtist }).ToPlexMusicArtist();
            library.Music.Add(artist);
            var album = (template with { RatingKey = 101, Type = PlexMediaType.MusicAlbum }).ToPlexMusicAlbum();
            album.ParentKey = artist.PlexApiRatingKey;
            album.PlexArtist = artist;
            library.Albums.Add(album);
            var track = (template with { RatingKey = 201, Type = PlexMediaType.MusicTrack }).ToPlexMusicTrack();
            track.ParentKey = album.PlexApiRatingKey;
            track.PlexAlbum = album;
            library.Tracks.Add(track);
        }
        return library;
    }

    private static PlexLibrary CreateLibrary(PlexMediaType type) =>
        new()
        {
            Id = 4,
            PlexServerId = 9,
            Key = "17",
            Type = type,
            Title = "Source library",
            Uuid = "source-library",
            Language = "en",
            CreatedAt = null,
            UpdatedAt = null,
            ScannedAt = null,
            ContentChangedAt = 1,
        };

    private void SetupProgressTotalsCommand(PlexLibrary library)
    {
        var totals = library.Type.GetFamilyTypes().ToDictionary(mediaType => mediaType, _ => 3);
        Mock.SetupCommand(() => It.Is<GetLibraryMediaTotalsCommand>(x => x.PlexLibrary.Id == library.Id))
            .ReturnsAsync(Result.Ok<IReadOnlyDictionary<PlexMediaType, int>>(totals))
            .Verifiable(Times.Once());
        Mock.Mock<ILibrarySyncProgressStore>()
            .Setup(x => x.StartAsync(library.Id, library.Type, totals))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Once());
    }
}
