using System.Net;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Sinks.TestCorrelator;
using MediaTypeHeaderValue = System.Net.Http.Headers.MediaTypeHeaderValue;

namespace Reaparr.Application.UnitTests;

public class GetPhotoAssetImageEndpointUnitTests
    : BaseEndpointUnitTest<GetPhotoAssetImageEndpoint, GetPhotoAssetImageRequest, byte[]>
{
    [Test]
    public async Task ShouldStreamOriginalPartWithoutExposingSourcePath()
    {
        // Arrange
        await SetupDatabase(84001, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        const string sourcePath = "/private/plex/photos/secret/original.jpg";
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SourcePath, sourcePath), CancellationToken);
        var payload = new byte[] { 1, 2, 3, 4 };
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        handler.Responses[0].Content.Headers.ContentLength = payload.Length + 100;
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ContentType.ShouldBe("image/jpeg");
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        result.Endpoint.HttpContext.Response.ContentLength.ShouldBeNull();
        ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray().ShouldBe(payload);
        var cacheControl = result.Endpoint.HttpContext.Response.GetTypedHeaders().CacheControl;
        cacheControl.ShouldNotBeNull();
        cacheControl.Private.ShouldBeTrue();
        cacheControl.Public.ShouldBeFalse();
        cacheControl.NoStore.ShouldBeFalse();
        cacheControl.MaxAge.ShouldBe(TimeSpan.FromDays(3));
        result.Endpoint.HttpContext.Response.Headers.Vary.ToString().ShouldBe("Cookie");
        handler.RequestUris[0].AbsolutePath.ShouldBe(asset.Key);
        handler.RequestUris[0].Query.ShouldContain("X-Plex-Token=");
        handler.RequestUris[0].ToString().ShouldNotContain(sourcePath);
        clientFactory.Verify(x => x.CreateClient(HttpClientModule.PlexThumbnailClientName), Times.Once);
    }

    [Test]
    public async Task ShouldConvertFromOriginalPartWithRequestedDimensionsAndTransparentFormat()
    {
        // Arrange
        await SetupDatabase(84002, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        const string sourcePath = "/private/plex/photos/secret/transparent.png";
        var partKey = $"/library/parts/{asset.PlexApiPartId}/file.png";
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(y => y.SourcePath, sourcePath)
                        .SetProperty(y => y.Key, partKey)
                        .SetProperty(y => y.Container, "png")
                        .SetProperty(y => y.Width, 6000)
                        .SetProperty(y => y.Height, 4000),
                CancellationToken
            );
        dbContext.ClearChangeTracker();
        var payload = new byte[] { 9, 8, 7 };
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Converted,
                Width = 320,
                Height = 240,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ContentType.ShouldBe("image/png");
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray().ShouldBe(payload);
        handler.RequestUris.Count.ShouldBe(1);
        var uri = handler.RequestUris[0];
        uri.AbsolutePath.ShouldBe("/photo/:/transcode");
        var query = QueryHelpers.ParseQuery(uri.Query);
        query["format"].ToString().ShouldBe("png");
        query["width"].ToString().ShouldBe("320");
        query["height"].ToString().ShouldBe("240");
        query["quality"].ToString().ShouldBe("-1");
        query["upscale"].ToString().ShouldBe("0");
        query["minSize"].ToString().ShouldBe("0");
        query["rotate"].ToString().ShouldBe("1");
        query["url"].ToString().ShouldContain(partKey);
        query["url"].ToString().ShouldNotContain("/library/metadata/");
        query["url"].ToString().ShouldContain("X-Plex-Token=");
        uri.ToString().ShouldNotContain(sourcePath);
        clientFactory.Verify(x => x.CreateClient(HttpClientModule.PlexThumbnailClientName), Times.Once);
    }

    [Test]
    public async Task ShouldConvertWithRequestedDimensions_WhenSourceDimensionsAreAbsent()
    {
        // Arrange
        await SetupDatabase(84003, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        const string sourcePath = "/private/plex/photos/secret/unknown-dimensions.jpg";
        var partKey = $"/library/parts/{asset.PlexApiPartId}/unknown-dimensions.jpg";
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(y => y.SourcePath, sourcePath)
                        .SetProperty(y => y.Key, partKey)
                        .SetProperty(y => y.Container, "jpg")
                        .SetProperty(y => y.Width, (int?)null)
                        .SetProperty(y => y.Height, (int?)null),
                CancellationToken
            );
        dbContext.ClearChangeTracker();
        var payload = new byte[] { 5, 6 };
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Converted,
                Width = 320,
                Height = 240,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ContentType.ShouldBe("image/jpeg");
        ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray().ShouldBe(payload);
        handler.RequestUris.Count.ShouldBe(1);
        var uri = handler.RequestUris[0];
        uri.AbsolutePath.ShouldBe("/photo/:/transcode");
        var query = QueryHelpers.ParseQuery(uri.Query);
        query["format"].ToString().ShouldBe("jpg");
        query["width"].ToString().ShouldBe("320");
        query["height"].ToString().ShouldBe("240");
        query["url"].ToString().ShouldContain(partKey);
        query["url"].ToString().ShouldContain("X-Plex-Token=");
        uri.ToString().ShouldNotContain(sourcePath);
        clientFactory.Verify();
    }

    [Test]
    [Arguments(null, "jpg", "image/jpeg")]
    [Arguments("application/octet-stream", "png", "image/png")]
    public async Task ShouldStreamPassiveFallbackImage_WhenUpstreamContentTypeIsMissingOrOctetStream(
        string? upstreamContentType,
        string container,
        string expectedContentType
    )
    {
        // Arrange
        await SetupDatabase(84016, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Container, container), CancellationToken);
        dbContext.ClearChangeTracker();
        byte[] payload = [11, 12, 13, 14];
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        if (upstreamContentType is not null)
            response.Content.Headers.ContentType = new(upstreamContentType);
        var handler = new StubHttpMessageHandler(response);
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ContentType.ShouldBe(expectedContentType);
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray().ShouldBe(payload);
        result.Endpoint.HttpContext.Response.Headers.Vary.ToString().ShouldBe("Cookie");
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldStreamTiffWhenPlexReturnsPassiveTiff()
    {
        // Arrange
        await SetupDatabase(84021, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        byte[] payload = [21, 22, 23];
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        response.Content.Headers.ContentType = new("image/tiff");
        var handler = new StubHttpMessageHandler(response);
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ContentType.ShouldBe("image/tiff");
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray().ShouldBe(payload);
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldConvertSvgAssetToPng_WhenPlexReturnsPassivePng()
    {
        // Arrange
        await SetupDatabase(84019, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        const string sourcePath = "/private/plex/photos/secret/vector.svg";
        var partKey = $"/library/parts/{asset.PlexApiPartId}/vector.svg";
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(
                x =>
                    x.SetProperty(y => y.SourcePath, sourcePath)
                        .SetProperty(y => y.Key, partKey)
                        .SetProperty(y => y.Container, "svg"),
                CancellationToken
            );
        dbContext.ClearChangeTracker();
        byte[] payload = [137, 80, 78, 71, 1, 2];
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        response.Content.Headers.ContentType = new("image/png");
        var handler = new StubHttpMessageHandler(response);
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Converted,
                Width = 320,
                Height = 240,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        result.ContentType.ShouldBe("image/png");
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray().ShouldBe(payload);
        var uri = handler.RequestUris.Single();
        var query = QueryHelpers.ParseQuery(uri.Query);
        query["format"].ToString().ShouldBe("png");
        query["width"].ToString().ShouldBe("320");
        query["height"].ToString().ShouldBe("240");
        uri.ToString().ShouldNotContain(sourcePath);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldRejectWrongKindAndForeignScopeBeforeRequestingPlex()
    {
        // Arrange
        await SetupDatabase(84004, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 2;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
            config.PhotoClipCount = 1;
        });
        var dbContext = IDbContext;
        var libraries = await dbContext
            .PlexLibraries.Where(x => x.Type == PlexMediaType.PhotoAlbum)
            .OrderBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var clip = await dbContext.PlexPhotoMediaData.SingleAsync(
            x => x.PlexLibraryId == libraries[0].Id && x.AssetKind == PhotoAssetKind.VideoClip,
            CancellationToken
        );
        var foreignAsset = await dbContext.PlexPhotoMediaData.FirstAsync(
            x => x.PlexLibraryId == libraries[1].Id && x.AssetKind == PhotoAssetKind.Image,
            CancellationToken
        );
        var handler = new StubHttpMessageHandler();
        var clientFactory = CreateClientFactory(handler, expectedCalls: 0);

        // Act
        var wrongKind = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = clip.PlexLibraryId,
                AssetId = clip.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );
        var foreignScope = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = libraries[0].Id,
                AssetId = foreignAsset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        wrongKind.IsValid.ShouldBeTrue();
        wrongKind.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        foreignScope.IsValid.ShouldBeTrue();
        foreignScope.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        handler.RequestUris.ShouldBeEmpty();
        clientFactory.Verify();
    }

    [Test]
    [Arguments("text/html", PhotoImageRepresentation.Original)]
    [Arguments("image/svg+xml", PhotoImageRepresentation.Original)]
    [Arguments("image/x-unknown", PhotoImageRepresentation.Original)]
    [Arguments("text/html", PhotoImageRepresentation.Converted)]
    [Arguments("image/svg+xml", PhotoImageRepresentation.Converted)]
    [Arguments("image/x-unknown", PhotoImageRepresentation.Converted)]
    public async Task ShouldRejectUnsafeOrUnknownUpstreamContentTypeWithoutStreamingPayload(
        string upstreamContentType,
        PhotoImageRepresentation representation
    )
    {
        // Arrange
        await SetupDatabase(84017, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var attackerPayload = "<svg><script>alert('active')</script></svg>"u8.ToArray();
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(attackerPayload) };
        response.Content.Headers.ContentType = new(upstreamContentType);
        var handler = new StubHttpMessageHandler(response);
        var clientFactory = CreateClientFactory(handler);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = representation,
            Width = representation == PhotoImageRepresentation.Converted ? 320 : null,
            Height = representation == PhotoImageRepresentation.Converted ? 240 : null,
        };

        // Act
        var result = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        result.ContentType.ShouldContain("json");
        result.Endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        result.Endpoint.HttpContext.Response.ContentLength.ShouldBeNull();
        result.Endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
        var responseBody = ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray();
        responseBody.AsSpan().IndexOf(attackerPayload).ShouldBe(-1);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var failure = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                result.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        failure.IsSuccess.ShouldBeFalse();
        failure.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        failure.Errors.Count.ShouldBe(1);
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldRejectDisabledLibraryBeforeRequestingPlex()
    {
        // Arrange
        await SetupDatabase(84005, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        await dbContext
            .PlexLibraries.IgnoreIsEnabledFilter()
            .Where(x => x.Id == asset.PlexLibraryId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        dbContext.ClearChangeTracker();
        var handler = new StubHttpMessageHandler();
        var clientFactory = CreateClientFactory(handler, expectedCalls: 0);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        handler.RequestUris.ShouldBeEmpty();
        clientFactory.Verify();
    }

    [Test]
    [Arguments("svg", null)]
    [Arguments("svg", "application/octet-stream")]
    [Arguments("svgz", null)]
    [Arguments("svgz", "application/octet-stream")]
    public async Task ShouldRejectOriginalSvgContainer_WhenUpstreamContentTypeIsMissingOrOctetStream(
        string container,
        string? upstreamContentType
    )
    {
        // Arrange
        await SetupDatabase(84018, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Container, container), CancellationToken);
        dbContext.ClearChangeTracker();
        var attackerPayload = "<svg><script>alert('active')</script></svg>"u8.ToArray();
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(attackerPayload) };
        if (upstreamContentType is not null)
            response.Content.Headers.ContentType = new(upstreamContentType);
        var handler = new StubHttpMessageHandler(response);
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        result.ContentType.ShouldContain("json");
        result.Endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        result.Endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        result.Endpoint.HttpContext.Response.ContentLength.ShouldBeNull();
        result.Endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
        var responseBody = ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray();
        responseBody.AsSpan().IndexOf(attackerPayload).ShouldBe(-1);
        result.Endpoint.HttpContext.Response.Body.Position = 0;
        var failure = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                result.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        failure.IsSuccess.ShouldBeFalse();
        failure.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        failure.Errors.Count.ShouldBe(1);
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    [Arguments(HttpStatusCode.NotFound, StatusCodes.Status502BadGateway)]
    [Arguments(HttpStatusCode.Unauthorized, HttpCodes.Status601PlexAuthenticationFailed)]
    [Arguments(HttpStatusCode.Forbidden, HttpCodes.Status601PlexAuthenticationFailed)]
    [Arguments(HttpStatusCode.InternalServerError, StatusCodes.Status502BadGateway)]
    public async Task ShouldNotExposeCredentialsOrPaths_WhenPlexFails(HttpStatusCode upstreamStatus, int expectedStatus)
    {
        // Arrange
        await SetupDatabase(84006, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        const string sourcePath = "/private/plex/photos/secret/failure.jpg";
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SourcePath, sourcePath), CancellationToken);
        var token = (await dbContext.GetPlexServerTokenAsync(asset.PlexServerId, CancellationToken)).Value.AuthToken;
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(upstreamStatus) { Content = new StringContent($"{token} {sourcePath}") }
        );
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(expectedStatus);
        result.Endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        result.Endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
        var responseText = System.Text.Encoding.UTF8.GetString(
            ((MemoryStream)result.Endpoint.HttpContext.Response.Body).ToArray()
        );
        responseText.ShouldNotContain(token);
        responseText.ShouldNotContain(sourcePath);
        responseText.ShouldNotContain(asset.Key);
        clientFactory.Verify();
    }

    [Test]
    [Arguments(HttpStatusCode.NoContent, PhotoImageRepresentation.Original, null, null)]
    [Arguments(HttpStatusCode.NoContent, PhotoImageRepresentation.Converted, 320, 240)]
    [Arguments(HttpStatusCode.OK, PhotoImageRepresentation.Original, null, null)]
    [Arguments(HttpStatusCode.OK, PhotoImageRepresentation.Converted, 320, 240)]
    public async Task ShouldRejectEmptyPlexResponseBeforePublishingImageHeaders(
        HttpStatusCode status,
        PhotoImageRepresentation representation,
        int? width,
        int? height
    )
    {
        // Arrange
        await SetupDatabase(84021, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var asset = await IDbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var upstream = new HttpResponseMessage(status) { Content = new ByteArrayContent([]) };
        upstream.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var handler = new StubHttpMessageHandler(upstream);
        var clientFactory = CreateClientFactory(handler);

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = representation,
                Width = width,
                Height = height,
            },
            services => services.AddSingleton(clientFactory.Object)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        var response = result.Endpoint.HttpContext.Response;
        response.Headers.CacheControl.ToString().ShouldBe("no-store");
        response.Headers.ETag.ToString().ShouldBeEmpty();
        response.Body.Position = 0;
        var failure = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        failure.IsSuccess.ShouldBeFalse();
        failure.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        failure.Errors.Single().Message.ShouldBe("Plex could not return the photo image");
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldRejectUnknownRepresentation()
    {
        // Arrange
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = 1,
            AssetId = 1,
            Representation = (PhotoImageRepresentation)99,
        };

        // Act
        var result = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton(Mock.Mock<IHttpClientFactory>().Object)
        );

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
    }

    [Test]
    [Arguments(null, 100)]
    [Arguments(100, null)]
    [Arguments(0, 100)]
    [Arguments(100, 0)]
    [Arguments(4097, 100)]
    [Arguments(100, 4097)]
    public async Task ShouldRejectConvertedDimensionsBeforeRequestingPlex(int? width, int? height)
    {
        // Arrange
        var handler = new StubHttpMessageHandler();
        var clientFactory = CreateClientFactory(handler, expectedCalls: 0);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = 1,
            AssetId = 1,
            Representation = PhotoImageRepresentation.Converted,
            Width = width,
            Height = height,
        };

        // Act
        var result = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));

        // Assert
        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Count.ShouldBe(1);
        handler.RequestUris.ShouldBeEmpty();
        clientFactory.Verify();
    }

    [Test]
    [Arguments("")]
    [Arguments("W/")]
    [Arguments("\"unrelated\", ")]
    [Arguments("*")]
    public async Task ShouldReturnNotModifiedWithoutRequestingPlex_WhenETagMatches(string etagPrefix)
    {
        // Arrange
        await SetupDatabase(84007, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var etag = initial.Endpoint.HttpContext.Response.Headers.ETag.ToString();
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Clear();
        endpoint.HttpContext.Request.Headers.IfNoneMatch = etagPrefix == "*" ? "*" : $"{etagPrefix}{etag}";

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([]);
        endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBe(etag);
        endpoint.HttpContext.Response.GetTypedHeaders().CacheControl!.Private.ShouldBeTrue();
        endpoint.HttpContext.Response.GetTypedHeaders().CacheControl!.MaxAge.ShouldBe(TimeSpan.FromDays(3));
        endpoint.HttpContext.Response.Headers.Vary.ToString().ShouldBe("Cookie");
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldFetchImage_WhenConditionalETagUsesPrePolicyUnversionedValue()
    {
        // Arrange
        await SetupDatabase(84020, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([4, 5, 6]) }
        );
        foreach (var response in handler.Responses)
            response.Content.Headers.ContentType = new("image/jpeg");
        var clientFactory = CreateClientFactory(handler, expectedCalls: 2);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var versionedETag = initial.Endpoint.HttpContext.Response.Headers.ETag.ToString();
        versionedETag.ShouldStartWith("\"v2-");
        var legacyETag = versionedETag.Replace("\"v2-", "\"", StringComparison.Ordinal);
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Clear();
        endpoint.HttpContext.Request.Headers.IfNoneMatch = legacyETag;

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([4, 5, 6]);
        endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBe(versionedETag);
        endpoint.HttpContext.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        endpoint.HttpContext.Response.Headers.Vary.ToString().ShouldBe("Cookie");
        handler.RequestUris.Count.ShouldBe(2);
        clientFactory.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldReturnNewImage_WhenMetadataOrRepresentationChanges(bool changeRepresentation)
    {
        // Arrange
        await SetupDatabase(84008, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
            .ExecuteUpdateAsync(
                x => x.SetProperty(y => y.Width, 6000).SetProperty(y => y.Height, 4000),
                CancellationToken
            );
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([3, 4]) }
        );
        foreach (var response in handler.Responses)
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler, expectedCalls: 2);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var originalETag = initial.Endpoint.HttpContext.Response.Headers.ETag.ToString();
        if (changeRepresentation)
            request = request with { Representation = PhotoImageRepresentation.Converted, Width = 320, Height = 240 };
        else
        {
            var updatedAt = (asset.UpdatedAt ?? asset.AddedAt).AddSeconds(1);
            await dbContext
                .PlexPhotoMediaData.Where(x => x.Id == asset.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.UpdatedAt, updatedAt), CancellationToken);
        }
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Clear();
        endpoint.HttpContext.Request.Headers.IfNoneMatch = originalETag;

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([3, 4]);
        endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldNotBe(originalETag);
        handler
            .RequestUris.Select(x => x.AbsolutePath)
            .ShouldBe([asset.Key, changeRepresentation ? "/photo/:/transcode" : asset.Key]);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldReturnNotModifiedWithoutRequestingPlex_WhenConvertedETagMatches()
    {
        // Arrange
        await SetupDatabase(84014, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Converted,
            Width = 320,
            Height = 240,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var etag = initial.Endpoint.HttpContext.Response.Headers.ETag.ToString();
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Clear();
        endpoint.HttpContext.Request.Headers.IfNoneMatch = $"W/{etag}";

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([]);
        endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBe(etag);
        endpoint.HttpContext.Response.GetTypedHeaders().CacheControl!.Private.ShouldBeTrue();
        endpoint.HttpContext.Response.GetTypedHeaders().CacheControl!.MaxAge.ShouldBe(TimeSpan.FromDays(3));
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldFetchNewConvertedImage_WhenConditionalETagHasDifferentTargetDimensions()
    {
        // Arrange
        await SetupDatabase(84015, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([3, 4]) }
        );
        foreach (var response in handler.Responses)
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler, expectedCalls: 2);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Converted,
            Width = 320,
            Height = 240,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var firstETag = initial.Endpoint.HttpContext.Response.Headers.ETag.ToString();
        firstETag.ShouldContain("320x240");
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Clear();
        request = request with { Width = 640, Height = 480 };
        endpoint.HttpContext.Request.Headers.IfNoneMatch = firstETag;

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([3, 4]);
        var secondETag = endpoint.HttpContext.Response.Headers.ETag.ToString();
        secondETag.ShouldNotBe(firstETag);
        secondETag.ShouldContain("640x480");
        var secondQuery = QueryHelpers.ParseQuery(handler.RequestUris[1].Query);
        secondQuery["width"].ToString().ShouldBe("640");
        secondQuery["height"].ToString().ShouldBe("480");
        handler.RequestUris.Count.ShouldBe(2);
        clientFactory.Verify();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRejectConditionalRequest_WhenAssetIsDeletedOrLibraryIsDisabled(bool disableLibrary)
    {
        // Arrange
        await SetupDatabase(84009, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var etag = initial.Endpoint.HttpContext.Response.Headers.ETag.ToString();
        if (disableLibrary)
            await dbContext
                .PlexLibraries.IgnoreIsEnabledFilter()
                .Where(x => x.Id == asset.PlexLibraryId)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken);
        else
            await dbContext.PlexPhotoMediaData.Where(x => x.Id == asset.Id).ExecuteDeleteAsync(CancellationToken);
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Clear();
        endpoint.HttpContext.Request.Headers.IfNoneMatch = etag;

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(
            disableLibrary ? StatusCodes.Status400BadRequest : StatusCodes.Status404NotFound
        );
        endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldUseCurrentPreferredConnection_OnNextDistinctImageRequest()
    {
        // Arrange
        await SetupDatabase(84010, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 2;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 2;
        });
        var dbContext = IDbContext;
        var assets = await dbContext.PlexPhotoMediaData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var asset = assets[0];
        var initialConnection = (
            await dbContext.ChoosePlexServerConnection(asset.PlexServerId, CancellationToken)
        ).Value;
        var alternateConnection = await dbContext
            .PlexServerConnections.Where(x => x.PlexServerId == asset.PlexServerId && x.Id != initialConnection.Id)
            .FirstOrDefaultAsync(CancellationToken);
        alternateConnection.ShouldNotBeNull();
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([2]) }
        );
        foreach (var response in handler.Responses)
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler, expectedCalls: 2);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var initial = await TestEndpointHandleAsync(request, services => services.AddSingleton(clientFactory.Object));
        initial.StatusCode.ShouldBe(StatusCodes.Status200OK);
        await dbContext
            .PlexServers.Where(x => x.Id == asset.PlexServerId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.PreferredConnectionId, alternateConnection.Id),
                CancellationToken
            );
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerConnectionId == alternateConnection.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsSuccessful, true), CancellationToken);
        var endpoint = initial.Endpoint;
        endpoint.HttpContext.Response.Body = new MemoryStream();

        // Act
        await endpoint.HandleAsync(request with { AssetId = assets[1].Id }, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([2]);
        handler
            .RequestUris.Select(x => x.GetLeftPart(UriPartial.Authority))
            .ShouldBe([
                new Uri(initialConnection.Url).GetLeftPart(UriPartial.Authority),
                new Uri(alternateConnection.Url).GetLeftPart(UriPartial.Authority),
            ]);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldRetryConnectionSelection_WhenAnUncachedFailureBecomesAvailable()
    {
        // Arrange
        await SetupDatabase(84011, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == asset.PlexServerId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsSuccessful, false), CancellationToken);
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([7, 8]) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var unavailable = await TestEndpointHandleAsync(request, services =>
            services.AddSingleton(clientFactory.Object)
        );
        unavailable.StatusCode.ShouldBe(StatusCodes.Status504GatewayTimeout);
        unavailable.Endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        unavailable.Endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
        handler.RequestUris.ShouldBeEmpty();
        await dbContext
            .PlexServerStatuses.Where(x => x.PlexServerId == asset.PlexServerId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsSuccessful, true), CancellationToken);
        var endpoint = unavailable.Endpoint;
        endpoint.HttpContext.Response.Clear();

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        ((MemoryStream)endpoint.HttpContext.Response.Body).ToArray().ShouldBe([7, 8]);
        handler.RequestUris.Count.ShouldBe(1);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldRemoveSuccessfulCacheHeaders_WhenReadingTheUpstreamImageFails()
    {
        // Arrange
        await SetupDatabase(84012, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        var failure = new IOException("The upstream image stream failed.");
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnreadableImageContent(failure) }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);
        using var logContext = TestCorrelator.CreateContext();

        // Act
        var result = await TestEndpointHandleAsync(
            new GetPhotoAssetImageRequest
            {
                PlexLibraryId = asset.PlexLibraryId,
                AssetId = asset.Id,
                Representation = PhotoImageRepresentation.Original,
            },
            services => services.AddSingleton(clientFactory.Object).AddSingleton(Serilog.Log.Logger)
        );

        // Assert
        result.IsValid.ShouldBeTrue();
        result.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        result.Endpoint.HttpContext.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        result.Endpoint.HttpContext.Response.Headers.ETag.ToString().ShouldBeEmpty();
        handler.RequestUris.Count.ShouldBe(1);
        var warnings = TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Where(x => x.MessageTemplate.Text == "{Message}" && x.Exception is not null)
            .ToList();
        warnings.Count.ShouldBe(1);
        warnings.Single().Exception!.GetBaseException().ShouldBeSameAs(failure);
        clientFactory.Verify();
    }

    [Test]
    public async Task ShouldAbortPartialImageAndPreserveFailure_WhenUpstreamStreamFailsAfterWritingBytes()
    {
        // Arrange
        await SetupDatabase(84013, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var asset = await dbContext.PlexPhotoMediaData.SingleAsync(CancellationToken);
        byte[] payload = [1, 2, 3];
        var failure = new IOException("The upstream connection ended during the image.");
        var handler = new StubHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new FailingImageStream(payload, failure)),
            }
        );
        handler.Responses[0].Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var clientFactory = CreateClientFactory(handler);
        using var body = new MemoryStream();
        var lifetime = new Mock<IHttpRequestLifetimeFeature>(MockBehavior.Strict);
        lifetime.Setup(x => x.Abort()).Verifiable(Times.Once());
        var endpoint = SetupEndpointUnitTest<GetPhotoAssetImageEndpoint>(services =>
            services.AddSingleton(clientFactory.Object).AddSingleton(Serilog.Log.Logger)
        );
        endpoint.HttpContext.Features.Set<IHttpResponseFeature>(new StreamingResponseFeature(body));
        endpoint.HttpContext.Response.Body = body;
        endpoint.HttpContext.Features.Set(lifetime.Object);
        var request = new GetPhotoAssetImageRequest
        {
            PlexLibraryId = asset.PlexLibraryId,
            AssetId = asset.Id,
            Representation = PhotoImageRepresentation.Original,
        };
        var validation = await ValidateEndpointRequestAsync(request, CancellationToken);
        validation.ShouldNotBeNull();
        validation.IsValid.ShouldBeTrue();
        endpoint.HttpContext.Response.HasStarted.ShouldBeFalse();
        using var logContext = TestCorrelator.CreateContext();

        // Act
        await endpoint.HandleAsync(request, CancellationToken);

        // Assert
        body.ToArray().ShouldBe(payload);
        endpoint.HttpContext.Response.HasStarted.ShouldBeTrue();
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpoint.HttpContext.Response.ContentType.ShouldBe("image/jpeg");
        handler.RequestUris.Select(x => x.AbsolutePath).ShouldBe([asset.Key]);
        var warnings = TestCorrelator
            .GetLogEventsFromCurrentContext()
            .Where(x => x.MessageTemplate.Text == "Photo image transport failed after response started: {Message}")
            .ToList();
        warnings.Count.ShouldBe(1);
        warnings.Single().Exception.ShouldBeSameAs(failure);
        lifetime.Verify();
        clientFactory.Verify();
    }

    private sealed class StreamingResponseFeature(MemoryStream body) : HttpResponseFeature
    {
        public override bool HasStarted => body.Length > 0;
    }

    private sealed class FailingImageStream(byte[] payload, IOException failure) : Stream
    {
        private bool _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_read)
                return ValueTask.FromException<int>(failure);
            payload.CopyTo(buffer.Span);
            _read = true;
            return ValueTask.FromResult(payload.Length);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class UnreadableImageContent(IOException failure) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(failure);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static Mock<IHttpClientFactory> CreateClientFactory(StubHttpMessageHandler handler, int expectedCalls = 1)
    {
        var client = new HttpClient(handler);
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory
            .Setup(x => x.CreateClient(HttpClientModule.PlexThumbnailClientName))
            .Returns(client)
            .Verifiable(Times.Exactly(expectedCalls));
        return factory;
    }

    private sealed class StubHttpMessageHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        public List<Uri> RequestUris { get; } = [];
        public HttpResponseMessage[] Responses { get; } = responses;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestUris.Add(request.RequestUri!);
            return Task.FromResult(_responses.Dequeue());
        }
    }
}
