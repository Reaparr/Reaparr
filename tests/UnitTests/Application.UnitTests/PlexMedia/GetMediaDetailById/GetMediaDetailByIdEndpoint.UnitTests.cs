using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Quartz;

namespace Reaparr.Application.UnitTests;

public class GetMediaDetailByIdEndpointUnitTests
    : BaseEndpointUnitTest<GetMediaDetailByIdEndpoint, GetMediaDetailByIdEndpointRequest, ResultDTO<PlexMediaDTO>>
{
    private PlexMediaDTOValidator PlexMediaDtoValidator => new();

    [Test]
    public async Task ShouldHavePlexMediaData_WhenValidMediaIdAndPlexMediaTypeMovieIsRequested()
    {
        // Arrange
        var movieCount = 10;
        await SetupDatabase(45588, config =>
        {
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.PlexAccountCount = 1;
            config.MovieCount = movieCount;
        });

        var db = IDbContext;
        var testMovie = await db
            .PlexMovies.OrderBy(x => x.Id)
            .Skip(1)
            .FirstAsync(CancellationToken);
        var fileId = await db
            .PlexMovieData.Where(x => x.PlexMovieId == testMovie.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .FirstAsync(CancellationToken);
        await db
            .PlexMovieData.Where(x => x.Id == fileId)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.OriginalFilename, "/library/real-original.mkv")
                        .SetProperty(x => x.VideoQuality, VideoQuality.UHD_4K)
                        .SetProperty(x => x.GeneratedFilename, "generated-download.mkv"),
                CancellationToken
            );
        var language = await db.StreamLanguages.SingleOrDefaultAsync(
            x => x.LanguageCode == "nld" && x.LanguageTag == "nl",
            CancellationToken
        );
        if (language is null)
        {
            language = new StreamLanguage { LanguageCode = "nld", LanguageTag = "nl" };
            db.StreamLanguages.Add(language);
            await db.SaveChangesAsync(CancellationToken);
        }
        var regional = new StreamLanguage { LanguageCode = "por", LanguageTag = "pt-br" };
        db.StreamLanguages.Add(regional);
        await db.SaveChangesAsync(CancellationToken);
        db.PlexMovieDataStreams.AddRange(
            new PlexMovieDataStream
            {
                MediaDataId = fileId,
                PlexApiStreamId = 987654,
                LanguageId = language.Id,
                StreamType = StreamType.Audio,
            },
            new PlexMovieDataStream
            {
                MediaDataId = fileId,
                PlexApiStreamId = 987655,
                LanguageId = regional.Id,
                StreamType = StreamType.Subtitle,
            }
        );
        var genre = new PlexGenreVideo
        {
            Key = "movie-drama",
            Name = "Drama",
            Type = PlexGenreType.Drama,
        };
        var actor = new PlexActor { Key = "detail-actor", Name = "Test Actor" };
        var country = new PlexCountry { Key = "detail-country", Name = "Canada" };
        db.PlexActors.Add(actor);
        db.PlexCountries.Add(country);
        db.PlexGenresVideo.Add(genre);
        await db.SaveChangesAsync(CancellationToken);
        db.PlexMovieActors.Add(new PlexMovieActors(actor.Id, testMovie.PlexLibraryId, testMovie.Id));
        db.PlexMovieCountries.Add(new PlexMovieCountries(country.Id, testMovie.PlexLibraryId, testMovie.Id));
        db.PlexMovieGenres.Add(new PlexMovieGenres(genre.Id, testMovie.PlexLibraryId, testMovie.Id));
        await db.SaveChangesAsync(CancellationToken);
        (await db.PlexMovieGenres.SingleAsync(CancellationToken)).PlexMovieId.ShouldBe(testMovie.Id);

        var request = new GetMediaDetailByIdEndpointRequest(testMovie.Id, PlexMediaType.Movie);

        Mock.SetupCommand<Result>(x => x is ApplyComparisonStateCommand).ReturnsAsync(Result.Ok());

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response;

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        result.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.Value.ShouldNotBeNull().Id.ShouldBe(testMovie.Id);
        result.Value.Genres.Select(x => (x.Id, x.Name)).ShouldBe([(genre.Id, "Drama")]);
        result.Value.Roles.ShouldNotBeNull().Select(x => (x.Id, x.Name)).ShouldContain((actor.Id, actor.Name));
        result
            .Value.CountryFilters.ShouldNotBeNull()
            .Select(x => (x.Id, x.Name))
            .ShouldContain((country.Id, country.Name));
        result.Value.PlexServerId.ShouldBe(testMovie.PlexServerId);
        result.Value.PlexLibraryId.ShouldBe(testMovie.PlexLibraryId);
        var file = result.Value.MediaData.Single(x => x.Id == fileId);
        file.FileName.ShouldBe("real-original.mkv");
        file.QualityId.ShouldBe(9);
        result
            .Value.MediaData.SelectMany(x =>
                (x.Streams ?? []).Select(s => (x.Id, s.StreamType, s.Language, s.LanguageFilter))
            )
            .OrderBy(x => x.StreamType)
            .ShouldBe([
                (fileId, StreamType.Audio, "Dutch", "nld"),
                (fileId, StreamType.Subtitle, "Portuguese", "pt-br"),
            ]);

        var validationResult = await PlexMediaDtoValidator.ValidateAsync(result.Value, CancellationToken);
        validationResult.Errors.ShouldBeEmpty();
        result.Value.Children.ShouldBeEmpty();
        result.Value.DiscNumber.ShouldBeNull();
        result.Value.TrackNumber.ShouldBeNull();
    }

    [Test]
    public async Task ShouldHavePlexMediaData_WhenValidMediaIdAndPlexMediaTypeTvShowIsRequested()
    {
        // Arrange
        await SetupDatabase(53442, config =>
        {
            config.PlexServerCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.PlexAccountCount = 1;
            config.TvShowCount = 2;
            config.TvShowSeasonCount = 2;
            config.TvShowEpisodeCount = 3;
        });

        var db = IDbContext;
        var testTvShow = await db.PlexTvShows.OrderBy(x => x.Id).Skip(1).FirstAsync(CancellationToken);
        var genre = new PlexGenreVideo
        {
            Key = "show-drama",
            Name = "Drama",
            Type = PlexGenreType.Drama,
        };
        db.PlexGenresVideo.Add(genre);
        await db.SaveChangesAsync(CancellationToken);
        db.PlexTvShowGenres.Add(new PlexTvShowGenres(genre.Id, testTvShow.PlexLibraryId, testTvShow.Id));
        await db.SaveChangesAsync(CancellationToken);
        await db
            .PlexTvShows.Where(x => x.Id == testTvShow.Id)
            .ExecuteUpdateAsync(
                x => x.SetProperty(s => s.ChildCount, 1).SetProperty(s => s.GrandChildCount, 2),
                CancellationToken
            );
        await db
            .PlexTvShowSeason.Where(x => x.TvShowId == testTvShow.Id)
            .ExecuteUpdateAsync(
                x => x.SetProperty(s => s.ChildCount, 1).SetProperty(s => s.SortIndex, s => 3 - s.SeasonNumber),
                CancellationToken
            );
        await db
            .PlexTvShowEpisodes.Where(x => x.TvShowId == testTvShow.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.SortIndex, e => 4 - e.EpisodeNumber), CancellationToken);
        var persisted = await db
            .PlexTvShows.Include(x => x.Qualities)
            .Include(x => x.Seasons)
                .ThenInclude(x => x.Qualities)
            .Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
                    .ThenInclude(x => x.MediaDataList)
            .SingleAsync(x => x.Id == testTvShow.Id, CancellationToken);
        (persisted.ChildCount, persisted.GrandChildCount).ShouldBe((1, 2));
        persisted.Qualities.ShouldNotBeEmpty();
        persisted.Seasons.Count.ShouldBe(2);
        persisted.Seasons.ShouldAllBe(x => x.ChildCount == 1 && x.Episodes.Count == 3 && x.Qualities.Count > 0);

        var request = new GetMediaDetailByIdEndpointRequest(testTvShow.Id, PlexMediaType.TvShow);

        Mock.SetupCommand<Result>(x => x is ApplyComparisonStateCommand).ReturnsAsync(Result.Ok());

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response;

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        result.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var show = result.Value.ShouldNotBeNull();
        (show.Id, show.ChildCount, show.GrandChildCount).ShouldBe((testTvShow.Id, 2, 6));
        show.Genres.Select(x => (x.Id, x.Name)).ShouldBe([(genre.Id, "Drama")]);
        show.Qualities.Select(x => x.VideoQuality).ShouldBe(persisted.Qualities.Select(x => x.VideoQuality).Order());
        show.Children.Select(x => x.Id)
            .ShouldBe(persisted.Seasons.OrderByDescending(x => x.SeasonNumber).Select(x => x.Id));

        var validationResult = await PlexMediaDtoValidator.ValidateAsync(show, CancellationToken);
        validationResult.Errors.ShouldBeEmpty();
        result.Value.DiscNumber.ShouldBeNull();
        result.Value.TrackNumber.ShouldBeNull();
        foreach (var season in result.Value.Children)
        {
            var validationSeasonResult = await PlexMediaDtoValidator.ValidateAsync(season, CancellationToken);
            validationSeasonResult.Errors.ShouldBeEmpty();
            var source = persisted.Seasons.Single(x => x.Id == season.Id);
            (season.TvShowId, season.ChildCount).ShouldBe((testTvShow.Id, 3));
            season
                .Qualities.Select(x => (x.MediaId, x.VideoQuality))
                .ShouldBe(source.Qualities.OrderBy(x => x.VideoQuality).Select(x => (source.Id, x.VideoQuality)));
            season
                .Children.Select(x => (x.Id, x.TvShowSeasonId))
                .ShouldBe(source.Episodes.OrderByDescending(x => x.EpisodeNumber).Select(x => (x.Id, source.Id)));
            season.DiscNumber.ShouldBeNull();
            season.TrackNumber.ShouldBeNull();
            foreach (var episode in season.Children)
            {
                var validationEpisode = await PlexMediaDtoValidator.ValidateAsync(episode, CancellationToken);
                validationEpisode.Errors.ShouldBeEmpty();
                episode
                    .MediaData.Select(x => x.Id)
                    .Order()
                    .ShouldBe(source.Episodes.Single(x => x.Id == episode.Id).MediaDataList.Select(x => x.Id).Order());
                episode.Children.ShouldBeEmpty();
                episode.DiscNumber.ShouldBeNull();
                episode.TrackNumber.ShouldBeNull();
            }
        }
    }

    [Test]
    public async Task ShouldReturnDirectPhotoFilesWithoutAlbumOwnership_WhenPhotoAlbumDetailIsRequested()
    {
        // Arrange
        await SetupDatabase(62307, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 2;
            config.PhotoCount = 2;
        });
        var dbContext = IDbContext;
        var album = await dbContext
            .PlexPhotoAlbums.Include(x => x.Memberships)
                .ThenInclude(x => x.PlexPhotoMediaData)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        var files = album.Memberships.Select(x => x.PlexPhotoMediaData!).OrderBy(x => x.Id).ToList();
        files.Count.ShouldBe(2);

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaDetailByIdEndpointRequest(album.Id, PlexMediaType.PhotoAlbum)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var dto = result.Value.ShouldNotBeNull();
        (dto.Id, dto.Type, dto.PlexLibraryId, dto.PlexServerId).ShouldBe(
            (album.Id, PlexMediaType.PhotoAlbum, album.PlexLibraryId, album.PlexServerId)
        );
        dto.ParentId.ShouldBeNull();
        dto.DiscNumber.ShouldBeNull();
        dto.TrackNumber.ShouldBeNull();
        dto.Children.Select(x => x.Id).ShouldBe(files.OrderByNatural(x => x.Title).Select(x => x.Id));
        dto.MediaSize.ShouldBe(files.Sum(x => x.Size));
        dto.ChildCount.ShouldBe(files.Count);
        foreach (var photo in dto.Children)
        {
            var original = files.Single(x => x.Id == photo.Id);
            (photo.ParentId, photo.Type).ShouldBe(((int?)null, PlexMediaType.PhotoImage));
            (photo.Title, photo.MediaSize, photo.Duration).ShouldBe(
                (original.Title, original.Size, original.Duration ?? 0)
            );
            photo.Children.ShouldBeEmpty();
            photo.DiscNumber.ShouldBeNull();
            photo.TrackNumber.ShouldBeNull();
            photo.MediaData.ShouldBeEmpty();
            photo.Qualities.ShouldBeEmpty();
            var validation = await PlexMediaDtoValidator.ValidateAsync(photo, CancellationToken);
            validation.Errors.ShouldBeEmpty();
        }
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldReturnMusicHierarchyWithStoredDiscAndTrackNumbers_WhenArtistDetailIsRequested()
    {
        // Arrange
        await SetupDatabase(62503, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 2;
            config.MusicAlbumCount = 2;
            config.MusicTrackCount = 3;
        });
        var dbContext = IDbContext;
        var artist = await dbContext
            .PlexMusicArtists.AsTracking()
            .Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
                    .ThenInclude(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        artist.Albums.Count.ShouldBe(2);
        artist.Albums.ShouldAllBe(x => x.Tracks.Count == 3);
        var tracks = artist.Albums.SelectMany(x => x.Tracks).OrderBy(x => x.Id).ToList();
        var numbering = new (int? DiscNumber, int? TrackNumber)[]
        {
            (1, 1),
            (1, 2),
            (2, 1),
            (2, 2),
            (1, 1),
            (null, null),
        };
        for (var i = 0; i < tracks.Count; i++)
        {
            tracks[i].DiscNumber = numbering[i].DiscNumber;
            tracks[i].TrackNumber = numbering[i].TrackNumber;
        }
        await dbContext.SaveChangesAsync(CancellationToken);
        tracks.Select(x => (x.DiscNumber, x.TrackNumber)).ShouldBe(numbering);
        var persistedTracks = await dbContext
            .PlexMusicTracks.Where(x => x.PlexAlbum!.PlexArtistId == artist.Id)
            .OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.DiscNumber,
                x.TrackNumber,
            })
            .ToListAsync(CancellationToken);
        persistedTracks.Select(x => x.Id).ShouldBe(tracks.Select(x => x.Id));
        persistedTracks.Select(x => (x.DiscNumber, x.TrackNumber)).ShouldBe(numbering);
        var isOwned = await dbContext
            .PlexLibraries.WhereIsOwned()
            .AnyAsync(x => x.Id == artist.PlexLibraryId, CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.PlexLibraryId == artist.PlexLibraryId
                        && c.MediaType == PlexMediaType.MusicArtist
                        && c.Items.Count == 9
                    ),
                    CancellationToken
                )
            )
            .Returns<ICommand<Result>, CancellationToken>(
                (cmd, ct) =>
                    isOwned
                        ? new ApplyOwnedMusicComparisonStateCommandHandler(
                            IDbContext,
                            Mock.Mock<IScheduler>().Object
                        ).ExecuteAsync(
                            new ApplyOwnedMusicComparisonStateCommand(
                                ((ApplyComparisonStateCommand)cmd).Items,
                                artist.PlexLibraryId
                            ),
                            ct
                        )
                        : new ApplyRemoteMusicComparisonStateCommandHandler(
                            IDbContext,
                            Mock.Mock<IScheduler>().Object
                        ).ExecuteAsync(
                            new ApplyRemoteMusicComparisonStateCommand(
                                ((ApplyComparisonStateCommand)cmd).Items,
                                artist.PlexLibraryId
                            ),
                            ct
                        )
            )
            .Verifiable(Times.Once());
        Mock.Mock<IScheduler>()
            .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-scheduler");
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<FireInstance>([], false));
        Mock.Mock<IScheduler>()
            .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
            .ReturnsAsync(new PagedResult<JobHeader>([], false));

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaDetailByIdEndpointRequest(artist.Id, PlexMediaType.MusicArtist)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var dto = result.Value.ShouldNotBeNull();
        (dto.Id, dto.Type, dto.PlexLibraryId, dto.PlexServerId).ShouldBe(
            (artist.Id, PlexMediaType.MusicArtist, artist.PlexLibraryId, artist.PlexServerId)
        );
        dto.ParentId.ShouldBeNull();
        dto.DiscNumber.ShouldBeNull();
        dto.TrackNumber.ShouldBeNull();
        dto.Children.Select(x => x.Id)
            .ShouldBe(artist.Albums.OrderBy(x => x.SortIndex).ThenBy(x => x.Id).Select(x => x.Id));
        dto.Children.ShouldAllBe(x => x.ParentId == artist.Id && x.Type == PlexMediaType.MusicAlbum);
        dto.GrandChildCount.ShouldBe(6);
        dto.Children.ShouldAllBe(x => x.DiscNumber == null && x.TrackNumber == null);
        foreach (var album in dto.Children)
        {
            var originalAlbum = artist.Albums.Single(x => x.Id == album.Id);
            album
                .Children.Select(x => x.Id)
                .ShouldBe(originalAlbum.Tracks.OrderBy(x => x.SortIndex).ThenBy(x => x.Id).Select(x => x.Id));
            foreach (var track in album.Children)
            {
                var originalTrack = originalAlbum.Tracks.Single(x => x.Id == track.Id);
                track.ParentId.ShouldBe(originalTrack.PlexAlbumId);
                track.Type.ShouldBe(PlexMediaType.MusicTrack);
                (track.Id, track.DiscNumber, track.TrackNumber).ShouldBe(
                    (originalTrack.Id, originalTrack.DiscNumber, originalTrack.TrackNumber)
                );
                track.Children.ShouldBeEmpty();
                track.ComparisonId.ShouldBe(PlexMediaComparisonState.NotCompared.ToComparisonId());
                track
                    .MediaData.Select(x => (x.Id, x.PlexApiMediaId, x.PlexApiPartId, x.AudioCodec))
                    .ShouldBe(
                        originalTrack.MediaDataList.Select(x => (x.Id, x.PlexApiMediaId, x.PlexApiPartId, x.AudioCodec))
                    );
                track
                    .Qualities.Select(x => (x.DataId, x.MediaId, x.MediaDataType, Quality: x.VideoQuality))
                    .ShouldBe(
                        originalTrack.MediaDataList.Select(x =>
                            (x.Id, originalTrack.Id, PlexMediaType.MusicTrack, VideoQuality.Unknown)
                        )
                    );
                var validation = await PlexMediaDtoValidator.ValidateAsync(track, CancellationToken);
                validation.Errors.ShouldBeEmpty();
            }
        }
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnOtherVideoOriginalPartsAndVersionSelectors_WhenDetailIsRequested()
    {
        // Arrange
        var seed = await SetupDatabase(62504, config =>
        {
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 2;
        });
        using var dbContext = IDbContext;
        var videos = await dbContext
            .PlexOtherVideos.Include(x => x.MediaDataList)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        videos.Count.ShouldBe(2);
        var video = videos[1];
        var genres = new[] { "Drama", "Mystery", "Control" }
            .Select(name => new PlexGenreVideo
            {
                Key = name,
                Name = name,
                Type = PlexGenreType.Drama,
            })
            .ToArray();
        dbContext.PlexGenresVideo.AddRange(genres);
        await dbContext.SaveChangesAsync(CancellationToken);
        dbContext.PlexOtherVideoGenres.AddRange(
            new PlexOtherVideoGenres(genres[0].Id, video.Id),
            new PlexOtherVideoGenres(genres[1].Id, video.Id),
            new PlexOtherVideoGenres(genres[2].Id, videos[0].Id)
        );
        var original = video.MediaDataList.Single();
        var parts = FakeData.GetPlexOtherVideoMediaData(seed).Generate(2);
        foreach (var part in parts)
        {
            part.PlexOtherVideoId = video.Id;
            part.UpdateInitProperty(nameof(part.PlexLibraryId), video.PlexLibraryId);
            part.UpdateInitProperty(nameof(part.PlexServerId), video.PlexServerId);
            part.UpdateInitProperty(nameof(part.PlexApiRatingKey), video.PlexApiRatingKey);
        }
        parts[0].UpdateInitProperty(nameof(original.PlexApiMediaId), original.PlexApiMediaId);
        parts[0].PartIndex = 1;
        parts[1].UpdateInitProperty(nameof(original.PlexApiMediaId), original.PlexApiMediaId + 1);
        dbContext.PlexOtherVideoData.AddRange(parts);
        await dbContext.SaveChangesAsync(CancellationToken);
        (await dbContext.PlexOtherVideoGenres.OrderBy(x => x.GenresId).ToListAsync(CancellationToken))
            .Select(x => (x.PlexOtherVideoId, x.GenresId))
            .ShouldBe([(video.Id, genres[0].Id), (video.Id, genres[1].Id), (videos[0].Id, genres[2].Id)]);
        (
            await dbContext.PlexOtherVideoData.CountAsync(x => x.PlexOtherVideoId == video.Id, CancellationToken)
        ).ShouldBe(3);

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaDetailByIdEndpointRequest(video.Id, PlexMediaType.OtherVideos)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        response.Response.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        response.Response.Errors.Count.ShouldBe(0);
        var dto = response.Response.ShouldNotBeNull().Value.ShouldNotBeNull();
        (dto.Id, dto.Type).ShouldBe((video.Id, PlexMediaType.OtherVideos));
        dto.Genres.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Name))
            .ShouldBe([(genres[0].Id, "Drama"), (genres[1].Id, "Mystery")]);
        dto.ParentId.ShouldBeNull();
        dto.Children.ShouldBeEmpty();
        dto.DiscNumber.ShouldBeNull();
        dto.TrackNumber.ShouldBeNull();
        dto.ComparisonId.ShouldBe(PlexMediaComparisonState.NotCompared.ToComparisonId());
        dto.MediaData.Select(x => (x.Id, x.PlexApiMediaId, x.PlexApiPartId))
            .Order()
            .ShouldBe(new[] { original }.Concat(parts).Select(x => (x.Id, x.PlexApiMediaId, x.PlexApiPartId)).Order());
        dto.Qualities.Select(x => (x.DataId, x.MediaId, x.MediaDataType))
            .Order()
            .ShouldBe(new[] { original, parts[1] }.Select(x => (x.Id, video.Id, PlexMediaType.OtherVideos)).Order());
        dto.MediaData.Single(x => x.Id == original.Id).FileName.ShouldBe(original.OriginalFilename.GetFileName());
        var validation = await PlexMediaDtoValidator.ValidateAsync(dto, CancellationToken);
        validation.Errors.ShouldBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    public async Task ShouldReturnRootWithoutChildren_WhenHierarchyIsEmpty(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(62308, config =>
        {
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 0;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 0;
        });
        var dbContext = IDbContext;
        var root =
            type == PlexMediaType.MusicArtist
                ? await dbContext
                    .PlexMusicArtists.Select(x => new
                    {
                        x.Id,
                        x.PlexLibraryId,
                        x.ChildCount,
                    })
                    .SingleAsync(CancellationToken)
                : await dbContext
                    .PlexPhotoAlbums.Select(x => new
                    {
                        x.Id,
                        x.PlexLibraryId,
                        ChildCount = x.Memberships.Count,
                    })
                    .SingleAsync(CancellationToken);
        root.ChildCount.ShouldBe(0);
        if (type == PlexMediaType.MusicArtist)
        {
            var isOwned = await dbContext
                .PlexLibraries.WhereIsOwned()
                .AnyAsync(x => x.Id == root.PlexLibraryId, CancellationToken);
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<ApplyComparisonStateCommand>(c =>
                            c.PlexLibraryId == root.PlexLibraryId
                            && c.MediaType == PlexMediaType.MusicArtist
                            && c.Items.Count == 1
                        ),
                        CancellationToken
                    )
                )
                .Returns<ICommand<Result>, CancellationToken>(
                    (cmd, ct) =>
                        isOwned
                            ? new ApplyOwnedMusicComparisonStateCommandHandler(
                                IDbContext,
                                Mock.Mock<IScheduler>().Object
                            ).ExecuteAsync(
                                new ApplyOwnedMusicComparisonStateCommand(
                                    ((ApplyComparisonStateCommand)cmd).Items,
                                    root.PlexLibraryId
                                ),
                                ct
                            )
                            : new ApplyRemoteMusicComparisonStateCommandHandler(
                                IDbContext,
                                Mock.Mock<IScheduler>().Object
                            ).ExecuteAsync(
                                new ApplyRemoteMusicComparisonStateCommand(
                                    ((ApplyComparisonStateCommand)cmd).Items,
                                    root.PlexLibraryId
                                ),
                                ct
                            )
                )
                .Verifiable(Times.Once());
            Mock.Mock<IScheduler>()
                .Setup(x => x.GetSchedulerInstanceId(It.IsAny<CancellationToken>()))
                .ReturnsAsync("test-scheduler");
            Mock.Mock<IScheduler>()
                .Setup(x => x.QueryFireInstances(It.IsAny<FireInstanceQuery>(), CancellationToken))
                .ReturnsAsync(new PagedResult<FireInstance>([], false));
            Mock.Mock<IScheduler>()
                .Setup(x => x.QueryJobs(It.IsAny<JobQuery>(), CancellationToken))
                .ReturnsAsync(new PagedResult<JobHeader>([], false));
        }

        // Act
        var response = await TestEndpointHandleAsync(new GetMediaDetailByIdEndpointRequest(root.Id, type));

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var dto = result.Value.ShouldNotBeNull();
        (dto.Id, dto.Type).ShouldBe((root.Id, type));
        dto.ParentId.ShouldBeNull();
        dto.ChildCount.ShouldBe(0);
        dto.Children.ShouldBeEmpty();
        dto.ComparisonId.ShouldBe(PlexMediaComparisonState.NotCompared.ToComparisonId());
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()),
                type == PlexMediaType.MusicArtist ? Times.Once() : Times.Never()
            );
    }

    [Test]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldReturnNotFound_WhenRequestedNewFamilyMediaDoesNotExist(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(62505, _ => { });

        // Act
        var response = await TestEndpointHandleAsync(new GetMediaDetailByIdEndpointRequest(int.MaxValue, type));

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(404);
        response.Response.ShouldNotBeNull().IsSuccess.ShouldBeFalse();
        response.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    [Arguments(PlexMediaType.None)]
    [Arguments(PlexMediaType.Unknown)]
    [Arguments(PlexMediaType.Games)]
    [Arguments(PlexMediaType.Season)]
    [Arguments(PlexMediaType.Episode)]
    [Arguments(PlexMediaType.MusicAlbum)]
    [Arguments(PlexMediaType.MusicTrack)]
    [Arguments(PlexMediaType.PhotoImage)]
    [Arguments((PlexMediaType)999)]
    public async Task ShouldRejectUnsupportedDetailTypesWithoutExecutingEndpoint_WhenValidatingRequest(
        PlexMediaType type
    )
    {
        // Arrange
        var request = new GetMediaDetailByIdEndpointRequest(1, type);

        // Act
        var response = await TestEndpointHandleAsync(request);

        // Assert
        response.IsValid.ShouldBeFalse();
        response
            .ValidationResult.ShouldNotBeNull()
            .Errors.Select(x => x.PropertyName)
            .ShouldBe(new[] { nameof(GetMediaDetailByIdEndpointRequest.Type) });
        response.Response.ShouldBeNull();
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task ShouldProjectEpisodeComparisonStates_WhenRemoteTvShowDetailHasCurrentOwnedComparisonScope()
    {
        // Arrange
        await SetupDatabase(53443, config =>
        {
            config.PlexServerCount = 2;
            config.PlexTvShowLibraryCount = 1;
            config.PlexAccountCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 3;
        });

        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var remoteLibrary = libraries[0];
        var ownedLibrary = libraries[1];
        await SetOwnedOverrideAsync(remoteLibrary.PlexServerId, false);
        await SetOwnedOverrideAsync(ownedLibrary.PlexServerId, true);
        await SetLibraryUpdatedAtAsync(remoteLibrary.Id, new DateTime(2026, 7, 21, 17, 24, 15, DateTimeKind.Utc));
        await SetLibraryUpdatedAtAsync(ownedLibrary.Id, new DateTime(2026, 7, 21, 14, 8, 33, DateTimeKind.Utc));
        remoteLibrary = await GetLibraryAsync(remoteLibrary.Id);
        ownedLibrary = await GetLibraryAsync(ownedLibrary.Id);

        var remoteTvShow = await GetLibraryTvShowAsync(remoteLibrary.Id);
        var ownedTvShow = await GetLibraryTvShowAsync(ownedLibrary.Id);
        var ownedEpisodes = await dbContext
            .PlexTvShowEpisodes.Where(x => x.TvShowId == ownedTvShow.Id)
            .OrderBy(x => x.Id)
            .Take(2)
            .ToListAsync(CancellationToken);
        var remoteEpisodes = await dbContext
            .PlexTvShowEpisodes.Where(x => x.TvShowId == remoteTvShow.Id)
            .OrderBy(x => x.Id)
            .Take(3)
            .ToListAsync(CancellationToken);
        remoteEpisodes.Count.ShouldBe(3);
        ownedEpisodes.Count.ShouldBe(2);

        await AddCurrentScopeAsync(remoteLibrary, ownedLibrary);
        dbContext.PlexTvShowComparisons.Add(
            CreateTvShowComparison(
                remoteLibrary.Id,
                ownedLibrary.Id,
                remoteTvShow.Id,
                ownedTvShow.Id,
                PlexMediaComparisonHitState.HigherQuality
            )
        );
        dbContext.PlexEpisodeComparisons.Add(
            CreateEpisodeComparison(
                remoteLibrary.Id,
                ownedLibrary.Id,
                remoteEpisodes[0].Id,
                ownedEpisodes[0].Id,
                PlexMediaComparisonHitState.Matched
            )
        );
        dbContext.PlexEpisodeComparisons.Add(
            CreateEpisodeComparison(
                remoteLibrary.Id,
                ownedLibrary.Id,
                remoteEpisodes[1].Id,
                ownedEpisodes[1].Id,
                PlexMediaComparisonHitState.HigherQuality
            )
        );
        await dbContext.SaveChangesAsync(CancellationToken);

        remoteEpisodes[0].Id.ShouldBe(remoteTvShow.Id);
        var request = new GetMediaDetailByIdEndpointRequest(remoteTvShow.Id, PlexMediaType.TvShow);
        SetupRemoteTvComparison(remoteLibrary.Id);

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response;

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        result.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var show = result.Value.ShouldNotBeNull();
        (show.Id, show.ComparisonId).ShouldBe(
            (remoteTvShow.Id, PlexMediaComparisonState.PartialAndHigherQuality.ToComparisonId())
        );
        show.Children.ShouldHaveSingleItem()
            .Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.ComparisonId))
            .ShouldBe([
                (remoteEpisodes[0].Id, PlexMediaComparisonState.Owned.ToComparisonId()),
                (remoteEpisodes[1].Id, PlexMediaComparisonState.HigherQuality.ToComparisonId()),
                (remoteEpisodes[2].Id, PlexMediaComparisonState.Missing.ToComparisonId()),
            ]);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldProjectShowHigherQualityAndEpisodesOwned_WhenRemoteTvShowDetailHasUpgradeAvailableButAllEpisodesMatched()
    {
        // Arrange
        await SetupDatabase(53444, config =>
        {
            config.PlexServerCount = 2;
            config.PlexTvShowLibraryCount = 1;
            config.PlexAccountCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 3;
        });

        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        var remoteLibrary = libraries[0];
        var ownedLibrary = libraries[1];
        await SetOwnedOverrideAsync(remoteLibrary.PlexServerId, false);
        await SetOwnedOverrideAsync(ownedLibrary.PlexServerId, true);
        await SetLibraryUpdatedAtAsync(remoteLibrary.Id, new DateTime(2026, 7, 21, 17, 24, 15, DateTimeKind.Utc));
        await SetLibraryUpdatedAtAsync(ownedLibrary.Id, new DateTime(2026, 7, 21, 14, 8, 33, DateTimeKind.Utc));
        remoteLibrary = await GetLibraryAsync(remoteLibrary.Id);
        ownedLibrary = await GetLibraryAsync(ownedLibrary.Id);

        var remoteTvShow = await GetLibraryTvShowAsync(remoteLibrary.Id);
        var ownedTvShow = await GetLibraryTvShowAsync(ownedLibrary.Id);
        var remoteEpisodes = await dbContext
            .PlexTvShowEpisodes.Where(x => x.TvShowId == remoteTvShow.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var ownedEpisodes = await dbContext
            .PlexTvShowEpisodes.Where(x => x.TvShowId == ownedTvShow.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        remoteEpisodes.Count.ShouldBe(3);
        ownedEpisodes.Count.ShouldBe(3);
        await dbContext
            .PlexTvShowSeason.Where(x => x.TvShowId == remoteTvShow.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.ChildCount, remoteEpisodes.Count), CancellationToken);

        await AddCurrentScopeAsync(remoteLibrary, ownedLibrary);
        dbContext.PlexTvShowComparisons.Add(
            CreateTvShowComparison(
                remoteLibrary.Id,
                ownedLibrary.Id,
                remoteTvShow.Id,
                ownedTvShow.Id,
                PlexMediaComparisonHitState.HigherQuality
            )
        );
        for (var i = 0; i < remoteEpisodes.Count; i++)
        {
            dbContext.PlexEpisodeComparisons.Add(
                CreateEpisodeComparison(
                    remoteLibrary.Id,
                    ownedLibrary.Id,
                    remoteEpisodes[i].Id,
                    ownedEpisodes[i].Id,
                    PlexMediaComparisonHitState.Matched
                )
            );
        }

        await dbContext.SaveChangesAsync(CancellationToken);

        var request = new GetMediaDetailByIdEndpointRequest(remoteTvShow.Id, PlexMediaType.TvShow);
        SetupRemoteTvComparison(remoteLibrary.Id);

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);
        var result = endpointResult.Response;

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(200);
        result.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var show = result.Value.ShouldNotBeNull();
        (show.Id, show.ComparisonId).ShouldBe(
            (remoteTvShow.Id, PlexMediaComparisonState.HigherQuality.ToComparisonId())
        );
        show.Children.ShouldHaveSingleItem()
            .Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.ComparisonId))
            .ShouldBe(remoteEpisodes.Select(x => (x.Id, PlexMediaComparisonState.Owned.ToComparisonId())));
        Mock.Mock<ICommandExecutor>().Verify();
    }

    private void SetupRemoteTvComparison(int libraryId)
    {
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.TvShow && c.PlexLibraryId == libraryId && c.Items.Count == 4
                    ),
                    CancellationToken
                )
            )
            .Returns<ICommand<Result>, CancellationToken>(
                (cmd, ct) =>
                    new ApplyRemoteTvShowComparisonStateCommandHandler(
                        IDbContext,
                        Log,
                        Mock.Mock<IScheduler>().Object
                    ).ExecuteAsync(
                        new ApplyRemoteTvShowComparisonStateCommand(
                            ((ApplyComparisonStateCommand)cmd).Items,
                            libraryId
                        ),
                        ct
                    )
            )
            .Verifiable(Times.Once());
    }
}

