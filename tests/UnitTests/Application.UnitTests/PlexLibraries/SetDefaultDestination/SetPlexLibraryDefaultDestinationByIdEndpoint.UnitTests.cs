using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class SetPlexLibraryDefaultDestinationByIdEndpointUnitTests
    : BaseEndpointUnitTest<
        SetPlexLibraryDefaultDestinationByIdEndpoint,
        SetPlexLibraryDefaultDestinationByIdEndpointRequest,
        BaseResultDTO
    >
{
    [Test]
    [Arguments(PlexMediaType.Movie, FolderType.MovieFolder)]
    [Arguments(PlexMediaType.TvShow, FolderType.TvShowFolder)]
    [Arguments(PlexMediaType.MusicArtist, FolderType.MusicFolder)]
    [Arguments(PlexMediaType.PhotoAlbum, FolderType.PhotosFolder)]
    [Arguments(PlexMediaType.OtherVideos, FolderType.OtherVideosFolder)]
    [Arguments(PlexMediaType.Games, FolderType.GamesVideosFolder)]
    public async Task ShouldUpdateOnlySelectedLibraryAndResolveItsFolder_WhenDestinationIsCompatible(
        PlexMediaType mediaType,
        FolderType folderType
    )
    {
        // Arrange
        var (dbContext, target, control) = await CreateLibraries(mediaType);
        var selected = new FolderPath(folderType, "Selected destination", "/media/selected") { MediaType = mediaType };
        dbContext.FolderPaths.Add(selected);
        await dbContext.SaveChangesAsync(CancellationToken);
        var before = await ReadDestinations(dbContext);
        before.Single(x => x.Id == target.Id).DefaultDestinationId.ShouldBe(mediaType.ToDefaultDestinationFolderId());
        before.Single(x => x.Id == control.Id).DefaultDestinationId.ShouldBe(mediaType.ToDefaultDestinationFolderId());

        // Act
        var response = await TestEndpointHandleAsync(
            new SetPlexLibraryDefaultDestinationByIdEndpointRequest(target.Id, selected.Id)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(200);
        response.Response.ShouldNotBeNull();
        response.Response.IsSuccess.ShouldBeTrue();
        response.Response.Errors.Count.ShouldBe(0);
        (await ReadDestinations(dbContext)).ShouldBe(
            before.Select(x => x.Id == target.Id ? x with { DefaultDestinationId = selected.Id } : x).ToArray()
        );
        var destination = await dbContext.GetDestinationFolder(target.Id);
        destination.ShouldNotBeNull();
        (destination.Id, destination.DirectoryPath, destination.FolderType, destination.MediaType).ShouldBe(
            (selected.Id, selected.DirectoryPath, folderType, mediaType)
        );
        var controlDestination = await dbContext.GetDestinationFolder(control.Id);
        controlDestination.ShouldNotBeNull();
        controlDestination.Id.ShouldBe(mediaType.ToDefaultDestinationFolderId());
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexLibraryChanged(
                        target.PlexServerId,
                        target.Id,
                        mediaType,
                        It.Is<FolderPath>(f => f.Id == selected.Id)
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldOnlyClearAnExistingOverride_WhenSelectingTheMovieDefault(bool hasOverride)
    {
        await SetupDatabase(54004, config => config.PlexServerCount = 2);
        var db = IDbContext;
        var servers = await db.PlexServers.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(CancellationToken);
        var custom = new FolderPath(FolderType.MovieFolder, "Custom", "/media/custom")
        {
            MediaType = PlexMediaType.Movie,
        };
        db.FolderPaths.Add(custom);
        await db.SaveChangesAsync(CancellationToken);
        var libraries = FakeData.GetPlexLibrary(new Seed(54005), PlexMediaType.Movie).Generate(3);
        var target = libraries[0];
        target.PlexServerId = libraries[1].PlexServerId = servers[0];
        libraries[2].PlexServerId = servers[1];
        foreach (var library in libraries)
            library.DefaultDestinationId = custom.Id;
        if (!hasOverride)
            target.DefaultDestinationId = null;
        db.PlexLibraries.AddRange(libraries);
        await db.SaveChangesAsync(CancellationToken);
        var before = await ReadDestinations(db);
        (await db.GetDestinationFolder(target.Id)).ShouldNotBeNull().Id.ShouldBe(hasOverride ? custom.Id : 2);

        var response = await TestEndpointHandleAsync(
            new SetPlexLibraryDefaultDestinationByIdEndpointRequest(target.Id, 2)
        );

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        using var read = IDbContext;
        (await ReadDestinations(read)).ShouldBe(
            before.Select(x => x.Id == target.Id ? x with { DefaultDestinationId = null } : x).ToArray()
        );
        (await read.GetDestinationFolder(target.Id)).ShouldNotBeNull().Id.ShouldBe(2);
        foreach (var control in libraries.Skip(1))
            (await read.GetDestinationFolder(control.Id)).ShouldNotBeNull().Id.ShouldBe(custom.Id);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexLibraryChanged(
                        target.PlexServerId,
                        target.Id,
                        PlexMediaType.Movie,
                        It.Is<FolderPath>(f => f.Id == 2)
                    ),
                hasOverride ? Times.Once() : Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldKeepPreviousDestination_WhenSelectedFolderChangesBeforeAssignment(bool deleted)
    {
        // Arrange
        var (db, target, _) = await CreateLibraries(PlexMediaType.Movie);
        var selected = new FolderPath(FolderType.MovieFolder, "Selected destination", "/media/selected")
        {
            MediaType = PlexMediaType.Movie,
        };
        db.FolderPaths.Add(selected);
        await db.SaveChangesAsync(CancellationToken);
        var before = await ReadDestinations(db);
        before.Single(x => x.Id == target.Id).DefaultDestinationId.ShouldBe(2);
        (await db.FolderPaths.SingleAsync(x => x.Id == selected.Id, CancellationToken)).FolderType.ShouldBe(
            FolderType.MovieFolder
        );
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(db.DatabaseName, SqliteOpenMode.Memory);
        options
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(new ChangeFolderBeforeAssignment(db, selected.Id, deleted));
        await using var assigning = new ReaparrDbContext(
            options.Options,
            Mock.Container.Resolve<ILogger>(),
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            db.DatabaseName
        );

        // Act
        var response = await TestEndpointHandleAsync(
            new SetPlexLibraryDefaultDestinationByIdEndpointRequest(target.Id, selected.Id),
            services => services.AddSingleton<IReaparrDbContext>(assigning)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var result = response.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result
            .Errors.ShouldHaveSingleItem()
            .Message.ShouldBe("The selected folder is not a compatible media destination.");
        using var after = IDbContext;
        (await ReadDestinations(after)).ShouldBe(before);
        (await after.GetDestinationFolder(target.Id)).ShouldNotBeNull().Id.ShouldBe(2);
        var changed = await after.FolderPaths.SingleOrDefaultAsync(x => x.Id == selected.Id, CancellationToken);
        if (deleted)
            changed.ShouldBeNull();
        else
        {
            changed.ShouldNotBeNull();
            (changed.FolderType, changed.MediaType).ShouldBe((FolderType.TvShowFolder, PlexMediaType.TvShow));
        }
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexLibraryChanged(
                        It.IsAny<int>(),
                        It.IsAny<int>(),
                        It.IsAny<PlexMediaType>(),
                        It.IsAny<FolderPath>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(FolderType.TvShowFolder, PlexMediaType.TvShow)]
    [Arguments(FolderType.DownloadFolder, PlexMediaType.None)]
    [Arguments(FolderType.TvShowFolder, PlexMediaType.Movie)]
    [Arguments(FolderType.MovieFolder, PlexMediaType.TvShow)]
    public async Task ShouldPreservePreviousDestinationAndResolver_WhenFolderIsIncompatible(
        FolderType folderType,
        PlexMediaType folderMediaType
    )
    {
        // Arrange
        var (dbContext, target, control) = await CreateLibraries(PlexMediaType.Movie);
        var incompatible = new FolderPath(folderType, "Incompatible destination", "/media/wrong")
        {
            MediaType = folderMediaType,
        };
        dbContext.FolderPaths.Add(incompatible);
        await dbContext.SaveChangesAsync(CancellationToken);
        var before = await ReadDestinations(dbContext);
        var oldDestination = await dbContext.GetDestinationFolder(target.Id);
        oldDestination.ShouldNotBeNull();
        oldDestination.Id.ShouldBe(PlexMediaType.Movie.ToDefaultDestinationFolderId());

        // Act
        var response = await TestEndpointHandleAsync(
            new SetPlexLibraryDefaultDestinationByIdEndpointRequest(target.Id, incompatible.Id)
        );

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(400);
        response.Response.ShouldNotBeNull();
        response.Response.IsSuccess.ShouldBeFalse();
        response.Response.Errors.Count.ShouldBe(1);
        (await ReadDestinations(dbContext)).ShouldBe(before);
        var destination = await dbContext.GetDestinationFolder(target.Id);
        destination.ShouldNotBeNull();
        (destination.Id, destination.DirectoryPath, destination.FolderType, destination.MediaType).ShouldBe(
            (oldDestination.Id, oldDestination.DirectoryPath, oldDestination.FolderType, oldDestination.MediaType)
        );
        (await dbContext.GetDestinationFolder(control.Id))
            .ShouldNotBeNull()
            .Id.ShouldBe(PlexMediaType.Movie.ToDefaultDestinationFolderId());
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldReturnNotFoundWithoutChangingDestinations_WhenLibraryOrFolderDoesNotExist(
        bool missingLibrary
    )
    {
        // Arrange
        var (dbContext, target, control) = await CreateLibraries(PlexMediaType.Movie);
        var before = await ReadDestinations(dbContext);
        var request = new SetPlexLibraryDefaultDestinationByIdEndpointRequest(
            missingLibrary ? int.MaxValue : target.Id,
            missingLibrary ? PlexMediaType.Movie.ToDefaultDestinationFolderId() : int.MaxValue
        );

        // Act
        var response = await TestEndpointHandleAsync(request);

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(404);
        response.Response.ShouldNotBeNull();
        response.Response.IsSuccess.ShouldBeFalse();
        response.Response.Errors.Count.ShouldBe(1);
        (await ReadDestinations(dbContext)).ShouldBe(before);
        (await dbContext.GetDestinationFolder(target.Id))
            .ShouldNotBeNull()
            .Id.ShouldBe(PlexMediaType.Movie.ToDefaultDestinationFolderId());
        (await dbContext.GetDestinationFolder(control.Id))
            .ShouldNotBeNull()
            .Id.ShouldBe(PlexMediaType.Movie.ToDefaultDestinationFolderId());
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldRejectNonpositiveIdsWithoutChangingDestinations_WhenRequestIsInvalid(bool invalidLibrary)
    {
        // Arrange
        var (dbContext, target, _) = await CreateLibraries(PlexMediaType.Movie);
        var before = await ReadDestinations(dbContext);
        var request = new SetPlexLibraryDefaultDestinationByIdEndpointRequest(
            invalidLibrary ? 0 : target.Id,
            invalidLibrary ? PlexMediaType.Movie.ToDefaultDestinationFolderId() : 0
        );

        // Act
        var response = await TestEndpointHandleAsync(request);

        // Assert
        response.IsValid.ShouldBeFalse();
        response.ValidationErrors.Count.ShouldBe(1);
        response
            .ValidationErrors.Single()
            .PropertyName.ShouldBe(
                invalidLibrary
                    ? nameof(SetPlexLibraryDefaultDestinationByIdEndpointRequest.PlexLibraryId)
                    : nameof(SetPlexLibraryDefaultDestinationByIdEndpointRequest.FolderPathId)
            );
        (await ReadDestinations(dbContext)).ShouldBe(before);
    }

    private async Task<(IReaparrDbContext Context, PlexLibrary Target, PlexLibrary Control)> CreateLibraries(
        PlexMediaType mediaType
    )
    {
        await SetupDatabase(54001, config => config.PlexServerCount = 1);
        var dbContext = IDbContext;
        var serverId = await dbContext.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var target = FakeData.GetPlexLibrary(new Seed(54002), mediaType).Generate();
        var control = FakeData.GetPlexLibrary(new Seed(54003), mediaType).Generate();
        target.PlexServerId = serverId;
        control.PlexServerId = serverId;
        target.DefaultDestinationId = mediaType.ToDefaultDestinationFolderId();
        control.DefaultDestinationId = mediaType.ToDefaultDestinationFolderId();
        dbContext.PlexLibraries.AddRange(target, control);
        await dbContext.SaveChangesAsync(CancellationToken);
        return (dbContext, target, control);
    }

    private Task<DestinationState[]> ReadDestinations(IReaparrDbContext dbContext) =>
        dbContext
            .PlexLibraries.IgnoreIsEnabledFilter()
            .OrderBy(x => x.Id)
            .Select(x => new DestinationState(x.Id, x.DefaultDestinationId))
            .ToArrayAsync(CancellationToken);

    private sealed class ChangeFolderBeforeAssignment(IReaparrDbContext writer, int folderId, bool deleted)
        : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            var folder = writer.FolderPaths.Where(x => x.Id == folderId);
            var affected = deleted
                ? await folder.ExecuteDeleteAsync(cancellationToken)
                : await folder.ExecuteUpdateAsync(
                    setters =>
                        setters
                            .SetProperty(x => x.FolderType, FolderType.TvShowFolder)
                            .SetProperty(x => x.MediaType, PlexMediaType.TvShow),
                    cancellationToken
                );
            affected.ShouldBe(1);
            return result;
        }
    }

    private sealed record DestinationState(int Id, int? DefaultDestinationId);
}
