namespace Reaparr.Application.UnitTests;

public class GetAllMediaByTypeEndpointUnitTests
    : BaseEndpointUnitTest<GetAllMediaByTypeEndpoint, GetAllMediaByTypeRequest, PlexMediaStatisticsDTO>
{
    [Test]
    [Arguments(PlexMediaType.PhotoImage, null, null, nameof(GetAllMediaByTypeRequest.MediaType))]
    [Arguments(PlexMediaType.PhotoAlbum, null, 7, nameof(GetAllMediaByTypeRequest.QualityId))]
    [Arguments(PlexMediaType.MusicArtist, null, 7, nameof(GetAllMediaByTypeRequest.QualityId))]
    [Arguments(PlexMediaType.Movie, "unknown:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(PlexMediaType.Movie, "id:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(PlexMediaType.Movie, "title:asc,id:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(PlexMediaType.Movie, "quality:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(PlexMediaType.Movie, "sortTitle:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(PlexMediaType.Movie, "99:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(PlexMediaType.PhotoAlbum, "comparisonState:asc", null, nameof(GetAllMediaByTypeRequest.Sort))]
    [Arguments(
        PlexMediaType.OtherVideos,
        "title:asc,comparisonState:desc",
        null,
        nameof(GetAllMediaByTypeRequest.Sort)
    )]
    public async Task ShouldRejectInvalidRootRequestsWithoutDispatch(
        PlexMediaType mediaType,
        string? sort,
        int? qualityId,
        string expectedProperty
    )
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = mediaType,
            Sort = sort,
            QualityId = qualityId,
        };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationResult.ShouldNotBeNull().Errors.Select(x => x.PropertyName).ShouldBe([expectedProperty]);
        result.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetMediaOverviewCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(21_474_838, null)]
    [Arguments(42_949_674, 100)]
    public async Task ShouldRejectOverflowingPageOffsetWithoutDispatch(int page, int? size)
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = PlexMediaType.Movie,
            Page = page,
            PageSize = size,
        };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationResult.ShouldNotBeNull().Errors.Select(x => x.PropertyName).ShouldBe([nameof(request.Page)]);
        result.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetMediaOverviewCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments("9", "9")]
    [Arguments("A É! é", "e")]
    [Arguments("東", "東")]
    [Arguments("aæ", "aæ")]
    [Arguments("AÆE", "aæe")]
    [Arguments("Été", "ete")]
    [Arguments("東京", "東京")]
    [Arguments("O'Neil", "oneil")]
    [Arguments("\"ø\\\"rn\"", "ørn")]
    [Arguments("aæ\"|Year:eq:1999", "aæyeareq1999")]
    public async Task ShouldKeepTitleTextOutsideStructuredFilters(string search, string term)
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaOverviewCommand>(c =>
                        c.Filter.SearchTerms.Single() == term && c.Filter.Parameters.Filter == "Genres:any:Id:eq:42"
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new PagedMediaQueryResult()))
            .Verifiable(Times.Once());

        var response = await TestEndpointHandleAsync(
            new GetAllMediaByTypeRequest
            {
                MediaType = PlexMediaType.TvShow,
                Search = search,
                GenreId = 42,
            }
        );

        response.StatusCode.ShouldBe(200);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldDispatchPhotoAlbumRootUnchanged_WhenRequestingRootOverview()
    {
        // Arrange
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaOverviewCommand>(c =>
                        c.Filter.MediaType == PlexMediaType.PhotoAlbum && c.Filter.PlexLibraryId == 17
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new PagedMediaQueryResult
                    {
                        QueryHash = "photo-albums",
                        Page = 1,
                        PageSize = 20,
                        TotalCount = 2,
                        MediaCount = 2,
                    }
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(
            new GetAllMediaByTypeRequest { MediaType = PlexMediaType.PhotoAlbum, PlexLibraryId = 17 }
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<PlexMediaStatisticsDTO>>(
            result.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        (value.QueryHash, value.Page, value.PageSize, value.TotalCount, value.MediaCount).ShouldBe(
            ("photo-albums", 1, 20, 2, 2)
        );
        value.MediaList.ShouldBeEmpty();
        value.NavigationIndexes.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldProjectMediaQueryTelemetryWithoutChangingResponse(PlexMediaType mediaType)
    {
        // Arrange
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaOverviewCommand>(command =>
                        command.Filter.MediaType == mediaType
                        && command.Filter.PlexLibraryId == 17
                        && command.Filter.Parameters.Page == 2
                        && command.Filter.Parameters.PageSize == 30
                        && command.Filter.SearchTerms.SequenceEqual(new[] { "alpha", "beta" })
                        && command.Filter.Parameters.Filter == string.Empty
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(
                Result.Ok(
                    new PagedMediaQueryResult
                    {
                        Page = 2,
                        PageSize = 30,
                        TotalCount = 2,
                        MediaCount = 2,
                        TotalMediaSize = 4096,
                    }
                )
            )
            .Verifiable(Times.Once());
        MediaQueryTelemetryDTO? telemetryRequest = null;
        string? telemetryFilter = null;
        Result<PlexMediaStatisticsDTO>? telemetryResult = null;
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.MediaQueryFinished(
                    It.IsAny<MediaQueryTelemetryDTO>(),
                    It.IsAny<string?>(),
                    It.IsAny<Result<PlexMediaStatisticsDTO>>()
                )
            )
            .Callback<MediaQueryTelemetryDTO, string?, Result<PlexMediaStatisticsDTO>>(
                (request, filter, result) =>
                {
                    telemetryRequest = request;
                    telemetryFilter = filter;
                    telemetryResult = result;
                }
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new GetAllMediaByTypeRequest
            {
                MediaType = mediaType,
                PlexLibraryId = 17,
                Page = 2,
                PageSize = 30,
                Search = "  Alpha   Beta  ",
                Sort = "title:desc",
            }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        endpointResult.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync<ResultDTO<PlexMediaStatisticsDTO>>(
            endpointResult.Endpoint.HttpContext.Response.Body,
            DefaultJsonSerializerOptions.ConfigStandard,
            CancellationToken
        );
        response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var value = response.Value.ShouldNotBeNull();
        (value.Page, value.PageSize, value.TotalCount, value.MediaCount, value.TotalMediaSize).ShouldBe(
            (2, 30, 2, 2, 4096L)
        );
        telemetryRequest.ShouldNotBeNull();
        telemetryRequest.MediaType.ShouldBe(mediaType);
        telemetryRequest.PlexLibraryId.ShouldBe(17);
        telemetryRequest.Page.ShouldBe(2);
        telemetryRequest.PageSize.ShouldBe(30);
        telemetryRequest.Search.ShouldBe("  Alpha   Beta  ");
        telemetryRequest.Sort.ShouldBe("title:desc");
        telemetryFilter.ShouldBe(string.Empty);
        telemetryResult.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        telemetryResult.Errors.Count.ShouldBe(0);
        telemetryResult.Value.TotalCount.ShouldBe(2);
        telemetryResult.Value.MediaCount.ShouldBe(2);
        telemetryResult.Value.TotalMediaSize.ShouldBe(4096);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldScopeQualityToTheMatchingStreams_WhenFilteringVideoLanguages(PlexMediaType mediaType)
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = mediaType,
            AudioLanguage = " ENG ",
            SubtitleLanguage = "pt-BR",
            QualityId = 7,
            GenreId = 42,
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaOverviewCommand>(command =>
                        command.Filter.MediaType == mediaType
                        && command.Filter.AudioLanguage == "eng"
                        && command.Filter.SubtitleLanguage == "pt-br"
                        && command.Filter.StreamQuality == VideoQuality.FullHD
                        && command.Filter.Parameters.Filter == "Genres:any:Id:eq:42"
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new PagedMediaQueryResult()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments("nl", "dut", "nld", "nld")]
    [Arguments(" EN ", "fre", "eng", "fra")]
    [Arguments("pt-BR", "es-419", "pt-br", "es-419")]
    public async Task ShouldCanonicalizeStreamLanguageAliases_WhenForwardingFilter(
        string audioInput,
        string subtitleInput,
        string expectedAudio,
        string expectedSubtitle
    )
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = PlexMediaType.Movie,
            AudioLanguage = audioInput,
            SubtitleLanguage = subtitleInput,
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaOverviewCommand>(command =>
                        command.Filter.AudioLanguage == expectedAudio
                        && command.Filter.SubtitleLanguage == expectedSubtitle
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new PagedMediaQueryResult()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.PhotoAlbum, "en")]
    [Arguments(PlexMediaType.MusicArtist, "und")]
    [Arguments(PlexMediaType.Movie, "UND")]
    [Arguments(PlexMediaType.TvShow, " ")]
    public void ShouldRejectUnsupportedStreamLanguages_WhenLanguageOrMediaTypeIsInvalid(
        PlexMediaType mediaType,
        string language
    )
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = mediaType,
            AudioLanguage = language,
            SubtitleLanguage = language,
        };

        // Act
        var result = new GetAllMediaByTypeRequestValidator().Validate(request);

        // Assert
        result
            .Errors.Select(x => x.PropertyName)
            .ShouldBe([nameof(request.AudioLanguage), nameof(request.SubtitleLanguage)]);
    }

    [Test]
    public async Task ShouldRequestUndeterminedLyrics_WhenMusicLanguageIsUntagged()
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest { MediaType = PlexMediaType.MusicArtist, LyricsLanguage = " UND " };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(It.Is<GetMediaOverviewCommand>(c => c.Filter.LyricsLanguage == "und"), CancellationToken)
            )
            .ReturnsAsync(Result.Ok(new PagedMediaQueryResult()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(PlexMediaType.Movie, "en", null, nameof(GetAllMediaByTypeRequest.LyricsLanguage))]
    [Arguments(PlexMediaType.MusicArtist, null, "fra", nameof(GetAllMediaByTypeRequest.SubtitleLanguage))]
    [Arguments(PlexMediaType.Movie, " UND ", null, nameof(GetAllMediaByTypeRequest.LyricsLanguage))]
    [Arguments(PlexMediaType.MusicArtist, " ", null, nameof(GetAllMediaByTypeRequest.LyricsLanguage))]
    public async Task ShouldRejectInvalidMusicFiltersWithoutDispatch_WhenValidatingRequest(
        PlexMediaType type,
        string? lyrics,
        string? subtitle,
        string property
    )
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = type,
            LyricsLanguage = lyrics,
            SubtitleLanguage = subtitle,
        };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationResult.ShouldNotBeNull().Errors.Select(x => x.PropertyName).ShouldBe([property]);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<GetMediaOverviewCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(PlexMediaType.Movie, "MediaDataList")]
    [Arguments(PlexMediaType.TvShow, "Qualities")]
    [Arguments(PlexMediaType.OtherVideos, "MediaDataList")]
    public async Task ShouldFilterTheCorrectVideoQualityCollection_WhenQualityIsSelected(
        PlexMediaType mediaType,
        string collection
    )
    {
        // Arrange
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = mediaType,
            PlexLibraryId = 17,
            QualityId = 7,
        };
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<GetMediaOverviewCommand>(command =>
                        command.Filter.MediaType == mediaType
                        && command.Filter.PlexLibraryId == 17
                        && command.Filter.Parameters.Filter == $"{collection}:any:VideoQuality:eq:FullHD"
                    ),
                    CancellationToken
                )
            )
            .ReturnsAsync(Result.Ok(new PagedMediaQueryResult()))
            .Verifiable(Times.Once());

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(200);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    [Arguments(1, null, null, null, nameof(GetAllMediaByTypeRequest.CountryId))]
    [Arguments(null, 1, null, null, nameof(GetAllMediaByTypeRequest.RoleId))]
    [Arguments(null, null, 1, null, nameof(GetAllMediaByTypeRequest.GenreId))]
    public void ShouldRejectUnsupportedPhotoAlbumFilters_WhenValidatingRequest(
        int? countryId,
        int? roleId,
        int? genreId,
        int? qualityId,
        string propertyName
    )
    {
        var result = new GetAllMediaByTypeRequestValidator().Validate(
            new GetAllMediaByTypeRequest
            {
                MediaType = PlexMediaType.PhotoAlbum,
                CountryId = countryId,
                RoleId = roleId,
                GenreId = genreId,
                QualityId = qualityId,
            }
        );

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(x => x.PropertyName).ShouldBe([propertyName]);
    }

    [Test]
    public void ShouldRejectNonPositiveFriendlyFilterIdsButAllowAllMediaComparisonState_WhenValidatingRequest()
    {
        var validator = new GetAllMediaByTypeRequestValidator();
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = PlexMediaType.Movie,
            PlexLibraryId = 0,
            CountryId = 0,
            GenreId = -1,
            RoleId = 0,
            QualityId = -1,
            ComparisonState = PlexMediaComparisonState.Missing,
        };
        var result = validator.Validate(request);
        result.IsValid.ShouldBeFalse();
        result
            .Errors.Select(x => x.PropertyName)
            .ShouldBe(
                new[]
                {
                    nameof(GetAllMediaByTypeRequest.CountryId),
                    nameof(GetAllMediaByTypeRequest.GenreId),
                    nameof(GetAllMediaByTypeRequest.RoleId),
                    nameof(GetAllMediaByTypeRequest.QualityId),
                }
            );
    }

    [Test]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.OtherVideos)]
    public void ShouldRejectComparisonForNonComparableRoots_WhenValidatingRequest(PlexMediaType mediaType)
    {
        var validator = new GetAllMediaByTypeRequestValidator();
        var request = new GetAllMediaByTypeRequest
        {
            MediaType = mediaType,
            ComparisonState = PlexMediaComparisonState.Missing,
        };

        var result = validator.Validate(request);

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(x => x.PropertyName).ShouldBe(new[] { nameof(GetAllMediaByTypeRequest.ComparisonState) });
    }
}