public class GetMediaDetailByIdMusicComparisonEndpointUnitTests
    : BaseEndpointUnitTest<GetMediaDetailByIdEndpoint, GetMediaDetailByIdEndpointRequest, ResultDTO<PlexMediaDTO>>
{
    [Test]
    public async Task ShouldMapActualMusicCoverageByTypedIdentity_WhenArtistAlbumAndTrackIdsCollide()
    {
        // Arrange
        await SetupDatabase(963530, config =>
        {
            config.PlexServerCount = 2;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 2;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var remote = libraries[0];
        var owned = libraries[1];
        await SetOwnedOverrideAsync(remote.PlexServerId, false);
        await SetOwnedOverrideAsync(owned.PlexServerId, true);
        await dbContext.PlexLibraries.ExecuteUpdateAsync(x => x.SetProperty(y => y.Outdated, false), CancellationToken);
        var remoteArtist = await dbContext.PlexMusicArtists.SingleAsync(
            x => x.PlexLibraryId == remote.Id,
            CancellationToken
        );
        var ownedArtist = await dbContext.PlexMusicArtists.SingleAsync(
            x => x.PlexLibraryId == owned.Id,
            CancellationToken
        );
        var remoteAlbum = await dbContext.PlexMusicAlbums.SingleAsync(
            x => x.PlexArtistId == remoteArtist.Id,
            CancellationToken
        );
        var ownedAlbum = await dbContext.PlexMusicAlbums.SingleAsync(
            x => x.PlexArtistId == ownedArtist.Id,
            CancellationToken
        );
        var remoteTracks = await dbContext
            .PlexMusicTracks.Where(x => x.PlexAlbumId == remoteAlbum.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var ownedTrack = await dbContext
            .PlexMusicTracks.Where(x => x.PlexAlbumId == ownedAlbum.Id)
            .OrderBy(x => x.Id)
            .FirstAsync(CancellationToken);
        remoteArtist.Id.ShouldBe(remoteAlbum.Id);
        remoteArtist.Id.ShouldBe(remoteTracks[0].Id);
        dbContext.PlexComparisonScopes.Add(
            new PlexComparisonState
            {
                RemotePlexLibraryId = remote.Id,
                OwnedPlexLibraryId = owned.Id,
                MediaType = PlexMediaType.MusicArtist,
                CompletedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicArtistComparisons.Add(
            new PlexMusicArtistComparison
            {
                RemotePlexLibraryId = remote.Id,
                OwnedPlexLibraryId = owned.Id,
                RemotePlexMediaId = remoteArtist.Id,
                OwnedPlexMediaId = ownedArtist.Id,
                MatchType = PlexMediaComparisonMatchType.MusicBrainzArtistId,
                ComparedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicAlbumComparisons.Add(
            new PlexMusicAlbumComparison
            {
                RemotePlexLibraryId = remote.Id,
                OwnedPlexLibraryId = owned.Id,
                RemotePlexMediaId = remoteAlbum.Id,
                OwnedPlexMediaId = ownedAlbum.Id,
                MatchType = PlexMediaComparisonMatchType.MusicBrainzReleaseId,
                ComparedAt = DateTime.UtcNow,
            }
        );
        dbContext.PlexMusicTrackComparisons.Add(
            new PlexMusicTrackComparison
            {
                RemotePlexLibraryId = remote.Id,
                OwnedPlexLibraryId = owned.Id,
                RemotePlexMediaId = remoteTracks[0].Id,
                OwnedPlexMediaId = ownedTrack.Id,
                MatchType = PlexMediaComparisonMatchType.MusicBrainzReleaseTrackId,
                ComparedAt = DateTime.UtcNow,
            }
        );
        await dbContext.SaveChangesAsync(CancellationToken);
        Mock.Mock<ICommandExecutor>()
            .Setup(x =>
                x.Send(
                    It.Is<ApplyComparisonStateCommand>(c =>
                        c.MediaType == PlexMediaType.MusicArtist && c.PlexLibraryId == remote.Id && c.Items.Count == 4
                    ),
                    CancellationToken
                )
            )
            .Returns<ICommand<Result>, CancellationToken>(
                (cmd, ct) =>
                    new ApplyRemoteMusicComparisonStateCommandHandler(
                        IDbContext,
                        Mock.Mock<IScheduler>().Object
                    ).ExecuteAsync(
                        new ApplyRemoteMusicComparisonStateCommand(((ApplyComparisonStateCommand)cmd).Items, remote.Id),
                        ct
                    )
            )
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(
            new GetMediaDetailByIdEndpointRequest(remoteArtist.Id, PlexMediaType.MusicArtist)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var root = result.Value.ShouldNotBeNull();
        (root.Id, root.Type, root.ComparisonId).ShouldBe(
            (remoteArtist.Id, PlexMediaType.MusicArtist, PlexMediaComparisonState.Partial.ToComparisonId())
        );
        var album = root.Children.ShouldHaveSingleItem();
        (album.Id, album.Type, album.ComparisonId).ShouldBe(
            (remoteAlbum.Id, PlexMediaType.MusicAlbum, PlexMediaComparisonState.Partial.ToComparisonId())
        );
        album
            .Children.OrderBy(x => x.Id)
            .Select(x => (x.Id, x.Type, x.ComparisonId))
            .ShouldBe(
                remoteTracks.Select(x =>
                    (
                        x.Id,
                        PlexMediaType.MusicTrack,
                        (
                            x.Id == remoteTracks[0].Id
                                ? PlexMediaComparisonState.Owned
                                : PlexMediaComparisonState.Missing
                        ).ToComparisonId()
                    )
                )
            );
        Mock.Mock<ICommandExecutor>().Verify();
    }
}

public class GetMediaDetailByIdConnectionIndependenceUnitTests
    : BaseEndpointUnitTest<GetMediaDetailByIdEndpoint, GetMediaDetailByIdEndpointRequest, ResultDTO<PlexMediaDTO>>
{
    [Test]
    [Arguments(PlexMediaType.Movie, true, true)]
    [Arguments(PlexMediaType.Movie, false, true)]
    [Arguments(PlexMediaType.Movie, true, false)]
    [Arguments(PlexMediaType.TvShow, true, true)]
    [Arguments(PlexMediaType.TvShow, false, true)]
    [Arguments(PlexMediaType.TvShow, true, false)]
    [Arguments(PlexMediaType.MusicArtist, true, true)]
    [Arguments(PlexMediaType.MusicArtist, false, true)]
    [Arguments(PlexMediaType.MusicArtist, true, false)]
    [Arguments(PlexMediaType.PhotoAlbum, true, true)]
    [Arguments(PlexMediaType.PhotoAlbum, false, true)]
    [Arguments(PlexMediaType.PhotoAlbum, true, false)]
    [Arguments(PlexMediaType.OtherVideos, true, true)]
    [Arguments(PlexMediaType.OtherVideos, false, true)]
    [Arguments(PlexMediaType.OtherVideos, true, false)]
    public async Task ShouldReturnPersistedDetailWithoutConnectionOrTokenReads_WhenConnectionStateVaries(
        PlexMediaType type,
        bool online,
        bool hasToken
    )
    {
        // Arrange
        var fixture = await ArrangeDetailAsync(type, online, hasToken);
        var dbContext = IDbContext;
        var connectionString = ((DbContext)dbContext).Database.GetConnectionString();
        var commands = new ConcurrentQueue<string>();
        var commandSubscriptions = new System.Reactive.Disposables.CompositeDisposable();
        var listeners = DiagnosticListener
            .AllListeners.Where(listener => listener.Name == "Microsoft.EntityFrameworkCore")
            .Subscribe(listener =>
                commandSubscriptions.Add(
                    listener
                        .Select(entry => entry.Value!)
                        .OfType<CommandExecutedEventData>()
                        .Where(command => command.Context?.Database.GetConnectionString() == connectionString)
                        .Subscribe(command => commands.Enqueue(command.Command.CommandText))
                )
            );
        using var subscriptions = new System.Reactive.Disposables.CompositeDisposable(listeners, commandSubscriptions);
        if (type is PlexMediaType.Movie or PlexMediaType.TvShow or PlexMediaType.MusicArtist)
        {
            var expectedIds = type switch
            {
                PlexMediaType.Movie => new[] { fixture.Id },
                PlexMediaType.TvShow => new[] { fixture.Id }.Concat(fixture.GrandchildIds).ToArray(),
                _ => new[] { fixture.Id }.Concat(fixture.ChildIds).Concat(fixture.GrandchildIds).ToArray(),
            };
            var expectedTypes = type switch
            {
                PlexMediaType.Movie => new[] { PlexMediaType.Movie },
                PlexMediaType.TvShow => new[] { PlexMediaType.TvShow, PlexMediaType.Episode },
                _ => new[] { PlexMediaType.MusicArtist, PlexMediaType.MusicAlbum, PlexMediaType.MusicTrack },
            };
            Mock.Mock<ICommandExecutor>()
                .Setup(x =>
                    x.Send(
                        It.Is<ApplyComparisonStateCommand>(command =>
                            command.MediaType == type
                            && command.PlexLibraryId == fixture.LibraryId
                            && command.Items.Select(item => item.Id).SequenceEqual(expectedIds)
                            && command.Items.Select(item => item.Type).SequenceEqual(expectedTypes)
                        ),
                        CancellationToken
                    )
                )
                .Returns<ICommand<Result>, CancellationToken>(
                    (command, ct) =>
                    {
                        var items = ((ApplyComparisonStateCommand)command).Items;
                        var scheduler = Mock.Mock<IScheduler>().Object;
                        return type switch
                        {
                            PlexMediaType.Movie => new ApplyOwnedMovieComparisonStateCommandHandler(
                                dbContext,
                                Mock.Container.Resolve<ILogger>(),
                                scheduler
                            ).ExecuteAsync(new ApplyOwnedMovieComparisonStateCommand(items, fixture.LibraryId), ct),
                            PlexMediaType.TvShow => new ApplyOwnedTvShowComparisonStateCommandHandler(
                                dbContext,
                                Mock.Container.Resolve<ILogger>(),
                                scheduler
                            ).ExecuteAsync(new ApplyOwnedTvShowComparisonStateCommand(items, fixture.LibraryId), ct),
                            _ => new ApplyOwnedMusicComparisonStateCommandHandler(dbContext, scheduler).ExecuteAsync(
                                new ApplyOwnedMusicComparisonStateCommand(items, fixture.LibraryId),
                                ct
                            ),
                        };
                    }
                )
                .Verifiable(Times.Once());
        }

        // Act
        var response = await TestEndpointHandleAsync(new GetMediaDetailByIdEndpointRequest(fixture.Id, type));

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var dto = result.Value.ShouldNotBeNull();
        (dto.Id, dto.Type, dto.PlexLibraryId, dto.PlexServerId, dto.Title, dto.MediaSize).ShouldBe(
            (fixture.Id, type, fixture.LibraryId, fixture.ServerId, fixture.Title, fixture.MediaSize)
        );
        dto.Children.Select(x => x.Id).ShouldBe(fixture.ChildIds);
        dto.Children.SelectMany(x => x.Children).Select(x => x.Id).ShouldBe(fixture.GrandchildIds);
        new[] { dto }
            .Concat(dto.Children)
            .Concat(dto.Children.SelectMany(x => x.Children))
            .SelectMany(x => x.MediaData)
            .Select(x => x.Id)
            .Order()
            .ShouldBe(fixture.MediaIds.Order());
        dto.ComparisonId.ShouldBe(PlexMediaComparisonState.NotCompared.ToComparisonId());
        commands.ShouldContain(sql => sql.Contains($"\"{fixture.TableName}\""));
        commands.ShouldAllBe(sql => !sql.Contains("\"PlexServerConnections\""));
        commands.ShouldAllBe(sql => !sql.Contains("\"PlexServerStatuses\""));
        commands.ShouldAllBe(sql => !sql.Contains("\"AuthToken\""));
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()),
                type is PlexMediaType.Movie or PlexMediaType.TvShow or PlexMediaType.MusicArtist
                    ? Times.Once()
                    : Times.Never()
            );
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    public async Task ShouldReturnNotFound_WhenMovieOrTvShowDoesNotExist(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(62512, _ => { });

        // Act
        var response = await TestEndpointHandleAsync(new GetMediaDetailByIdEndpointRequest(int.MaxValue, type));

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(404);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ApplyComparisonStateCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    private async Task<DetailFixture> ArrangeDetailAsync(PlexMediaType type, bool online, bool hasToken)
    {
        await SetupDatabase(62510, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = 1;
            config.MovieCount = 1;
            config.PlexTvShowLibraryCount = 1;
            config.TvShowCount = 1;
            config.TvShowSeasonCount = 1;
            config.TvShowEpisodeCount = 1;
            config.PlexMusicLibraryCount = 1;
            config.MusicArtistCount = 1;
            config.MusicAlbumCount = 1;
            config.MusicTrackCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
            config.PhotoClipCount = 1;
            config.PlexOtherVideoLibraryCount = 1;
            config.OtherVideoCount = 1;
        });
        var dbContext = IDbContext;
        await dbContext.PlexServerStatuses.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsSuccessful, online),
            CancellationToken
        );
        await dbContext.PlexAccounts.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsValidated, hasToken),
            CancellationToken
        );
        var connections = await dbContext
            .PlexServerConnections.Include(x => x.LatestConnectionStatus)
            .ToListAsync(CancellationToken);
        connections.Select(x => x.IsOnline).ShouldBe([online]);
        var tokens = await dbContext
            .PlexAccountServers.Where(x => x.PlexAccount!.IsValidated && x.PlexAccount.IsEnabled)
            .Select(x => x.AuthToken)
            .ToListAsync(CancellationToken);
        tokens.ShouldBe(hasToken ? ["FAKE_AUTH_TOKEN"] : []);
        return type switch
        {
            PlexMediaType.Movie => await LoadMovieFixtureAsync(dbContext),
            PlexMediaType.TvShow => await LoadTvShowFixtureAsync(dbContext),
            PlexMediaType.MusicArtist => await LoadMusicFixtureAsync(dbContext),
            PlexMediaType.PhotoAlbum => await LoadPhotoFixtureAsync(dbContext),
            PlexMediaType.OtherVideos => await LoadOtherVideoFixtureAsync(dbContext),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
    }

    private async Task<DetailFixture> LoadMovieFixtureAsync(IReaparrDbContext dbContext)
    {
        var movie = await dbContext.PlexMovies.IncludeAll().SingleAsync(CancellationToken);
        return new DetailFixture(
            movie.Id,
            movie.PlexLibraryId,
            movie.PlexServerId,
            movie.Title,
            movie.MediaSize,
            [],
            [],
            movie.MediaDataList.Select(x => x.Id).ToArray(),
            nameof(PlexMovie)
        );
    }

    private async Task<DetailFixture> LoadTvShowFixtureAsync(IReaparrDbContext dbContext)
    {
        var show = await dbContext
            .PlexTvShows.Include(x => x.Seasons)
                .ThenInclude(x => x.Episodes)
                    .ThenInclude(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var season = show.Seasons.ShouldHaveSingleItem();
        var episode = season.Episodes.ShouldHaveSingleItem();
        return new DetailFixture(
            show.Id,
            show.PlexLibraryId,
            show.PlexServerId,
            show.Title,
            show.MediaSize,
            [season.Id],
            [episode.Id],
            episode.MediaDataList.Select(x => x.Id).ToArray(),
            nameof(IReaparrDbContext.PlexTvShows)
        );
    }

    private async Task<DetailFixture> LoadMusicFixtureAsync(IReaparrDbContext dbContext)
    {
        var artist = await dbContext
            .PlexMusicArtists.Include(x => x.Albums)
                .ThenInclude(x => x.Tracks)
                    .ThenInclude(x => x.MediaDataList)
            .SingleAsync(CancellationToken);
        var album = artist.Albums.ShouldHaveSingleItem();
        var track = album.Tracks.ShouldHaveSingleItem();
        return new DetailFixture(
            artist.Id,
            artist.PlexLibraryId,
            artist.PlexServerId,
            artist.Title,
            artist.MediaSize,
            [album.Id],
            [track.Id],
            track.MediaDataList.Select(x => x.Id).ToArray(),
            nameof(IReaparrDbContext.PlexMusicArtists)
        );
    }

    private async Task<DetailFixture> LoadPhotoFixtureAsync(IReaparrDbContext dbContext)
    {
        var album = await dbContext
            .PlexPhotoAlbums.Include(x => x.Memberships)
                .ThenInclude(x => x.PlexPhotoMediaData)
            .SingleAsync(CancellationToken);
        var files = album.Memberships.Select(x => x.PlexPhotoMediaData!).OrderByNatural(x => x.Title).ToList();
        files.Count.ShouldBe(2);
        return new DetailFixture(
            album.Id,
            album.PlexLibraryId,
            album.PlexServerId,
            album.Title,
            files.Sum(x => x.Size),
            files.Select(x => x.Id).ToArray(),
            [],
            [],
            nameof(IReaparrDbContext.PlexPhotoAlbums)
        );
    }

    private async Task<DetailFixture> LoadOtherVideoFixtureAsync(IReaparrDbContext dbContext)
    {
        var video = await dbContext.PlexOtherVideos.Include(x => x.MediaDataList).SingleAsync(CancellationToken);
        return new DetailFixture(
            video.Id,
            video.PlexLibraryId,
            video.PlexServerId,
            video.Title,
            video.MediaSize,
            [],
            [],
            video.MediaDataList.Select(x => x.Id).ToArray(),
            nameof(IReaparrDbContext.PlexOtherVideos)
        );
    }

    private sealed record DetailFixture(
        int Id,
        int LibraryId,
        int ServerId,
        string Title,
        long MediaSize,
        int[] ChildIds,
        int[] GrandchildIds,
        int[] MediaIds,
        string TableName
    );
}
