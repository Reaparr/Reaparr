using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml.Linq;
using BencodeNET.Objects;
using BencodeNET.Parsing;
using BencodeNET.Torrents;
using Microsoft.AspNetCore.WebUtilities;
using Reaparr.PublicAPI;

namespace Reaparr.IntegrationTests;

public class TorrentIdentityIntegrationTests : BaseIntegrationTests
{
    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.Episode)]
    public async Task ShouldRoundTripTorrent_WhenMetadataMatchesSource(PlexMediaType mediaType)
    {
        // Arrange
        using var container = await CreatePausedContainer(1, 0);
        var dbContext = container.DbContext;
        var (metadata, source) = await GetSource(dbContext, mediaType);
        var integration =
            mediaType == PlexMediaType.Movie
                ? await dbContext
                    .RadarrIntegrations.Select(x => new
                    {
                        x.Id,
                        x.TorznabApiKey,
                        x.QBittorrentApiKey,
                        x.Category,
                    })
                    .SingleAsync(CancellationToken)
                : await dbContext
                    .SonarrIntegrations.Select(x => new
                    {
                        x.Id,
                        x.TorznabApiKey,
                        x.QBittorrentApiKey,
                        x.Category,
                    })
                    .SingleAsync(CancellationToken);
        using var client = container.GetApiClient();

        // Act
        using var generation = await client.GetAsync(
            BuildDownloadUrl(integration.Id, integration.TorznabApiKey, metadata),
            CancellationToken
        );
        var bytes = await generation.Content.ReadAsByteArrayAsync(CancellationToken);
        var torrent = new BencodeParser().Parse<Torrent>(new MemoryStream(bytes));
        var hash = torrent.GetInfoHash();
        using var upload = new MultipartFormDataContent();
        upload.Add(new ByteArrayContent(bytes), "torrents", "release.torrent");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            integration.QBittorrentApiKey
        );
        using var addition = await client.PostAsync(
            $"/api/public/integrations/{integration.Id}/download-client/api/v2/torrents/add",
            upload,
            CancellationToken
        );
        using var info = await client.GetAsync(
            $"/api/public/integrations/{integration.Id}/download-client/api/v2/torrents/info?hashes={hash}",
            CancellationToken
        );

        // Assert
        generation.StatusCode.ShouldBe(HttpStatusCode.OK);
        generation.Content.Headers.ContentType!.MediaType.ShouldBe("application/x-bittorrent");
        torrent.File.FileName.ShouldBe($"{source.GetFileName}.torrent");
        torrent.File.FileSize.ShouldBe(source.Size);
        addition.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await addition.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Ok.");
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var files = await ReadFiles(after, mediaType);
        files
            .Select(x =>
                (
                    x.PlexApiRatingKey,
                    x.PlexApiMediaId,
                    x.PlexApiPartId,
                    x.PlexLibraryId,
                    x.PlexServerId,
                    x.SonarrIntegrationId,
                    x.RadarrIntegrationId,
                    x.HashId
                )
            )
            .ShouldBe([
                (
                    source.PlexApiRatingKey,
                    source.PlexApiMediaId,
                    source.PlexApiPartId,
                    source.PlexLibraryId,
                    source.PlexServerId,
                    mediaType == PlexMediaType.Episode ? integration.Id : null,
                    mediaType == PlexMediaType.Movie ? integration.Id : null,
                    (string?)hash
                ),
            ]);
        var parentIds =
            mediaType == PlexMediaType.Movie
                ? await after.DownloadTaskMovie.Select(x => x.Id).ToArrayAsync(CancellationToken)
                : await after.DownloadTaskTvShowEpisode.Select(x => x.Id).ToArrayAsync(CancellationToken);
        files.Select(GetParentId).ShouldBe(parentIds);
        (
            await ReadFiles(after, mediaType == PlexMediaType.Movie ? PlexMediaType.Episode : PlexMediaType.Movie)
        ).ShouldBeEmpty();
        info.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var infoJson = JsonDocument.Parse(await info.Content.ReadAsStringAsync(CancellationToken));
        infoJson
            .RootElement.EnumerateArray()
            .Select(x =>
                (
                    x.GetProperty("hash").GetString(),
                    x.GetProperty("state").GetString(),
                    x.GetProperty("category").GetString()
                )
            )
            .ShouldBe([((string?)hash, (string?)"queuedDL", (string?)integration.Category)]);
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.Episode)]
    public async Task ShouldQueueOnlyTheAdvertisedPart_WhenGrabbingAndReplayingMultipartSearchResults(
        PlexMediaType type
    )
    {
        // Arrange: the other show has the same special; the target also has a regular S01E02.
        var movie = type == PlexMediaType.Movie;
        using var container = await CreateContainer(new Seed(8684), config =>
            config.DatabaseOptions = x =>
            {
                x.PlexServerCount = 1;
                x.PlexAccountCount = 1;
                x.PlexMovieLibraryCount = movie ? 1 : 0;
                x.MovieCount = movie ? 2 : 0;
                x.RadarrIntegrationCount = movie ? 1 : 0;
                x.PlexTvShowLibraryCount = movie ? 0 : 1;
                x.TvShowCount = movie ? 0 : 2;
                x.TvShowSeasonCount = 2;
                x.TvShowEpisodeCount = 2;
                x.SonarrIntegrationCount = movie ? 0 : 1;
            }
        );
        using var db = container.DbContext;
        await db.PlexServers.ExecuteUpdateAsync(
            x =>
                x.SetProperty(s => s.IsEnabled, true)
                    .SetProperty(s => s.OwnedOverride, false)
                    .SetProperty(s => s.IsDownloadsPausedByUser, false),
            CancellationToken
        );
        var integration = movie
            ? await db
                .RadarrIntegrations.Select(x => new
                {
                    x.Id,
                    x.TorznabApiKey,
                    x.QBittorrentApiKey,
                })
                .SingleAsync(CancellationToken)
            : await db
                .SonarrIntegrations.Select(x => new
                {
                    x.Id,
                    x.TorznabApiKey,
                    x.QBittorrentApiKey,
                })
                .SingleAsync(CancellationToken);
        BasePlexMediaData first;
        BasePlexMediaData second;
        int mediaId;
        string selector;
        if (movie)
        {
            var movies = await db.PlexMovies.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
            movies.Select(x => x.Guid_TMDB).Distinct().Count().ShouldBe(2);
            mediaId = movies[0].Id;
            selector = $"t=movie&tmdbid={movies[0].Guid_TMDB!.Value}&cat=2000";
            first = await db.PlexMovieData.SingleAsync(x => x.PlexMovieId == mediaId, CancellationToken);
            var part = FakeData.GetPlexMovieMediaData(new Seed(8685)).Generate();
            part.PlexMovieId = mediaId;
            db.PlexMovieData.Add(part);
            second = part;
        }
        else
        {
            var shows = await db.PlexTvShows.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
            shows.Select(x => x.Guid_TVDB).Distinct().Count().ShouldBe(2);
            (
                await db.PlexTvShowSeason.ExecuteUpdateAsync(
                    x => x.SetProperty(s => s.SeasonNumber, s => s.SeasonNumber - 1),
                    CancellationToken
                )
            ).ShouldBe(4);
            var episodes = await db
                .PlexTvShowEpisodes.Where(x => x.EpisodeNumber == 2)
                .Select(x => new
                {
                    x.Id,
                    x.TvShowId,
                    x.TvShowSeason!.SeasonNumber,
                })
                .ToArrayAsync(CancellationToken);
            episodes.Length.ShouldBe(4);
            mediaId = episodes.Single(x => x.TvShowId == shows[0].Id && x.SeasonNumber == 0).Id;
            selector = $"t=tvsearch&tvdbid={shows[0].Guid_TVDB!.Value}&season=00&ep=2&cat=5000";
            first = await db.PlexTvShowEpisodeData.SingleAsync(
                x => x.PlexTvShowEpisodeId == mediaId,
                CancellationToken
            );
            var part = FakeData.GetPlexTvShowEpisodeMediaData(new Seed(8686)).Generate();
            part.PlexTvShowEpisodeId = mediaId;
            db.PlexTvShowEpisodeData.Add(part);
            second = part;
        }
        db.Entry(second)
            .CurrentValues.SetValues(
                new
                {
                    first.PlexApiRatingKey,
                    first.PlexApiMediaId,
                    first.PlexServerId,
                    first.PlexLibraryId,
                    first.VideoQuality,
                    PlexApiPartId = first.PlexApiPartId + 1000000,
                    Size = first.Size + 321,
                    OriginalFilename = first.GetFileName,
                    Key = "/library/parts/8686/file.mkv",
                }
            );
        await db.SaveChangesAsync(CancellationToken);
        var parts = new[] { first, second };
        var route = $"/api/public/integrations/{integration.Id}";
        using var indexer = container.GetApiClient();
        using var client = container.GetApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            integration.QBittorrentApiKey
        );

        // Act: follow the actual advertised links, not URLs constructed from the expected database IDs.
        using var search = await indexer.GetAsync(
            $"{route}/indexer/api?{selector}&apikey={integration.TorznabApiKey}",
            CancellationToken
        );
        search.StatusCode.ShouldBe(HttpStatusCode.OK);
        var channel = XDocument
            .Parse(await search.Content.ReadAsStringAsync(CancellationToken))
            .Root!.Element("channel")!;
        channel.Elements().Single(x => x.Name.LocalName == "response").Attribute("total")!.Value.ShouldBe("2");
        var items = channel.Elements("item").ToDictionary(item => long.Parse(item.Element("size")!.Value));
        items.Keys.Order().ShouldBe(new[] { first.Size, second.Size });
        var releases = new Dictionary<long, (byte[] Bytes, string Hash)>();
        foreach (var part in parts)
        {
            var item = items[part.Size];
            var link = item.Element("link")!.Value;
            var enclosure = item.Element("enclosure")!;
            enclosure.Attribute("url")!.Value.ShouldBe(link);
            enclosure.Attribute("length")!.Value.ShouldBe(part.Size.ToString());
            var query = QueryHelpers.ParseQuery(new Uri(link).Query);
            var metadata = CreateMetadata(part, mediaId, type);
            foreach (var field in metadata.Values)
                query[field.Key].Single().ShouldBe(field.Value);
            using var response = await indexer.GetAsync(link, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.ShouldBe("application/x-bittorrent");
            var bytes = await response.Content.ReadAsByteArrayAsync(CancellationToken);
            var torrent = new BencodeParser().Parse<Torrent>(new MemoryStream(bytes));
            torrent.ExtraFields.ToTorrentMetadataDTO().ShouldBe(metadata);
            (torrent.File.FileName, torrent.File.FileSize).ShouldBe(($"{part.GetFileName}.torrent", part.Size));
            releases.Add(part.PlexApiPartId, (bytes, torrent.GetInfoHash()));
        }
        releases.Values.Select(x => x.Hash).Distinct().Count().ShouldBe(2);
        (
            await db.PlexServers.ExecuteUpdateAsync(
                x => x.SetProperty(s => s.IsDownloadsPausedByUser, true),
                CancellationToken
            )
        ).ShouldBe(1);
        (await ReadFiles(db, type)).ShouldBeEmpty();

        // Assert each boundary: first grab, identical replay, then the previously unselected sibling.
        DownloadTaskFileBase? retained = null;
        int? retainedLogId = null;
        foreach (var part in new[] { second, second, first })
        {
            using var upload = new MultipartFormDataContent();
            upload.Add(new ByteArrayContent(releases[part.PlexApiPartId].Bytes), "torrents", "release.torrent");
            using var addition = await client.PostAsync(
                $"{route}/download-client/api/v2/torrents/add",
                upload,
                CancellationToken
            );
            addition.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await addition.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Ok.");
            using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
            var files = await ReadFiles(after, type);
            var expected = part == first ? parts : new[] { second };
            files
                .OrderBy(x => x.PlexApiPartId)
                .Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.DataTotal, x.HashId, x.FileLocationUrl))
                .ShouldBe(
                    expected.Select(x =>
                        (x.PlexApiMediaId, x.PlexApiPartId, x.Size, (string?)releases[x.PlexApiPartId].Hash, x.Key)
                    )
                );
            var parentId = movie
                ? await after.DownloadTaskMovie.Select(x => x.Id).SingleAsync(CancellationToken)
                : await after.DownloadTaskTvShowEpisode.Select(x => x.Id).SingleAsync(CancellationToken);
            foreach (var file in files)
            {
                GetParentId(file).ShouldBe(parentId);
                file.DownloadStatus.ShouldBe(DownloadStatus.Queued);
                file.DirectoryMeta.KeepCompletedInDownloadFolder.ShouldBeTrue();
                file.RadarrIntegrationId.ShouldBe(movie ? integration.Id : null);
                file.SonarrIntegrationId.ShouldBe(movie ? null : integration.Id);
                file.FileName.ShouldBe(
                    $"{Path.GetFileNameWithoutExtension(first.GetFileName)}.part{file.PlexApiPartId}{Path.GetExtension(first.GetFileName)}"
                );
            }
            var logs = movie
                ? await after
                    .DownloadTaskMovieFileLogs.Select(x => new
                    {
                        x.Id,
                        x.DownloadTaskFileId,
                        Parent = x.DownloadTaskMovieId,
                        x.Status,
                    })
                    .ToListAsync(CancellationToken)
                : await after
                    .DownloadTaskTvShowEpisodeFileLogs.Select(x => new
                    {
                        x.Id,
                        x.DownloadTaskFileId,
                        Parent = x.DownloadTaskTvShowEpisodeId,
                        x.Status,
                    })
                    .ToListAsync(CancellationToken);
            logs.Select(x => x.DownloadTaskFileId).Order().ShouldBe(files.Select(x => x.Id).Order());
            logs.ShouldAllBe(x => x.Parent == parentId && x.Status == DownloadStatus.Queued);
            var selected = files.Single(x => x.PlexApiPartId == second.PlexApiPartId);
            retained ??= selected;
            ToFileState(selected).ShouldBe(ToFileState(retained));
            var logId = logs.Single(x => x.DownloadTaskFileId == selected.Id).Id;
            retainedLogId ??= logId;
            logId.ShouldBe(retainedLogId.Value);
        }
    }

    [Test]
    public async Task ShouldAssociateOnlyTheNewPart_WhenRadarrSubmitsAnotherPartOfTheSameMovie()
    {
        // Arrange
        using var container = await CreatePausedContainer(1, 0);
        var db = container.DbContext;
        var integration = await db.RadarrIntegrations.SingleAsync(CancellationToken);
        var original = await db.PlexMovieData.SingleAsync(CancellationToken);
        using var client = container.GetApiClient();
        var url = $"/api/public/integrations/{integration.Id}/download-client/api/v2/torrents/add";
        var authorization = new AuthenticationHeaderValue("Bearer", integration.QBittorrentApiKey);
        var originalBytes = CreateTorrentBytes(CreateMetadata(original, original.PlexMovieId, PlexMediaType.Movie));
        var originalHash = new BencodeParser().Parse<Torrent>(new MemoryStream(originalBytes)).GetInfoHash();
        using var first = new MultipartFormDataContent();
        first.Add(new ByteArrayContent(originalBytes), "torrents", "original.torrent");
        client.DefaultRequestHeaders.Authorization = authorization;
        using var initial = await client.PostAsync(url, first, CancellationToken);
        initial.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await initial.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Ok.");
        var retained = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        (retained.PlexApiPartId, retained.HashId, retained.RadarrIntegrationId).ShouldBe(
            (original.PlexApiPartId, originalHash, (Guid?)integration.Id)
        );
        var before = await db.DownloadTaskMovieFileLogs.SingleAsync(CancellationToken);
        before.DownloadTaskFileId.ShouldBe(retained.Id);
        var added = FakeData.GetPlexMovieMediaData(new Seed(8683)).Generate();
        db.Entry(added)
            .CurrentValues.SetValues(
                new
                {
                    original.PlexMovieId,
                    original.PlexLibraryId,
                    original.PlexServerId,
                    original.PlexApiRatingKey,
                    original.PlexApiMediaId,
                    original.VideoQuality,
                    PlexApiPartId = original.PlexApiPartId + 1,
                    OriginalFilename = "movie.cd2.mkv",
                    Key = "/library/parts/8683/file.mkv",
                }
            );
        db.PlexMovieData.Add(added);
        await db.SaveChangesAsync(CancellationToken);
        var metadata = CreateMetadata(added, added.PlexMovieId, PlexMediaType.Movie);
        using var indexer = container.GetApiClient();
        using var generation = await indexer.GetAsync(
            BuildDownloadUrl(integration.Id, integration.TorznabApiKey, metadata),
            CancellationToken
        );
        generation.StatusCode.ShouldBe(HttpStatusCode.OK);
        var bytes = await generation.Content.ReadAsByteArrayAsync(CancellationToken);
        var hash = new BencodeParser().Parse<Torrent>(new MemoryStream(bytes)).GetInfoHash();
        hash.ShouldNotBe(originalHash);
        using var upload = new MultipartFormDataContent();
        upload.Add(new ByteArrayContent(bytes), "torrents", "second.torrent");

        // Act
        using var addition = await client.PostAsync(url, upload, CancellationToken);

        // Assert
        addition.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await addition.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Ok.");
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        var root = await after.DownloadTaskMovie.Include(x => x.Children).SingleAsync(CancellationToken);
        (root.Id, root.RadarrIntegrationId, root.SonarrIntegrationId).ShouldBe(
            (retained.ParentId, (Guid?)integration.Id, (Guid?)null)
        );
        ToFileState(root.Children.Single(x => x.Id == retained.Id)).ShouldBe(ToFileState(retained));
        var restored = root.Children.Single(x => x.Id != retained.Id);
        ToFileState(restored)
            .ShouldBe(
                (
                    restored.Id,
                    root.Id,
                    (string?)hash,
                    added.PlexApiRatingKey,
                    added.PlexApiMediaId,
                    added.PlexApiPartId,
                    added.PlexLibraryId,
                    added.PlexServerId,
                    (Guid?)null,
                    (Guid?)integration.Id
                )
            );
        root.Children.ShouldAllBe(x =>
            x.DownloadStatus == DownloadStatus.Queued && x.DirectoryMeta.KeepCompletedInDownloadFolder
        );
        var logs = await after.DownloadTaskMovieFileLogs.ToListAsync(CancellationToken);
        logs.Single(x => x.DownloadTaskFileId == retained.Id).Id.ShouldBe(before.Id);
        logs.Single(x => x.DownloadTaskFileId == restored.Id).DownloadTaskMovieId.ShouldBe(root.Id);
        logs.Count.ShouldBe(2);
    }

    [Test]
    public async Task ShouldRejectMixedMovieIdentityAtGenerationAndUpload_WithoutTasksOrControlHashChanges()
    {
        // Arrange
        using var container = await CreatePausedContainer(2, 1);
        var dbContext = container.DbContext;
        var integration = await dbContext.RadarrIntegrations.SingleAsync(CancellationToken);
        var sources = await dbContext.PlexMovieData.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        sources.Length.ShouldBe(2);
        var source = sources[0];
        var other = sources[1];
        source.PlexMovieId.ShouldNotBe(other.PlexMovieId);
        source.PlexApiPartId.ShouldNotBe(other.PlexApiPartId);
        (source.PlexLibraryId, source.PlexServerId).ShouldBe((other.PlexLibraryId, other.PlexServerId));
        var metadata = CreateMetadata(source, other.PlexMovieId, PlexMediaType.Movie);
        var control = await dbContext.DownloadTaskMovieFile.AsTracking().SingleAsync(CancellationToken);
        control.RadarrIntegrationId = integration.Id;
        control.UpdateInitProperty(nameof(control.HashId), "control-hash");
        control.UpdateInitProperty(nameof(control.PlexApiRatingKey), source.PlexApiRatingKey);
        control.UpdateInitProperty(nameof(control.PlexApiMediaId), source.PlexApiMediaId);
        control.UpdateInitProperty(nameof(control.PlexApiPartId), source.PlexApiPartId);
        var parent = await dbContext.DownloadTaskMovie.AsTracking().SingleAsync(CancellationToken);
        parent.RadarrIntegrationId = integration.Id;
        parent.UpdateInitProperty(nameof(parent.PlexApiRatingKey), source.PlexApiRatingKey);
        await dbContext.SaveChangesAsync(CancellationToken);
        var beforeFiles = (await ReadFiles(dbContext, PlexMediaType.Movie)).Select(ToFileState).ToArray();
        beforeFiles
            .Select(x => (x.HashId, x.RadarrIntegrationId))
            .ShouldBe([((string?)"control-hash", (Guid?)integration.Id)]);
        var beforeParents = await ReadMovieParents(dbContext);
        using var client = container.GetApiClient();

        // Act
        using var generation = await client.GetAsync(
            BuildDownloadUrl(integration.Id, integration.TorznabApiKey, metadata),
            CancellationToken
        );
        using var upload = new MultipartFormDataContent();
        upload.Add(new ByteArrayContent(CreateTorrentBytes(metadata)), "torrents", "forged.torrent");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            integration.QBittorrentApiKey
        );
        using var addition = await client.PostAsync(
            $"/api/public/integrations/{integration.Id}/download-client/api/v2/torrents/add",
            upload,
            CancellationToken
        );

        // Assert
        generation.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await generation.Content.ReadAsByteArrayAsync(CancellationToken)).ShouldBeEmpty();
        addition.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = JsonDocument.Parse(await addition.Content.ReadAsStringAsync(CancellationToken));
        var errors = error.RootElement.GetProperty("errors").EnumerateArray().ToArray();
        errors.Length.ShouldBe(1);
        errors
            .Single()
            .GetProperty("metadata")
            .GetProperty(nameof(TorrentMetadataDTO.DataId))
            .GetString()
            .ShouldBe(
                "DataId, PartId, MediaId, PlexApiPartId, LibraryId, and ServerId must identify the same media source."
            );
        using var after = await container.Resolve<IReaparrDbContextFactory>().CreateAsync();
        (await ReadFiles(after, PlexMediaType.Movie)).Select(ToFileState).ShouldBe(beforeFiles);
        (await ReadMovieParents(after)).ShouldBe(beforeParents);
        (await ReadFiles(after, PlexMediaType.Episode)).ShouldBeEmpty();
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.Episode)]
    public async Task ShouldRejectCachedGrab_WhenServerBecomesOwned(PlexMediaType mediaType)
    {
        using var container = await CreatePausedContainer(1, 0);
        var db = container.DbContext;
        var (metadata, _) = await GetSource(db, mediaType);
        var integration =
            mediaType == PlexMediaType.Movie
                ? await db
                    .RadarrIntegrations.Select(x => new
                    {
                        x.Id,
                        x.TorznabApiKey,
                        x.QBittorrentApiKey,
                    })
                    .SingleAsync(CancellationToken)
                : await db
                    .SonarrIntegrations.Select(x => new
                    {
                        x.Id,
                        x.TorznabApiKey,
                        x.QBittorrentApiKey,
                    })
                    .SingleAsync(CancellationToken);
        using var client = container.GetApiClient();
        var url = BuildDownloadUrl(integration.Id, integration.TorznabApiKey, metadata);
        var cached = await client.GetByteArrayAsync(url, CancellationToken);
        await db.PlexServers.ExecuteUpdateAsync(x => x.SetProperty(s => s.OwnedOverride, true), CancellationToken);
        using var generation = await client.GetAsync(url, CancellationToken);
        generation.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var upload = new MultipartFormDataContent();
        upload.Add(new ByteArrayContent(cached), "torrents", "cached.torrent");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            integration.QBittorrentApiKey
        );
        using var addition = await client.PostAsync(
            $"/api/public/integrations/{integration.Id}/download-client/api/v2/torrents/add",
            upload,
            CancellationToken
        );
        addition.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadFiles(db, mediaType)).ShouldBeEmpty();
    }

    private async Task<BaseContainer> CreatePausedContainer(int movieCount, int existingTasks)
    {
        var container = await CreateContainer(new Seed(8682), config =>
            config.DatabaseOptions = database =>
            {
                database.PlexServerCount = 1;
                database.PlexMovieLibraryCount = 1;
                database.PlexTvShowLibraryCount = 1;
                database.MovieCount = movieCount;
                database.MovieDownloadTasksCount = existingTasks;
                database.TvShowCount = 1;
                database.TvShowSeasonCount = 1;
                database.TvShowEpisodeCount = 1;
                database.RadarrIntegrationCount = 1;
                database.SonarrIntegrationCount = 1;
            }
        );
        await container.DbContext.PlexServers.ExecuteUpdateAsync(
            update =>
                update
                    .SetProperty(x => x.IsEnabled, true)
                    .SetProperty(x => x.OwnedOverride, false)
                    .SetProperty(x => x.IsDownloadsPausedByUser, true),
            CancellationToken
        );
        return container;
    }

    private async Task<(TorrentMetadataDTO Metadata, BasePlexMediaData Source)> GetSource(
        IReaparrDbContext context,
        PlexMediaType mediaType
    )
    {
        if (mediaType == PlexMediaType.Movie)
        {
            var source = await context.PlexMovieData.SingleAsync(CancellationToken);
            return (CreateMetadata(source, source.PlexMovieId, mediaType), source);
        }
        var episode = await context.PlexTvShowEpisodeData.SingleAsync(CancellationToken);
        return (CreateMetadata(episode, episode.PlexTvShowEpisodeId, mediaType), episode);
    }

    private static TorrentMetadataDTO CreateMetadata(BasePlexMediaData source, int mediaId, PlexMediaType mediaType) =>
        new()
        {
            Type = mediaType,
            MediaId = mediaId,
            DataId = source.Id,
            PartId = source.Id,
            PlexApiPartId = source.PlexApiPartId,
            VideoQuality = source.VideoQuality,
            LibraryId = source.PlexLibraryId,
            ServerId = source.PlexServerId,
        };

    private async Task<DownloadTaskFileBase[]> ReadFiles(IReaparrDbContext context, PlexMediaType mediaType)
    {
        if (mediaType == PlexMediaType.Movie)
            return await context.DownloadTaskMovieFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
        return await context.DownloadTaskTvShowEpisodeFile.OrderBy(x => x.Id).ToArrayAsync(CancellationToken);
    }

    private static (
        Guid Id,
        Guid ParentId,
        string? HashId,
        int RatingKey,
        long MediaId,
        long PartId,
        int LibraryId,
        int ServerId,
        Guid? SonarrIntegrationId,
        Guid? RadarrIntegrationId
    ) ToFileState(DownloadTaskFileBase file) =>
        (
            file.Id,
            ParentId: GetParentId(file),
            file.HashId,
            RatingKey: file.PlexApiRatingKey,
            MediaId: file.PlexApiMediaId,
            PartId: file.PlexApiPartId,
            LibraryId: file.PlexLibraryId,
            ServerId: file.PlexServerId,
            file.SonarrIntegrationId,
            file.RadarrIntegrationId
        );

    private static Guid GetParentId(DownloadTaskFileBase file) =>
        file switch
        {
            DownloadTaskMovieFile movie => movie.ParentId,
            DownloadTaskTvShowEpisodeFile episode => episode.ParentId,
            _ => throw new ArgumentOutOfRangeException(nameof(file)),
        };

    private async Task<(
        Guid Id,
        int RatingKey,
        int LibraryId,
        int ServerId,
        Guid? RadarrIntegrationId
    )[]> ReadMovieParents(IReaparrDbContext context) =>
        [
            .. (await context.DownloadTaskMovie.OrderBy(x => x.Id).ToArrayAsync(CancellationToken)).Select(x =>
                (
                    x.Id,
                    RatingKey: x.PlexApiRatingKey,
                    LibraryId: x.PlexLibraryId,
                    ServerId: x.PlexServerId,
                    x.RadarrIntegrationId
                )
            ),
        ];

    private static string BuildDownloadUrl(Guid integrationId, string apiKey, TorrentMetadataDTO metadata)
    {
        var query = string.Join(
            "&",
            metadata.Values.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}")
        );
        return $"/api/public/integrations/{integrationId}/indexer/download?{query}&apikey={Uri.EscapeDataString(apiKey)}";
    }

    private static byte[] CreateTorrentBytes(TorrentMetadataDTO metadata)
    {
        var fields = new BDictionary { ["created by"] = new BString("Reaparr") };
        foreach (var value in metadata.Values)
            fields[value.Key] = new BString(value.Value);
        return new Torrent
        {
            Pieces = new byte[20],
            PieceSize = 32768,
            Trackers =
            [
                ["http://tracker.example.com/announce"],
            ],
            File = new SingleFileInfo { FileName = "forged.mkv", FileSize = 1024 },
            ExtraFields = fields,
        }.EncodeAsBytes();
    }
}
