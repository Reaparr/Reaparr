using FlexQuery.NET.Models;
using Reaparr.Application.Contracts;

namespace Reaparr.Data.UnitTests;

public class GetMusicArtistMediaByTypeCommandUnitTests : BaseCommandUnitTest<GetMusicArtistMediaByTypeCommand>
{
    [Test]
    [Arguments(false, "Actors")]
    [Arguments(true, "Actors")]
    [Arguments(false, "Countries")]
    [Arguments(true, "Countries")]
    [Arguments(false, "Genres")]
    [Arguments(true, "Genres")]
    public async Task ShouldReturnExactScopedMusicPage_WhenFilteringAndSortingCanonicalMedia(
        bool sortByQuality,
        string metadataField
    )
    {
        // Arrange
        await SetupDatabase(73101, cfg =>
        {
            cfg.PlexServerCount = 1;
            cfg.PlexMusicLibraryCount = 2;
            cfg.MusicArtistCount = 6;
            cfg.MusicAlbumCount = 2;
            cfg.MusicTrackCount = 3;
        });

        var dbContext = IDbContext;
        var libraryIds = await dbContext
            .PlexLibraries.OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        libraryIds.Count.ShouldBe(2);
        var targetLibraryId = libraryIds[0];
        var controlLibraryId = libraryIds[1];
        var artists = await dbContext.PlexMusicArtists.AsTracking().ToListAsync(CancellationToken);
        var targetArtists = artists.Where(x => x.PlexLibraryId == targetLibraryId).OrderBy(x => x.Id).ToList();
        var controlArtists = artists.Where(x => x.PlexLibraryId == controlLibraryId).OrderBy(x => x.Id).ToList();
        targetArtists.Count.ShouldBe(6);
        controlArtists.Count.ShouldBe(6);
        var metadataSeed = new Seed(73102);
        var actor = FakeData.GetPlexActors(metadataSeed).Generate();
        var country = FakeData.GetPlexCountries(metadataSeed).Generate();
        var genre = FakeData.GetPlexGenresAudio(metadataSeed).Generate();
        dbContext.PlexActors.Add(actor);
        dbContext.PlexCountries.Add(country);
        dbContext.PlexGenresAudio.Add(genre);
        foreach (var libraryArtists in new[] { targetArtists, controlArtists })
        {
            for (var i = 0; i < libraryArtists.Count; i++)
            {
                var artist = libraryArtists[i];
                artist.Duration = (i + 1) * 100;
                artist.MediaSize = (i + 1) * 100L;
                artist.Title = $"{artist.PlexLibraryId}-root-{i}";
                artist.HasThumb = i % 2 == 0;
                if (i > 0)
                {
                    artist.Actors.Add(actor);
                    artist.Countries.Add(country);
                    artist.Genres.Add(genre);
                }
            }
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();

        var albums = await dbContext
            .PlexMusicAlbums.Where(x => x.PlexLibraryId == targetLibraryId)
            .OrderBy(x => x.PlexArtistId)
            .ThenBy(x => x.Id)
            .Select(x => new { x.PlexArtistId, x.ChildCount })
            .ToListAsync(CancellationToken);
        albums.Select(x => x.PlexArtistId).ShouldBe(targetArtists.SelectMany(x => new[] { x.Id, x.Id }));
        albums.Select(x => x.ChildCount).ShouldBe(Enumerable.Repeat(3, 12));

        var expectedArtists = new[] { targetArtists[3], targetArtists[2] };
        var metadataId = metadataField switch
        {
            "Actors" => actor.Id,
            "Countries" => country.Id,
            _ => genre.Id,
        };
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = targetLibraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 2,
                    PageSize = 2,
                    Filter = $"{metadataField}:any:Id:eq:{metadataId}",
                    Sort = sortByQuality ? "Duration:desc,audioQuality:desc" : "Duration:desc",
                },
            }
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.MusicArtist
                        && c.PlexLibraryId == targetLibraryId
                        && c.Items.Select(item => item.Id).SequenceEqual(expectedArtists.Select(item => item.Id))
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var response = result.Value;
        response.QueryHash.ShouldBe(command.Filter.QueryHash);
        response.Page.ShouldBe(2);
        response.PageSize.ShouldBe(2);
        response.TotalCount.ShouldBe(5);
        response.MediaCount.ShouldBe(5);
        response.MediaSize.ShouldBe(2000);
        response.TotalMediaSize.ShouldBe(2000);
        response.MovieCount.ShouldBe(0);
        response.TvShowCount.ShouldBe(0);
        response.SeasonCount.ShouldBe(0);
        response.EpisodeCount.ShouldBe(0);
        response.TotalMovieCount.ShouldBe(0);
        response.TotalTvShowCount.ShouldBe(0);
        response.TotalSeasonCount.ShouldBe(0);
        response.TotalEpisodeCount.ShouldBe(0);
        response.Items.Select(x => x.Id).ShouldBe(expectedArtists.Select(x => x.Id));
        response.Items.Select(x => x.SortIndex).ShouldBe([3, 4]);
        response
            .Items.Select(x => new
            {
                x.Id,
                x.Title,
                x.Year,
                x.Duration,
                x.MediaSize,
                x.PlexApiRatingKey,
                x.PlexApiMetaDataKey,
                x.AddedAt,
                x.UpdatedAt,
                x.PlexLibraryId,
                x.PlexServerId,
                x.Type,
                x.HasThumb,
            })
            .ShouldBe(
                expectedArtists.Select(x => new
                {
                    x.Id,
                    x.Title,
                    Year = 0,
                    x.Duration,
                    x.MediaSize,
                    x.PlexApiRatingKey,
                    x.PlexApiMetaDataKey,
                    x.AddedAt,
                    x.UpdatedAt,
                    x.PlexLibraryId,
                    x.PlexServerId,
                    Type = PlexMediaType.MusicArtist,
                    x.HasThumb,
                })
            );
        response.Items.Select(x => x.ChildCount).ShouldBe([2, 2]);
        response.Items.Select(x => x.GrandChildCount).ShouldBe([6, 6]);
        response.Items.Select(x => x.ComparisonId).ShouldBe([0, 0]);
        response
            .NavigationIndexes.Select(x => new { x.Label, x.Index })
            .ShouldBe([new { Label = "10–20 min", Index = 0 }, new { Label = "0–10 min", Index = 1 }]);
        response.Items.SelectMany(x => x.Qualities).ShouldBeEmpty();
        response.Qualities.ShouldBeEmpty();
        response.Roles.ShouldBe([actor.Id]);
        response.Countries.ShouldBe([country.Id]);
        response.Genres.ShouldBe([genre.Id]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldPageByNormalizedArtistTitleAcrossEnabledLibraries_WhenSortIsOmitted()
    {
        // Arrange
        await SetupDatabase(73110, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMusicLibraryCount = 4;
            config.MusicArtistCount = 1;
        });
        using var db = IDbContext;
        var artists = await db
            .PlexMusicArtists.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PlexLibraryId })
            .ToListAsync(CancellationToken);
        artists.Count.ShouldBe(4);
        artists.Select(x => x.PlexLibraryId).Distinct().Count().ShouldBe(4);
        string[] titles = ["Zulu", "The Alpha", "Atlas", "Bravo"];
        for (var index = 0; index < artists.Count; index++)
        {
            var id = artists[index].Id;
            var title = titles[index];
            await db
                .PlexMusicArtists.Where(x => x.Id == id)
                .ExecuteUpdateAsync(
                    update =>
                        update
                            .SetProperty(x => x.Title, title)
                            .SetProperty(x => x.SearchTitle, title.ToSearchTitle())
                            .SetProperty(x => x.SortIndex, 1),
                    CancellationToken
                );
        }
        var disabledId = artists[2].PlexLibraryId;
        await db
            .PlexLibraries.Where(x => x.Id == disabledId)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsEnabled, false), CancellationToken);
        var expected = artists[3];
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.PlexLibraryId == null
                        && c.MediaType == PlexMediaType.MusicArtist
                        && c.Items.Count == 1
                        && c.Items[0].Id == expected.Id
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = 0,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters { Page = 2, PageSize = 1 },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var page = result.Value;
        (page.TotalCount, page.MediaCount, page.Page, page.PageSize).ShouldBe((3, 3, 2, 1));
        var item = page.Items.ShouldHaveSingleItem();
        (item.Id, item.PlexLibraryId, item.Title, item.SortIndex).ShouldBe(
            (expected.Id, expected.PlexLibraryId, "Bravo", 2)
        );
        page.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe([("A", 0), ("B", 1), ("Z", 2)]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldKeepOnlyEnabledLibraryTotalsAndSkipComparison_WhenArtistPageStartsPastLastMatch()
    {
        // Arrange
        await SetupDatabase(73109, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMusicLibraryCount = 3;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        using var db = IDbContext;
        var artists = await db
            .PlexMusicArtists.AsTracking()
            .OrderBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        artists.Select(x => x.PlexLibraryId).Distinct().Count().ShouldBe(3);
        artists[0].MediaSize = 100;
        artists[1].MediaSize = 200;
        artists[2].MediaSize = 400;
        await db.SaveChangesAsync(CancellationToken);
        var disabledId = artists[1].PlexLibraryId;
        var disabled = await db
            .PlexLibraries.Where(x => x.Id == disabledId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false), CancellationToken);
        disabled.ShouldBe(1);
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = 0,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 2,
                    PageSize = 2,
                    Sort = "Duration:desc",
                },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var response = result.Value;
        response.Page.ShouldBe(2);
        response.PageSize.ShouldBe(2);
        response.TotalCount.ShouldBe(2);
        response.MediaCount.ShouldBe(2);
        response.MediaSize.ShouldBe(500);
        response.TotalMediaSize.ShouldBe(500);
        response.Items.ShouldBeEmpty();
        response.Roles.ShouldBeEmpty();
        response.Countries.ShouldBeEmpty();
        response.Genres.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(null, null)]
    [Arguments("Title:asc", PlexMediaComparisonState.Owned)]
    [Arguments("comparisonState:desc,Title:asc", null)]
    public async Task ShouldProjectMusicArtistQualitiesInPersistedIdOrderAcrossQueryBranches(
        string? sort,
        PlexMediaComparisonState? comparisonState
    )
    {
        // Arrange
        await SetupDatabase(73104, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 3;
        });
        var dbContext = IDbContext;
        var artist = await dbContext.PlexMusicArtists.SingleAsync(CancellationToken);
        dbContext.PlexMusicArtistMediaQualities.AddRange(
            new PlexMusicArtistMediaQuality
            {
                PlexLibraryId = artist.PlexLibraryId,
                PlexMusicArtistId = artist.Id,
                AudioQuality = AudioQuality.MP3_320KbpsPlus,
            },
            new PlexMusicArtistMediaQuality
            {
                PlexLibraryId = artist.PlexLibraryId,
                PlexMusicArtistId = artist.Id,
                AudioQuality = AudioQuality.Unknown,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var persisted = await dbContext
            .PlexMusicArtistMediaQualities.OrderBy(x => x.Id)
            .Select(x => x.AudioQuality)
            .ToListAsync(CancellationToken);
        persisted.ShouldBe([AudioQuality.MP3_320KbpsPlus, AudioQuality.Unknown]);
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.MusicArtist,
            PlexLibraryId = artist.PlexLibraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            ComparisonState = comparisonState,
            Parameters = new FlexQueryParameters
            {
                Page = 1,
                PageSize = 2,
                Sort = sort,
            },
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.MusicArtist
                        && c.PlexLibraryId == artist.PlexLibraryId
                        && c.Items.Count == 1
                        && c.Items[0].Id == artist.Id
                    ),
                    CancellationToken
                )
            )
            .Callback<ICommand<Result>, CancellationToken>(
                (command, _) =>
                    ((ApplyComparisonStateCommand)command).Items[0].SetComparisonState(PlexMediaComparisonState.Owned)
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMusicArtistMediaByTypeCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        var item = result.Value.Items.Single();
        (item.Id, item.Type, item.ChildCount, item.GrandChildCount).ShouldBe(
            (artist.Id, PlexMediaType.MusicArtist, 2, 6)
        );
        item.Qualities.Select(x => (x.AudioQuality, x.VideoQuality, x.DataId, x.MediaId, x.MediaDataType))
            .ShouldBe([
                (AudioQuality.MP3_320KbpsPlus, VideoQuality.None, -1, artist.Id, PlexMediaType.MusicArtist),
                (AudioQuality.Unknown, VideoQuality.None, -1, artist.Id, PlexMediaType.MusicArtist),
            ]);
        result.Value.Qualities.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSortMusicArtistsByHighestAudioQualityBeforePaging_WithDeterministicTiesAndNavigation(
        bool descending
    )
    {
        // Arrange
        var fixture = await ArrangeAudioQualityArtistsAsync(
            73105,
            ("same", 20, [AudioQuality.MP3_128Kbps, AudioQuality.MP3_320KbpsPlus]),
            ("low", 10, [AudioQuality.MP3_128Kbps]),
            ("none", 30, []),
            ("lossless", 40, [AudioQuality.FLAC_16Bit_44_1kHz]),
            ("same", 20, [AudioQuality.MP3_320KbpsPlus])
        );
        var orderedIds = descending
            ? new[]
            {
                fixture.Artists[3].Id,
                fixture.Artists[0].Id,
                fixture.Artists[4].Id,
                fixture.Artists[1].Id,
                fixture.Artists[2].Id,
            }
            : new[]
            {
                fixture.Artists[2].Id,
                fixture.Artists[1].Id,
                fixture.Artists[0].Id,
                fixture.Artists[4].Id,
                fixture.Artists[3].Id,
            };
        var expectedNavigation = descending
            ? new[] { ("29", 0), ("7", 1), ("3", 3), ("0", 4) }
            : new[] { ("0", 0), ("3", 1), ("7", 2), ("29", 4) };
        var sort = descending ? "audioQuality:desc" : "audioQuality:asc";
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.MusicArtist
                        && command.PlexLibraryId == fixture.LibraryId
                        && command.Items.Count > 0
                        && command.Items.Count <= 2
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(3));

        // Act
        var page1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateAudioQualityCommand(fixture.LibraryId, 1, sort)
        );
        var page2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateAudioQualityCommand(fixture.LibraryId, 2, sort)
        );
        var page3 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateAudioQualityCommand(fixture.LibraryId, 3, sort)
        );

        // Assert
        foreach (var result in new[] { page1, page2, page3 })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.TotalCount.ShouldBe(5);
            result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe(expectedNavigation);
            result.Value.Qualities.ShouldBeEmpty();
        }
        page1.Value.Items.Select(x => x.Id).ShouldBe(orderedIds[..2]);
        page2.Value.Items.Select(x => x.Id).ShouldBe(orderedIds[2..4]);
        page3.Value.Items.Select(x => x.Id).ShouldBe(orderedIds[4..]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldFilterMusicArtistsBeforeAudioQualityPaging_WhenHighestQualityIsOutsideTheFilter()
    {
        // Arrange
        var fixture = await ArrangeAudioQualityArtistsAsync(
            73106,
            ("include-a", 0, [AudioQuality.MP3_128Kbps]),
            ("include-b", 1, []),
            ("include-c", 2, [AudioQuality.MP3_320KbpsPlus]),
            ("include-d", 3, [AudioQuality.FLAC_16Bit_44_1kHz]),
            ("excluded", 4, [AudioQuality.PCM_24Bit_192kHz])
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(command =>
                        command.MediaType == PlexMediaType.MusicArtist
                        && command.PlexLibraryId == fixture.LibraryId
                        && command.Items.Count == 2
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Exactly(2));

        // Act
        var page1 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateAudioQualityCommand(fixture.LibraryId, 1, "audioQuality:desc", "SearchTitle:contains:include")
        );
        var page2 = await TestHandlerExecuteAsync<PagedMediaQueryResult>(
            CreateAudioQualityCommand(fixture.LibraryId, 2, "audioQuality:desc", "SearchTitle:contains:include")
        );

        // Assert
        foreach (var result in new[] { page1, page2 })
        {
            result.IsSuccess.ShouldBeTrue();
            result.Errors.Count.ShouldBe(0);
            result.Value.TotalCount.ShouldBe(4);
            result
                .Value.NavigationIndexes.Select(x => (x.Label, x.Index))
                .ShouldBe([("29", 0), ("7", 1), ("3", 2), ("0", 3)]);
        }
        page1.Value.Items.Select(x => x.Id).ShouldBe([fixture.Artists[3].Id, fixture.Artists[2].Id]);
        page2.Value.Items.Select(x => x.Id).ShouldBe([fixture.Artists[0].Id, fixture.Artists[1].Id]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldMatchRegionalAudioAndLyricsByRecognizedLanguageTag_WhenLanguageCodeIsPresent()
    {
        // Arrange
        await SetupDatabase(73125, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var artist = await dbContext.PlexMusicArtists.SingleAsync(CancellationToken);
        var data = await dbContext.PlexMusicTrackData.SingleAsync(CancellationToken);
        var brazilianPortuguese = new StreamLanguage { LanguageCode = "por", LanguageTag = "pt-br" };
        var latinSpanish = new StreamLanguage { LanguageCode = "spa", LanguageTag = "es-419" };
        dbContext.StreamLanguages.AddRange(brazilianPortuguese, latinSpanish);
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.PlexMusicTrackDataStreams.AddRange(
            new PlexMusicTrackDataStream
            {
                PlexApiStreamId = 1,
                MediaDataId = data.Id,
                StreamType = StreamType.Audio,
                LanguageId = brazilianPortuguese.Id,
            },
            new PlexMusicTrackDataStream
            {
                PlexApiStreamId = 2,
                MediaDataId = data.Id,
                StreamType = StreamType.Lyrics,
                LanguageId = latinSpanish.Id,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = artist.PlexLibraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                AudioLanguage = "pt-br",
                LyricsLanguage = "es-419",
                Parameters = new FlexQueryParameters { Page = 1, PageSize = 10 },
            }
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.MusicArtist
                        && c.PlexLibraryId == artist.PlexLibraryId
                        && c.Items.Count == 1
                        && c.Items.Single().Id == artist.Id
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([artist.Id]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldMatchAudioAndLyricsLanguagesOnTheSameTrackDataVersion()
    {
        // Arrange
        await SetupDatabase(73122, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var artist = await dbContext.PlexMusicArtists.SingleAsync(CancellationToken);
        var track = await dbContext.PlexMusicTracks.SingleAsync(CancellationToken);
        var data = await dbContext.PlexMusicTrackData.SingleAsync(CancellationToken);
        var en = new StreamLanguage { LanguageCode = "eng", LanguageTag = "en" };
        var fr = new StreamLanguage { LanguageCode = "fra", LanguageTag = "fr" };
        var enTagAlias = new StreamLanguage { LanguageCode = "", LanguageTag = "en" };
        dbContext.StreamLanguages.AddRange(en, fr, enTagAlias);
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.PlexMusicTrackDataStreams.AddRange(
            new PlexMusicTrackDataStream
            {
                PlexApiStreamId = 1,
                MediaDataId = data.Id,
                StreamType = StreamType.Audio,
                LanguageId = en.Id,
            },
            new PlexMusicTrackDataStream
            {
                PlexApiStreamId = 2,
                MediaDataId = data.Id,
                StreamType = StreamType.Lyrics,
                LanguageId = fr.Id,
            }
        );
        var secondData = FakeData.GetPlexMusicTrackMediaData(new Seed(73124)).Generate();
        secondData.PlexTrackId = track.Id;
        secondData.PlexLibraryId = data.PlexLibraryId;
        secondData.PlexServerId = data.PlexServerId;
        dbContext.PlexMusicTrackData.Add(secondData);
        await dbContext.SaveChangesAsync(CancellationToken);
        var secondDataId = secondData.Id;
        dbContext.PlexMusicTrackDataStreams.AddRange(
            new PlexMusicTrackDataStream
            {
                PlexApiStreamId = 3,
                MediaDataId = secondDataId,
                StreamType = StreamType.Audio,
                LanguageId = fr.Id,
            },
            new PlexMusicTrackDataStream
            {
                PlexApiStreamId = 4,
                MediaDataId = secondDataId,
                StreamType = StreamType.Lyrics,
                LanguageId = enTagAlias.Id,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = artist.PlexLibraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                AudioLanguage = "en",
                LyricsLanguage = "en",
                Parameters = new FlexQueryParameters { Page = 1, PageSize = 10 },
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(0);
        result.Value.Items.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public void ShouldRejectVideoQualitySort_WhenOnlyVideoQualitySortIsRequestedForMusic()
    {
        // Arrange
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = 1,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = 1,
                    PageSize = 2,
                    Sort = "videoQuality:desc",
                },
            }
        );

        // Act
        var result = new GetMusicArtistMediaByTypeCommandValidator().Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Select(error => error.PropertyName).ShouldBe(["Filter.Parameters.Sort"]);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldPropagateMusicProjectionErrorsWithoutReturningAPage(
        bool compareBeforePaging,
        bool cancelled
    )
    {
        // Arrange
        await SetupDatabase(87502, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 2;
        });
        var db = IDbContext;
        var libraryId = await db.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var artists = await db.PlexMusicArtists.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        artists.Count.ShouldBe(2);
        artists[0].Duration = 200;
        artists[1].Duration = 100;
        await db.SaveChangesAsync(CancellationToken);
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                ComparisonState = compareBeforePaging ? PlexMediaComparisonState.Owned : null,
                Parameters = new FlexQueryParameters
                {
                    Page = 2,
                    PageSize = 1,
                    Sort = "Duration:asc",
                },
            }
        );
        int[] expectedIds = compareBeforePaging ? [artists[1].Id, artists[0].Id] : [artists[0].Id];
        var failure = cancelled
            ? ResultExtensions.TaskIsCancelled("Music projection")
            : Result.Fail(new Error("Music projection failed").WithMetadata("LibraryId", libraryId));
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.MusicArtist
                        && c.PlexLibraryId == libraryId
                        && c.Items.Select(item => item.Id).SequenceEqual(expectedIds)
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(failure)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(command);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBe(cancelled);
        result.Errors.ShouldHaveSingleItem().ShouldBeSameAs(failure.Errors.Single());
        result.ValueOrDefault.ShouldBeNull();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldFilterBeforePagingAndCountOnlyMatches_WhenMusicComparisonStateIsRequested()
    {
        // Arrange
        await SetupDatabase(87501, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 4;
        });
        var dbContext = IDbContext;
        var libraryId = await dbContext.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var artists = await dbContext.PlexMusicArtists.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        artists.Count.ShouldBe(4);
        for (var i = 0; i < artists.Count; i++)
        {
            artists[i].Duration = (i + 1) * 100;
            artists[i].MediaSize = (i + 1) * 100L;
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        var filter = new MediaQueryFilter
        {
            MediaType = PlexMediaType.MusicArtist,
            PlexLibraryId = libraryId,
            FilterOfflineMedia = false,
            FilterOwnedMedia = false,
            ComparisonState = PlexMediaComparisonState.Partial,
            Parameters = new FlexQueryParameters
            {
                Page = 2,
                PageSize = 1,
                Sort = "Duration:asc,comparisonState:desc",
            },
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.MusicArtist
                        && c.PlexLibraryId == libraryId
                        && c.Items.Count == artists.Count
                        && c.Items.Select(item => item.Id).ToHashSet().SetEquals(artists.Select(item => item.Id))
                    ),
                    CancellationToken
                )
            )
            .Callback<ICommand<Result>, CancellationToken>(
                (command, _) =>
                {
                    foreach (var item in ((ApplyComparisonStateCommand)command).Items)
                        item.SetComparisonState(
                            item.Id == artists[1].Id || item.Id == artists[3].Id
                                ? PlexMediaComparisonState.Partial
                                : PlexMediaComparisonState.Owned
                        );
                }
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<PagedMediaQueryResult>(new GetMusicArtistMediaByTypeCommand(filter));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        (result.Value.TotalCount, result.Value.MediaCount, result.Value.Page, result.Value.PageSize).ShouldBe(
            (2, 2, 2, 1)
        );
        (result.Value.MediaSize, result.Value.TotalMediaSize).ShouldBe((600L, 600L));
        result
            .Value.Items.Select(x => (x.Id, x.SortIndex, x.ComparisonId))
            .ShouldBe(new[] { (artists[3].Id, 2, PlexMediaComparisonState.Partial.ToComparisonId()) });
        result.Value.NavigationIndexes.Select(x => (x.Label, x.Index)).ShouldBe(new[] { ("0–10 min", 0) });
        result.Value.Qualities.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(PlexMediaComparisonState.NotCompared, true)]
    [Arguments(PlexMediaComparisonState.Pending, true)]
    [Arguments(PlexMediaComparisonState.Owned, true)]
    [Arguments(PlexMediaComparisonState.Missing, true)]
    [Arguments(PlexMediaComparisonState.Partial, true)]
    [Arguments(PlexMediaComparisonState.HigherQuality, false)]
    [Arguments(PlexMediaComparisonState.PartialAndHigherQuality, false)]
    public void ShouldRejectOnlyUnsupportedMusicStates_WhenValidatingCanonicalLookup(
        PlexMediaComparisonState state,
        bool valid
    )
    {
        // Arrange
        var command = new GetMusicArtistMediaByTypeCommand(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = 1,
                ComparisonState = state,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters(),
            }
        );

        // Act
        var result = new GetMusicArtistMediaByTypeCommandValidator().Validate(command);

        // Assert
        result.IsValid.ShouldBe(valid);
        result.Errors.Select(x => x.PropertyName).ShouldBe(valid ? [] : new[] { "Filter.ComparisonState" });
    }

    private async Task<(int LibraryId, List<PlexMusicArtist> Artists)> ArrangeAudioQualityArtistsAsync(
        int seed,
        params (string Title, int SortIndex, AudioQuality[] Qualities)[] values
    )
    {
        await SetupDatabase(seed, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = values.Length;
            config.MusicAlbumCount = 0;
        });
        var dbContext = IDbContext;
        var libraryId = await dbContext.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var artists = await dbContext.PlexMusicArtists.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        for (var index = 0; index < artists.Count; index++)
        {
            artists[index].Title = values[index].Title;
            dbContext.Entry(artists[index]).Property(nameof(BasePlexMedia.SortIndex)).CurrentValue = values[
                index
            ].SortIndex;
            dbContext.Entry(artists[index]).Property(nameof(BasePlexMedia.SearchTitle)).CurrentValue = values[
                index
            ].Title;
            var artistId = artists[index].Id;
            dbContext.PlexMusicArtistMediaQualities.AddRange(
                values[index]
                    .Qualities.Select(quality => new PlexMusicArtistMediaQuality
                    {
                        PlexLibraryId = libraryId,
                        PlexMusicArtistId = artistId,
                        AudioQuality = quality,
                    })
            );
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.ClearChangeTracker();
        return (libraryId, artists);
    }

    private static GetMusicArtistMediaByTypeCommand CreateAudioQualityCommand(
        int libraryId,
        int page,
        string sort,
        string? filter = null
    ) =>
        new(
            new MediaQueryFilter
            {
                MediaType = PlexMediaType.MusicArtist,
                PlexLibraryId = libraryId,
                FilterOfflineMedia = false,
                FilterOwnedMedia = false,
                Parameters = new FlexQueryParameters
                {
                    Page = page,
                    PageSize = 2,
                    Filter = filter,
                    Sort = sort,
                },
            }
        );
}
