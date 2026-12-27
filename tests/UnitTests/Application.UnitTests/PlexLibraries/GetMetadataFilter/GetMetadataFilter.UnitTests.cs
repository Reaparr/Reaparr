namespace Reaparr.Application.UnitTests;

public class GetMetadataFilterUnitTests
    : BaseEndpointUnitTest<GetMetadataFilter, GetMetadataFilterRequest, ResultDTO<PlexMediaFilterMetadataDTO>>
{
    [Test]
    [Arguments(PlexMediaType.Movie, false, PlexMediaType.None)]
    [Arguments(PlexMediaType.Movie, false, PlexMediaType.Movie)]
    [Arguments(PlexMediaType.Movie, true, PlexMediaType.Movie)]
    [Arguments(PlexMediaType.OtherVideos, false, PlexMediaType.None)]
    [Arguments(PlexMediaType.OtherVideos, false, PlexMediaType.OtherVideos)]
    [Arguments(PlexMediaType.OtherVideos, true, PlexMediaType.OtherVideos)]
    public async Task ShouldReturnOnlyScopedDistinctQualities_WhenBrowsingMetadata(
        PlexMediaType mediaType,
        bool allLibraries,
        PlexMediaType requestedType
    )
    {
        // Arrange
        await SetupDatabase(8238, cfg =>
        {
            cfg.PlexMovieLibraryCount = 2;
            cfg.PlexOtherVideoLibraryCount = 2;
            cfg.MovieCount = 2;
            cfg.OtherVideoCount = 2;
        });
        var dbContext = IDbContext;
        var libraryIds = await dbContext
            .PlexLibraries.Where(x => x.Type == mediaType)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);
        libraryIds.Count.ShouldBe(2);
        var targetId = libraryIds[0];
        await dbContext.PlexMovieData.ExecuteUpdateAsync(
            x =>
                x.SetProperty(
                    y => y.VideoQuality,
                    y =>
                        mediaType == PlexMediaType.Movie
                            ? (y.PlexLibraryId == targetId ? VideoQuality.FullHD : VideoQuality.UHD_4K)
                            : VideoQuality.SD
                ),
            CancellationToken
        );
        await dbContext.PlexOtherVideoData.ExecuteUpdateAsync(
            x =>
                x.SetProperty(
                    y => y.VideoQuality,
                    y =>
                        mediaType == PlexMediaType.OtherVideos
                            ? (y.PlexLibraryId == targetId ? VideoQuality.FullHD : VideoQuality.UHD_4K)
                            : VideoQuality.SD
                ),
            CancellationToken
        );
        var request = new GetMetadataFilterRequest
        {
            PlexLibraryId = allLibraries ? 0 : targetId,
            MediaType = requestedType,
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        response
            .Value.ShouldNotBeNull()
            .Qualities.Order()
            .ShouldBe(
                allLibraries
                    ? new[] { VideoQuality.FullHD.ToId(), VideoQuality.UHD_4K.ToId() }.Order()
                    : new[] { VideoQuality.FullHD.ToId() }
            );
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldReturnDistinctCanonicalLanguagesInScope_WhenUsingCodesAndTagFallbacks(
        PlexMediaType mediaType
    )
    {
        // Arrange
        await SetupDatabase(8260 + (int)mediaType, config =>
            MetadataScopeTestFixture.ConfigureVideoSeed(config, mediaType, 2)
        );
        var dbContext = IDbContext;
        var libraries = await dbContext
            .PlexLibraries.IgnoreQueryFilters()
            .Where(x => x.Type == mediaType)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        var languageRows = new[]
        {
            new StreamLanguage { LanguageCode = "eng", LanguageTag = "en" },
            new StreamLanguage { LanguageCode = "und", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "", LanguageTag = "fr" },
            new StreamLanguage { LanguageCode = "", LanguageTag = "" },
            new StreamLanguage { LanguageCode = "und", LanguageTag = "und" },
            new StreamLanguage { LanguageCode = "deu", LanguageTag = "de" },
            new StreamLanguage { LanguageCode = "nld", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "dut", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "por", LanguageTag = "pt-br" },
            new StreamLanguage { LanguageCode = "", LanguageTag = "pt-br" },
            new StreamLanguage { LanguageCode = "spa", LanguageTag = "es-419" },
        };
        dbContext.StreamLanguages.AddRange(languageRows);
        await dbContext.SaveChangesAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var firstId = await GetMediaDataIdAsync(dbContext, mediaType, libraries[0].Id, CancellationToken);
        var secondId = await GetMediaDataIdAsync(dbContext, mediaType, libraries[1].Id, CancellationToken);
        AddStream(firstId, 1, StreamType.Audio, languageRows[0]);
        AddStream(firstId, 2, StreamType.Audio, languageRows[0]);
        AddStream(firstId, 3, StreamType.Audio, languageRows[1]);
        AddStream(firstId, 4, StreamType.Subtitle, languageRows[2]);
        AddStream(firstId, 5, StreamType.Audio, languageRows[3]);
        AddStream(firstId, 6, StreamType.Subtitle, languageRows[4]);
        AddStream(firstId, 8, StreamType.Audio, languageRows[6]);
        AddStream(firstId, 9, StreamType.Audio, languageRows[7]);
        AddStream(firstId, 10, StreamType.Audio, languageRows[8]);
        AddStream(firstId, 11, StreamType.Audio, languageRows[9]);
        AddStream(firstId, 12, StreamType.Audio, languageRows[10]);
        AddStream(firstId, 13, StreamType.Subtitle, languageRows[9]);
        AddStream(firstId, 14, StreamType.Subtitle, languageRows[10]);
        AddStream(secondId, 7, StreamType.Audio, languageRows[5]);

        void AddStream(int partId, int streamId, StreamType type, StreamLanguage language)
        {
            switch (mediaType)
            {
                case PlexMediaType.Movie:
                    dbContext.PlexMovieDataStreams.Add(
                        new PlexMovieDataStream
                        {
                            StreamType = type,
                            MediaDataId = partId,
                            PlexApiStreamId = streamId,
                            LanguageId = language.Id,
                        }
                    );
                    break;
                case PlexMediaType.TvShow:
                    dbContext.PlexTvShowEpisodeDataStreams.Add(
                        new PlexTvShowEpisodeDataStream
                        {
                            StreamType = type,
                            MediaDataId = partId,
                            PlexApiStreamId = streamId,
                            LanguageId = language.Id,
                        }
                    );
                    break;
                case PlexMediaType.OtherVideos:
                    dbContext.PlexOtherVideoDataStreams.Add(
                        new PlexOtherVideoDataStream
                        {
                            StreamType = type,
                            MediaDataId = partId,
                            PlexApiStreamId = streamId,
                            LanguageId = language.Id,
                        }
                    );
                    break;
            }
        }
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var directResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { PlexLibraryId = libraries[0].Id, MediaType = mediaType }
        );
        var allResult = await TestEndpointHandleAsync(new GetMetadataFilterRequest { MediaType = mediaType });

        // Assert
        directResult.IsValid.ShouldBeTrue();
        directResult.StatusCode.ShouldBe(200);
        var directResponse = directResult.Response.ShouldNotBeNull();
        directResponse.IsSuccess.ShouldBeTrue();
        directResponse.Errors.Count.ShouldBe(0);
        var direct = directResponse.Value.ShouldNotBeNull();
        direct.AudioLanguages.ShouldBe(["eng", "es-419", "nld", "pt-br"]);
        direct.SubtitleLanguages.ShouldBe(["es-419", "fra", "pt-br"]);
        direct.LanguageEquivalents["nld"].ShouldBe(["nld", "nl", "dut"]);
        direct.LanguageEquivalents["pt-br"].ShouldBe(["pt-br"]);
        direct.LanguageEquivalents["es-419"].ShouldBe(["es-419"]);
        allResult.IsValid.ShouldBeTrue();
        allResult.StatusCode.ShouldBe(200);
        var allResponse = allResult.Response.ShouldNotBeNull();
        allResponse.IsSuccess.ShouldBeTrue();
        allResponse.Errors.Count.ShouldBe(0);
        var all = allResponse.Value.ShouldNotBeNull();
        all.AudioLanguages.ShouldBe(["deu", "eng", "es-419", "nld", "pt-br"]);
        all.SubtitleLanguages.ShouldBe(["es-419", "fra", "pt-br"]);
        all.LanguageEquivalents["nld"].ShouldBe(["nld", "nl", "dut"]);
        all.LanguageEquivalents["pt-br"].ShouldBe(["pt-br"]);
        all.LanguageEquivalents.Keys.Order()
            .ShouldBe(all.AudioLanguages.Concat(all.SubtitleLanguages).Distinct().Order());

        var fixture = new MetadataScopeTestFixture(dbContext, CancellationToken);
        await fixture.DisableLibraryAsync(libraries[0]);
        var disabledResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { PlexLibraryId = libraries[0].Id, MediaType = mediaType }
        );
        disabledResult.IsValid.ShouldBeTrue();
        disabledResult.StatusCode.ShouldBe(200);
        var disabledResponse = disabledResult.Response.ShouldNotBeNull();
        disabledResponse.IsSuccess.ShouldBeTrue();
        disabledResponse.Errors.Count.ShouldBe(0);
        var disabled = disabledResponse.Value.ShouldNotBeNull();
        disabled.AudioLanguages.ShouldBeEmpty();
        disabled.SubtitleLanguages.ShouldBeEmpty();
        disabled.LanguageEquivalents.ShouldBeEmpty();

        var remaining = await TestEndpointHandleAsync(new GetMetadataFilterRequest { MediaType = mediaType });
        var options = remaining.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        options.AudioLanguages.ShouldBe(["deu"]);
        options.SubtitleLanguages.ShouldBeEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldSkipActorIdsWithoutLosingOtherFilterOptions_WhenExcludeRolesIsTrue(bool allLibraries)
    {
        // Arrange
        await SetupDatabase(8257, config =>
            MetadataScopeTestFixture.ConfigureVideoSeed(config, PlexMediaType.Movie, 1)
        );
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.ToListAsync(CancellationToken);
        var rows = await new MetadataScopeTestFixture(dbContext, CancellationToken).AddVideoMetadataAsync(
            libraries,
            "deferred"
        );
        var request = new GetMetadataFilterRequest
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = allLibraries ? 0 : libraries.Single().Id,
            ExcludeRoles = true,
        };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var options = response.Value.ShouldNotBeNull();
        options.Roles.ShouldBeEmpty();
        options.Genres.ShouldBe([rows.Genres[0].Id]);
        options.Countries.ShouldBe([rows.Countries[0].Id]);
    }

    [Test]
    public async Task ShouldReturnEmptyLanguageLists_WhenBrowsingUnsupportedMediaType()
    {
        // Arrange
        await SetupDatabase(8265, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
        });

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { PlexLibraryId = 0, MediaType = PlexMediaType.MusicArtist }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var metadata = response.Value.ShouldNotBeNull();
        metadata.AudioLanguages.ShouldBeEmpty();
        metadata.SubtitleLanguages.ShouldBeEmpty();
        metadata.LyricsLanguages.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldReturnDistinctArtistAudioAndLyricsLanguagesInScope_WhenBrowsingMusicMetadata()
    {
        // Arrange
        await SetupDatabase(8266, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
        });
        var dbContext = IDbContext;
        var languages = new[]
        {
            new StreamLanguage { LanguageCode = "eng", LanguageTag = "en" },
            new StreamLanguage { LanguageCode = "und", LanguageTag = "nl" },
            new StreamLanguage { LanguageCode = "", LanguageTag = "fr" },
            new StreamLanguage { LanguageCode = "", LanguageTag = "" },
            new StreamLanguage { LanguageCode = "und", LanguageTag = "und" },
            new StreamLanguage { LanguageCode = "deu", LanguageTag = "de" },
            new StreamLanguage { LanguageCode = "por", LanguageTag = "pt-br" },
            new StreamLanguage { LanguageCode = "", LanguageTag = "pt-br" },
            new StreamLanguage { LanguageCode = "spa", LanguageTag = "es-419" },
        };
        dbContext.StreamLanguages.AddRange(languages);
        await dbContext.SaveChangesAsync(CancellationToken);
        var mediaData = await dbContext.PlexMusicTrackData.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        mediaData.Count.ShouldBe(2);
        dbContext.PlexMusicTrackDataStreams.AddRange(
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 1,
                LanguageId = languages[0].Id,
                StreamType = StreamType.Audio,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 2,
                LanguageId = languages[0].Id,
                StreamType = StreamType.Audio,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 3,
                LanguageId = languages[1].Id,
                StreamType = StreamType.Audio,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 4,
                LanguageId = languages[2].Id,
                StreamType = StreamType.Lyrics,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 5,
                LanguageId = languages[3].Id,
                StreamType = StreamType.Lyrics,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 6,
                LanguageId = languages[4].Id,
                StreamType = StreamType.Lyrics,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 7,
                LanguageId = languages[2].Id,
                StreamType = StreamType.Subtitle,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[1].Id,
                PlexApiStreamId = 8,
                LanguageId = languages[5].Id,
                StreamType = StreamType.Audio,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[1].Id,
                PlexApiStreamId = 9,
                LanguageId = languages[5].Id,
                StreamType = StreamType.Lyrics,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 10,
                LanguageId = languages[6].Id,
                StreamType = StreamType.Audio,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 11,
                LanguageId = languages[7].Id,
                StreamType = StreamType.Lyrics,
            },
            new PlexMusicTrackDataStream
            {
                MediaDataId = mediaData[0].Id,
                PlexApiStreamId = 12,
                LanguageId = languages[8].Id,
                StreamType = StreamType.Lyrics,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var directResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest
            {
                PlexLibraryId = mediaData[0].PlexLibraryId,
                MediaType = PlexMediaType.MusicArtist,
            }
        );
        var directResultAllScopes = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest
            {
                PlexLibraryId = mediaData[1].PlexLibraryId,
                MediaType = PlexMediaType.MusicArtist,
            }
        );
        var allResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { MediaType = PlexMediaType.MusicArtist }
        );

        // Assert
        directResult.IsValid.ShouldBeTrue();
        directResult.StatusCode.ShouldBe(200);
        var directResponse = directResult.Response.ShouldNotBeNull();
        directResponse.IsSuccess.ShouldBeTrue();
        directResponse.Errors.Count.ShouldBe(0);
        var direct = directResponse.Value.ShouldNotBeNull();
        direct.AudioLanguages.ShouldBe(["eng", "nld", "pt-br"]);
        direct.SubtitleLanguages.ShouldBeEmpty();
        direct.LyricsLanguages.ShouldBe(["es-419", "fra", "pt-br", "und"]);
        directResultAllScopes.IsValid.ShouldBeTrue();
        directResultAllScopes.StatusCode.ShouldBe(200);
        var directAllScopes = directResultAllScopes.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        directAllScopes.AudioLanguages.ShouldBe(["deu"]);
        directAllScopes.SubtitleLanguages.ShouldBeEmpty();
        directAllScopes.LyricsLanguages.ShouldBe(["deu"]);
        allResult.IsValid.ShouldBeTrue();
        allResult.StatusCode.ShouldBe(200);
        var allResponse = allResult.Response.ShouldNotBeNull();
        allResponse.IsSuccess.ShouldBeTrue();
        allResponse.Errors.Count.ShouldBe(0);
        var all = allResponse.Value.ShouldNotBeNull();
        all.AudioLanguages.ShouldBe(["deu", "eng", "nld", "pt-br"]);
        all.SubtitleLanguages.ShouldBeEmpty();
        all.LyricsLanguages.ShouldBe(["deu", "es-419", "fra", "pt-br", "und"]);
    }

    private static async Task<int> GetMediaDataIdAsync(
        IReaparrDbContext dbContext,
        PlexMediaType mediaType,
        int libraryId,
        CancellationToken cancellationToken
    ) =>
        mediaType switch
        {
            PlexMediaType.Movie => await dbContext
                .PlexMovieData.Where(x => x.PlexLibraryId == libraryId)
                .Select(x => x.Id)
                .FirstAsync(cancellationToken),
            PlexMediaType.TvShow => await dbContext
                .PlexTvShowEpisodeData.Where(x => x.PlexLibraryId == libraryId)
                .Select(x => x.Id)
                .FirstAsync(cancellationToken),
            PlexMediaType.OtherVideos => await dbContext
                .PlexOtherVideoData.Where(x => x.PlexLibraryId == libraryId)
                .Select(x => x.Id)
                .FirstAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(mediaType)),
        };

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepAudioAndVideoGenreIdsScoped_WhenNamesAndIdsOverlap(bool omitMediaType)
    {
        // Arrange
        await SetupDatabase(8239, cfg =>
        {
            cfg.PlexMovieLibraryCount = 1;
            cfg.PlexMusicLibraryCount = 1;
        });
        var dbContext = IDbContext;
        var videoLibrary = await dbContext.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.Movie,
            CancellationToken
        );
        var audioLibrary = await dbContext.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.MusicArtist,
            CancellationToken
        );
        var videoGenre = new PlexGenreVideo
        {
            Name = "Shared",
            Key = "shared",
            Type = PlexGenreType.Drama,
        };
        var audioGenre = new PlexGenreAudio { Name = "Shared", Key = "shared" };
        dbContext.PlexGenresVideo.Add(videoGenre);
        dbContext.PlexGenresAudio.Add(audioGenre);
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.PlexLibraryGenresVideo.Add(new PlexLibraryGenresVideo(videoLibrary.Id, videoGenre.Id));
        dbContext.PlexLibraryGenresAudio.Add(new PlexLibraryGenresAudio(audioLibrary.Id, audioGenre.Id));
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var videoResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest
            {
                PlexLibraryId = videoLibrary.Id,
                MediaType = omitMediaType ? PlexMediaType.None : PlexMediaType.Movie,
            }
        );
        var audioResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest
            {
                PlexLibraryId = audioLibrary.Id,
                MediaType = omitMediaType ? PlexMediaType.None : PlexMediaType.MusicArtist,
            }
        );

        // Assert
        videoResult.IsValid.ShouldBeTrue();
        videoResult.StatusCode.ShouldBe(200);
        var videoResponse = videoResult.Response.ShouldNotBeNull();
        videoResponse.IsSuccess.ShouldBeTrue();
        videoResponse.Errors.Count.ShouldBe(0);
        videoResponse.Value.ShouldNotBeNull().Genres.ShouldBe([videoGenre.Id]);
        audioResult.IsValid.ShouldBeTrue();
        audioResult.StatusCode.ShouldBe(200);
        var audioResponse = audioResult.Response.ShouldNotBeNull();
        audioResponse.IsSuccess.ShouldBeTrue();
        audioResponse.Errors.Count.ShouldBe(0);
        audioResponse.Value.ShouldNotBeNull().Genres.ShouldBe([audioGenre.Id]);
        videoGenre.Id.ShouldBe(audioGenre.Id);
    }

    [Test]
    [Arguments(PlexMediaType.Movie, 8250)]
    [Arguments(PlexMediaType.TvShow, 8251)]
    [Arguments(PlexMediaType.OtherVideos, 8252)]
    public async Task ShouldReturnFilterIdsOnlyFromAllowedLibraries_WhenAllLibrariesAreRequested(
        PlexMediaType mediaType,
        int seed
    )
    {
        // Arrange
        await SetupDatabase(seed, config => MetadataScopeTestFixture.ConfigureVideoSeed(config, mediaType, 4));
        var dbContext = IDbContext;
        var fixture = new MetadataScopeTestFixture(dbContext, CancellationToken);
        var libraries = await dbContext
            .PlexLibraries.IgnoreQueryFilters()
            .Where(x => x.Type == mediaType)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(4);
        var rows = await fixture.AddVideoMetadataAsync(libraries, "filter-scope");
        await fixture.SetVideoQualitiesAsync(
            mediaType,
            libraries,
            [VideoQuality.FullHD, VideoQuality.SD, VideoQuality.UHD_4K, VideoQuality.QHD]
        );
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        await fixture.RevokeAndDisableLibrariesAsync(account, libraries[1], libraries[2], libraries[3]);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { PlexLibraryId = 0, MediaType = mediaType }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var filterMetadata = response.Value.ShouldNotBeNull();
        filterMetadata.Roles.ShouldBe([rows.Actors[0].Id]);
        filterMetadata.Countries.ShouldBe([rows.Countries[0].Id]);
        filterMetadata.Genres.ShouldBe([rows.Genres[0].Id]);
        filterMetadata.Qualities.ShouldBe([VideoQuality.FullHD.ToId()]);
    }

    [Test]
    public async Task ShouldUseAudioGenresFromAllowedLibraries_WhenAllLibrariesAreRequested()
    {
        // Arrange
        await SetupDatabase(8253, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
        });
        var dbContext = IDbContext;
        var fixture = new MetadataScopeTestFixture(dbContext, CancellationToken);
        var libraries = await dbContext
            .PlexLibraries.Where(x => x.Type == PlexMediaType.MusicArtist)
            .OrderBy(x => x.PlexServerId)
            .ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var audioGenres = await fixture.AddAudioGenresAsync(libraries, "filter-audio");
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        await fixture.RevokeLibraryAccessAsync(account, libraries[1]);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { PlexLibraryId = 0, MediaType = PlexMediaType.MusicArtist }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var filterMetadata = response.Value.ShouldNotBeNull();
        filterMetadata.Roles.ShouldBeEmpty();
        filterMetadata.Countries.ShouldBeEmpty();
        filterMetadata.Genres.ShouldBe([audioGenres[0].Id]);
        filterMetadata.Qualities.ShouldBeEmpty();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ShouldApplyOwnedAndOfflineFlagsToAllLibraryFilterMetadata(
        bool filterOwnedMedia,
        bool filterOfflineMedia
    )
    {
        // Arrange
        await SetupDatabase(8254, config =>
            MetadataScopeTestFixture.ConfigureVideoSeed(config, PlexMediaType.Movie, 3)
        );
        var dbContext = IDbContext;
        var fixture = new MetadataScopeTestFixture(dbContext, CancellationToken);
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(3);
        var rows = await fixture.AddVideoMetadataAsync(libraries, "filter-flag");
        await fixture.SetVideoQualitiesAsync(
            PlexMediaType.Movie,
            libraries,
            [VideoQuality.FullHD, VideoQuality.FullHD, VideoQuality.FullHD]
        );
        var account = await dbContext.PlexAccounts.SingleAsync(CancellationToken);
        var accountServers = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == account.Id)
            .ToListAsync(CancellationToken);
        var accountLibraries = await dbContext
            .PlexAccountLibraries.Where(x => x.PlexAccountId == account.Id)
            .ToListAsync(CancellationToken);
        accountServers.Count.ShouldBe(3);
        accountLibraries.Count.ShouldBe(3);
        await fixture.ConfigureOwnedOfflineLibrariesAsync(account, libraries);
        var codes = new[] { "deu", "eng", "nld" };
        var languages = codes.Select(code => new StreamLanguage { LanguageCode = code, LanguageTag = code }).ToList();
        dbContext.StreamLanguages.AddRange(languages);
        await dbContext.SaveChangesAsync(CancellationToken);
        for (var i = 0; i < libraries.Count; i++)
        {
            var partId = await GetMediaDataIdAsync(dbContext, PlexMediaType.Movie, libraries[i].Id, CancellationToken);
            foreach (var type in new[] { StreamType.Audio, StreamType.Subtitle })
                dbContext.PlexMovieDataStreams.Add(
                    new PlexMovieDataStream
                    {
                        MediaDataId = partId,
                        PlexApiStreamId = (int)type,
                        LanguageId = languages[i].Id,
                        StreamType = type,
                    }
                );
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedIndexes = (filterOwnedMedia, filterOfflineMedia) switch
        {
            (false, false) => new[] { 0, 1, 2 },
            (true, false) => new[] { 1, 2 },
            (false, true) => new[] { 0, 1 },
            (true, true) => new[] { 1 },
        };

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest
            {
                PlexLibraryId = 0,
                MediaType = PlexMediaType.Movie,
                FilterOwnedMedia = filterOwnedMedia,
                FilterOfflineMedia = filterOfflineMedia,
            }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var filterMetadata = response.Value.ShouldNotBeNull();
        filterMetadata.Roles.Order().ShouldBe(expectedIndexes.Select(index => rows.Actors[index].Id).Order());
        filterMetadata.Countries.Order().ShouldBe(expectedIndexes.Select(index => rows.Countries[index].Id).Order());
        filterMetadata.Genres.Order().ShouldBe(expectedIndexes.Select(index => rows.Genres[index].Id).Order());
        filterMetadata.Qualities.ShouldBe([VideoQuality.FullHD.ToId()]);
        filterMetadata.AudioLanguages.ShouldBe(expectedIndexes.Select(index => codes[index]));
        filterMetadata.SubtitleLanguages.ShouldBe(expectedIndexes.Select(index => codes[index]));
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldOfferOnlySelectableQualityIds_WhenResolutionIsMissing(PlexMediaType mediaType)
    {
        // Arrange
        await SetupDatabase(8258, config => MetadataScopeTestFixture.ConfigureVideoSeed(config, mediaType, 4));
        var context = IDbContext;
        var libraries = await context.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(4);
        await new MetadataScopeTestFixture(context, CancellationToken).SetVideoQualitiesAsync(
            mediaType,
            libraries,
            [VideoQuality.FullHD, VideoQuality.Unknown, VideoQuality.None, VideoQuality.FullHD]
        );

        foreach (var libraryId in new[] { 0, libraries[1].Id, libraries[2].Id })
        {
            // Act
            var result = await TestEndpointHandleAsync(
                new GetMetadataFilterRequest { PlexLibraryId = libraryId, MediaType = mediaType }
            );

            // Assert
            result.IsValid.ShouldBeTrue();
            result.StatusCode.ShouldBe(200);
            var response = result.Response.ShouldNotBeNull();
            response.IsSuccess.ShouldBeTrue();
            response.Errors.Count.ShouldBe(0);
            response.Value.ShouldNotBeNull().Qualities.ShouldBe(libraryId == 0 ? new[] { 7 } : []);
        }
    }

    [Test]
    public async Task ShouldHideDirectFilters_WhenOnlyTheParentServerIsDisabled()
    {
        // Arrange
        await SetupDatabase(8259, config =>
            MetadataScopeTestFixture.ConfigureVideoSeed(config, PlexMediaType.Movie, 1)
        );
        var context = IDbContext;
        var library = await context.PlexLibraries.SingleAsync(CancellationToken);
        library.IsEnabled.ShouldBeTrue();
        var fixture = new MetadataScopeTestFixture(context, CancellationToken);
        await fixture.AddVideoMetadataAsync([library], "disabled-parent");
        await fixture.SetVideoQualitiesAsync(PlexMediaType.Movie, [library], [VideoQuality.FullHD]);
        (
            await context.PlexServers.ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest { PlexLibraryId = library.Id, MediaType = PlexMediaType.Movie }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        var response = result.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var filters = response.Value.ShouldNotBeNull();
        filters.Roles.ShouldBeEmpty();
        filters.Countries.ShouldBeEmpty();
        filters.Genres.ShouldBeEmpty();
        filters.Qualities.ShouldBeEmpty();
        filters.AudioLanguages.ShouldBeEmpty();
        filters.SubtitleLanguages.ShouldBeEmpty();
        filters.LyricsLanguages.ShouldBeEmpty();
        filters.LanguageEquivalents.ShouldBeEmpty();
    }

    [Test]
    public async Task ShouldKeepDirectLibraryFilterMetadata_WhenScopeFlagsAreSet()
    {
        // Arrange
        await SetupDatabase(8255, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 2;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.PlexServerId).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var targetLibrary = libraries[0];
        await dbContext.PlexMovieData.ExecuteUpdateAsync(
            x =>
                x.SetProperty(
                    y => y.VideoQuality,
                    y => y.PlexLibraryId == targetLibrary.Id ? VideoQuality.FullHD : VideoQuality.UHD_4K
                ),
            CancellationToken
        );
        var accountId = await dbContext.PlexAccounts.Select(x => x.Id).SingleAsync(CancellationToken);
        var targetAccountServer = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == accountId && x.PlexServerId == targetLibrary.PlexServerId)
            .AsTracking()
            .SingleAsync(CancellationToken);
        targetAccountServer.IsServerOwned = true;
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GetMetadataFilterRequest
            {
                PlexLibraryId = targetLibrary.Id,
                MediaType = PlexMediaType.Movie,
                FilterOwnedMedia = true,
                FilterOfflineMedia = true,
            }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        var response = endpointResult.Response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        response.Value.ShouldNotBeNull().Qualities.ShouldBe([VideoQuality.FullHD.ToId()]);
    }
}
