namespace Reaparr.Application.UnitTests;

public class LibrarySyncProgressStoreUnitTests : BaseUnitTest<LibrarySyncProgressStore>
{
    public LibrarySyncProgressStoreUnitTests() =>
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackLibrarySyncUpdateAsync(It.IsAny<LibraryProgress>()))
            .ReturnsAsync(true);

    [Test]
    public async Task ShouldSendInitialProgressUpdate_WhenStartAsyncIsCalled()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        // Act
        await Sut.StartAsync(1, PlexMediaType.Movie);

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.PlexLibraryId.ShouldBe(1);
        capturedDto.Items.Count.ShouldBe(1);
        capturedDto.Items[0].MediaType.ShouldBe(PlexMediaType.Movie);

        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Once());
    }

    [Test]
    public async Task ShouldInitializeAllKnownTotalsBeforeRetrievalStarts()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        // Act
        await Sut.StartAsync(
            6,
            PlexMediaType.TvShow,
            new Dictionary<PlexMediaType, int>
            {
                [PlexMediaType.TvShow] = 208,
                [PlexMediaType.Season] = 1088,
                [PlexMediaType.Episode] = 17185,
            }
        );

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto
            .Items.Select(x => (x.MediaType, x.Received, x.Total))
            .ShouldBe([
                (PlexMediaType.TvShow, 0, 208),
                (PlexMediaType.Season, 0, 1088),
                (PlexMediaType.Episode, 0, 17185),
            ]);
        capturedDto.Percentage.ShouldBe(0);
        capturedDto.IsComplete.ShouldBeFalse();
    }

    [Test]
    public async Task ShouldPreserveKnownTotals_OnEveryProgressUpdate()
    {
        // Arrange
        var sentProgress = new List<LibrarySyncProgressDTO>();
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => sentProgress.Add(dto))
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(3));

        await Sut.StartAsync(
            7,
            PlexMediaType.TvShow,
            new Dictionary<PlexMediaType, int>
            {
                [PlexMediaType.TvShow] = 208,
                [PlexMediaType.Season] = 1088,
                [PlexMediaType.Episode] = 17185,
            }
        );

        // Act
        await Sut.UpdateItemAsync(
            7,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.TvShow,
                Received = 10,
                Total = 999,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            7,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Season,
                Received = 20,
                Total = 999,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        // Assert
        sentProgress
            .Select(dto => dto.Items.Select(item => (item.MediaType, item.Total)).ToArray())
            .ShouldBe([
                [(PlexMediaType.TvShow, 208), (PlexMediaType.Season, 1088), (PlexMediaType.Episode, 17185)],
                [(PlexMediaType.TvShow, 208), (PlexMediaType.Season, 1088), (PlexMediaType.Episode, 17185)],
                [(PlexMediaType.TvShow, 208), (PlexMediaType.Season, 1088), (PlexMediaType.Episode, 17185)],
            ]);
        Mock.Mock<IProgressHubService>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, PlexMediaType.Movie, PlexMediaType.None, PlexMediaType.None)]
    [Arguments(PlexMediaType.TvShow, PlexMediaType.TvShow, PlexMediaType.Season, PlexMediaType.Episode)]
    [Arguments(
        PlexMediaType.MusicArtist,
        PlexMediaType.MusicArtist,
        PlexMediaType.MusicAlbum,
        PlexMediaType.MusicTrack
    )]
    [Arguments(PlexMediaType.PhotoAlbum, PlexMediaType.PhotoAlbum, PlexMediaType.PhotoImage, PlexMediaType.None)]
    [Arguments(PlexMediaType.OtherVideos, PlexMediaType.OtherVideos, PlexMediaType.None, PlexMediaType.None)]
    public async Task ShouldInitializeFamilyProgressItems_AndCompleteOnlyAfterConfirmedEmptyTotals(
        PlexMediaType libraryType,
        PlexMediaType first,
        PlexMediaType second,
        PlexMediaType third
    )
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);
        var expectedTypes = new[] { first, second, third }.Where(x => x != PlexMediaType.None).ToList();

        // Act
        await Sut.StartAsync(10, libraryType);

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.PlexLibraryId.ShouldBe(10);
        capturedDto.Items.Select(x => x.MediaType).ShouldBe(expectedTypes);
        capturedDto.Items.ShouldAllBe(x => x.Received == 0 && x.Total == -1);
        capturedDto.IsComplete.ShouldBeFalse();
        capturedDto.Total.ShouldBe(0);
        capturedDto.Percentage.ShouldBe(0);
        Sut.Get(10).ShouldNotBeNull().IsComplete.ShouldBeFalse();
        Sut.Get(10).ShouldNotBeNull().Total.ShouldBe(0);
        Sut.Get(10).ShouldNotBeNull().Percentage.ShouldBe(0);

        foreach (var mediaType in expectedTypes)
        {
            await Sut.UpdateItemAsync(
                10,
                new LibraryProgressItem
                {
                    MediaType = mediaType,
                    Received = 0,
                    Total = 0,
                    TimeRemaining = TimeSpan.Zero,
                }
            );
            var complete = mediaType == expectedTypes[^1];
            capturedDto.IsComplete.ShouldBe(complete);
            capturedDto.Percentage.ShouldBe(complete ? 100 : 0);
            Sut.Get(10).ShouldNotBeNull().IsComplete.ShouldBe(complete);
            Sut.Get(10).ShouldNotBeNull().Percentage.ShouldBe(complete ? 100 : 0);
        }

        capturedDto.IsComplete.ShouldBeTrue();
        capturedDto.Percentage.ShouldBe(100);
        Sut.Get(10).ShouldNotBeNull().IsComplete.ShouldBeTrue();
        Sut.Get(10).ShouldNotBeNull().Percentage.ShouldBe(100);
        Mock.Mock<IProgressHubService>()
            .Verify(
                x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()),
                Times.Exactly(expectedTypes.Count + 1)
            );
    }

    [Test]
    public async Task ShouldSendProgressUpdate_WhenUpdateItemAsyncIsCalled()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        await Sut.StartAsync(1, PlexMediaType.Movie);

        var movieItem = new LibraryProgressItem
        {
            MediaType = PlexMediaType.Movie,
            Received = 50,
            Total = 200,
            TimeRemaining = TimeSpan.Zero,
        };

        // Act
        await Sut.UpdateItemAsync(1, movieItem);

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.Items.ShouldHaveSingleItem();
        Mock.Mock<INotificationIntegration>()
            .Verify(
                x =>
                    x.TrackLibrarySyncUpdateAsync(
                        It.Is<LibraryProgress>(p => p.PlexLibraryId == 1 && p.Received == 50 && p.Total == 200)
                    ),
                Times.Once()
            );
        capturedDto.Items[0].MediaType.ShouldBe(PlexMediaType.Movie);
        capturedDto.Items[0].Received.ShouldBe(50);
        capturedDto.Items[0].Total.ShouldBe(200);

        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Exactly(2));
    }

    [Test]
    public async Task ShouldAggregateReceivedAndTotal_FromAllItems()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        await Sut.StartAsync(2, PlexMediaType.TvShow);

        // Pre-populate items via StartAsync and then update each one
        await Sut.UpdateItemAsync(
            2,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.TvShow,
                Received = 3,
                Total = 10,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            2,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Season,
                Received = 20,
                Total = 40,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            2,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Episode,
                Received = 100,
                Total = 500,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.Received.ShouldBe(123); // 3 + 20 + 100
        capturedDto.Total.ShouldBe(550); // 10 + 40 + 500

        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Exactly(4));
    }

    [Test]
    public async Task ShouldExcludeUnknownTotalsFromAggregate_AndRemainIncomplete()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask)
            .Verifiable(Times.Exactly(2));
        await Sut.StartAsync(20, PlexMediaType.TvShow);

        // Act
        await Sut.UpdateItemAsync(
            20,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.TvShow,
                Received = 4,
                Total = 10,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.Received.ShouldBe(4);
        capturedDto.Total.ShouldBe(10);
        capturedDto.Percentage.ShouldBe(0);
        capturedDto.IsComplete.ShouldBeFalse();
        capturedDto
            .Items.Select(x => (x.MediaType, x.Total, x.IsComplete))
            .ShouldBe([
                (PlexMediaType.TvShow, 10, false),
                (PlexMediaType.Season, -1, false),
                (PlexMediaType.Episode, -1, false),
            ]);
        var stored = Sut.Get(20).ShouldNotBeNull();
        stored.Received.ShouldBe(capturedDto.Received);
        stored.Total.ShouldBe(capturedDto.Total);
        stored.Percentage.ShouldBe(capturedDto.Percentage);
        stored.IsComplete.ShouldBe(capturedDto.IsComplete);
        Mock.Mock<IProgressHubService>().Verify();
    }

    [Test]
    public async Task ShouldReportIsComplete_WhenAllItemsAreComplete()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        await Sut.StartAsync(3, PlexMediaType.TvShow);

        await Sut.UpdateItemAsync(
            3,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.TvShow,
                Received = 5,
                Total = 5,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            3,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Season,
                Received = 20,
                Total = 20,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            3,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Episode,
                Received = 200,
                Total = 200,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.IsComplete.ShouldBeTrue();
        capturedDto.Received.ShouldBe(capturedDto.Total);

        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Exactly(4));
    }

    [Test]
    public async Task ShouldNotReportIsComplete_WhenAnyItemIsIncomplete()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        await Sut.StartAsync(4, PlexMediaType.TvShow);

        await Sut.UpdateItemAsync(
            4,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.TvShow,
                Received = 5,
                Total = 5,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            4,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Season,
                Received = 20,
                Total = 20,
                TimeRemaining = TimeSpan.Zero,
            }
        );
        await Sut.UpdateItemAsync(
            4,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Episode,
                Received = 150,
                Total = 200,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.IsComplete.ShouldBeFalse();

        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Exactly(4));
    }

    [Test]
    public async Task ShouldSendProgressThreeTimes_WhenStartAndTwoUpdateItemAsyncCalled()
    {
        // Arrange
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Returns(Task.CompletedTask);

        await Sut.StartAsync(5, PlexMediaType.TvShow);

        var tvShowItem = new LibraryProgressItem
        {
            MediaType = PlexMediaType.TvShow,
            Received = 1,
            Total = 5,
            TimeRemaining = TimeSpan.Zero,
        };

        var episodeItem = new LibraryProgressItem
        {
            MediaType = PlexMediaType.Episode,
            Received = 50,
            Total = 100,
            TimeRemaining = TimeSpan.Zero,
        };

        // Act
        await Sut.UpdateItemAsync(5, tvShowItem);
        await Sut.UpdateItemAsync(5, episodeItem);

        // Assert — 1 from StartAsync + 2 from UpdateItemAsync
        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Exactly(3));
    }

    [Test]
    public async Task ShouldPublishLastProgressAndRemoveOnlyFailedLibrary_WhenSyncFails()
    {
        var updates = new List<LibrarySyncProgressDTO>();
        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(updates.Add)
            .Returns(Task.CompletedTask);
        await Sut.StartAsync(41, PlexMediaType.Movie);
        var control = Sut.Get(41).ShouldNotBeNull();
        await Sut.StartAsync(42, PlexMediaType.TvShow);
        var remaining = TimeSpan.FromSeconds(31);
        await Sut.UpdateItemAsync(
            42,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Season,
                Received = 4,
                Total = 9,
                TimeRemaining = remaining,
            }
        );
        var failure = Result.Fail("Season lookup failed").WithError("Missing parent");

        await Sut.UpdateErrorAsync(42, failure);

        updates.Count.ShouldBe(4);
        var terminal = updates[^1];
        terminal.PlexLibraryId.ShouldBe(42);
        terminal.TimeRemaining.ShouldBe(remaining);
        terminal
            .Items.Select(x => (x.MediaType, x.Received, x.Total, x.TimeRemaining))
            .ShouldBe([
                (PlexMediaType.TvShow, 0, -1, TimeSpan.Zero),
                (PlexMediaType.Season, 4, 9, remaining),
                (PlexMediaType.Episode, 0, -1, TimeSpan.Zero),
            ]);
        terminal.Errors.ShouldBe(failure.Errors);
        terminal.IsComplete.ShouldBeFalse();
        updates[^2].Errors.ShouldBeEmpty();
        Sut.Get(42).ShouldBeNull();
        Sut.Get(41).ShouldBeSameAs(control);
        Mock.Mock<INotificationIntegration>()
            .Verify(x => x.TrackLibrarySyncUpdateAsync(It.IsAny<LibraryProgress>()), Times.Once());
    }

    [Test]
    public async Task ShouldMaintainCorrectPlexLibraryId_InProgressDTO()
    {
        // Arrange
        LibrarySyncProgressDTO? capturedDto = null;

        Mock.Mock<IProgressHubService>()
            .Setup(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()))
            .Callback<LibrarySyncProgressDTO>(dto => capturedDto = dto)
            .Returns(Task.CompletedTask);

        const int plexLibraryId = 42;
        await Sut.StartAsync(plexLibraryId, PlexMediaType.Movie);

        await Sut.UpdateItemAsync(
            plexLibraryId,
            new LibraryProgressItem
            {
                MediaType = PlexMediaType.Movie,
                Received = 10,
                Total = 100,
                TimeRemaining = TimeSpan.Zero,
            }
        );

        // Assert
        capturedDto.ShouldNotBeNull();
        capturedDto.PlexLibraryId.ShouldBe(plexLibraryId);

        Mock.Mock<IProgressHubService>()
            .Verify(x => x.SendLibraryProgressUpdateAsync(It.IsAny<LibrarySyncProgressDTO>()), Times.Exactly(2));
    }
}
