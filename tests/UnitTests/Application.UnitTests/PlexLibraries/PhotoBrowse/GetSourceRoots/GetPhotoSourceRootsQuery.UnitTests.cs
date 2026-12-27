using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SortDirection = Reaparr.Domain.SortDirection;

namespace Reaparr.Application.UnitTests;

public class GetPhotoSourceRootsQueryUnitTests : BaseCommandUnitTest<GetPhotoSourceRootsQueryCommand>
{
    [Test]
    public async Task ShouldListOnlyActiveRootsAndKeepRecursiveTotalsOnTheFolderItems()
    {
        // Arrange
        await SetupDatabase(71003, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 2;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var root = await dbContext.PlexPhotoFolders.SingleAsync(
            x => x.PlexLibraryId == library.Id && x.ParentId == null,
            CancellationToken
        );
        root.IsActive.ShouldBe(true);
        var inactiveRoot = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            ParentId = null,
            RelativePath = string.Empty,
            Title = "Inactive root",
            RootIdentityKey = "path:posix:/inactive-root",
            SourceRootPath = "/inactive-root",
            PlexApiLocationId = null,
            IsActive = false,
        };
        dbContext.PlexPhotoFolders.Add(inactiveRoot);
        await dbContext.SaveChangesAsync(CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(new GetPhotoSourceRootsQueryCommand(library.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(1);
        result.Value.Items.Select(x => x.Id).ShouldBe([root.Id]);
        result.Value.Items[0].IsRoot.ShouldBeTrue();
        result.Value.Items[0].IsActive.ShouldBe(true);
        result
            .Value.Items[0]
            .RecursiveAssetCount.ShouldBe(
                await dbContext.PlexPhotoMediaData.CountAsync(x => x.PlexPhotoFolderId == root.Id, CancellationToken)
            );
        result
            .Value.Items[0]
            .RecursiveAssetBytes.ShouldBe(
                await dbContext
                    .PlexPhotoMediaData.Where(x => x.PlexPhotoFolderId == root.Id)
                    .SumAsync(x => x.Size, CancellationToken)
            );
    }

    [Test]
    public async Task ShouldKeepRecursiveTotalsWithTheirRoot_WhenEqualTitlesSpanPagesAndServers()
    {
        // Arrange
        await SetupDatabase(71024, config =>
        {
            config.PlexServerCount = 2;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 4;
        });
        var db = IDbContext;
        var roots = await db.PlexPhotoFolders.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        roots.Count.ShouldBe(2);
        var first = roots[0];
        roots[1].PlexServerId.ShouldNotBe(first.PlexServerId);
        roots[1].SourceRootPath.ShouldBe(first.SourceRootPath);
        var second = new PlexPhotoFolder
        {
            PlexLibraryId = first.PlexLibraryId,
            PlexServerId = first.PlexServerId,
            RelativePath = string.Empty,
            Title = first.Title,
            RootIdentityKey = "id:2",
            PlexApiLocationId = 2,
            SourceRootPath = "/second/photos",
            IsActive = true,
        };
        db.PlexPhotoFolders.Add(second);
        await db.SaveChangesAsync(CancellationToken);
        var children = new[] { first, second }
            .Select(root => new PlexPhotoFolder
            {
                PlexLibraryId = root.PlexLibraryId,
                PlexServerId = root.PlexServerId,
                ParentId = root.Id,
                Title = "Family",
                RelativePath = "Family",
            })
            .ToArray();
        db.PlexPhotoFolders.AddRange(children);
        await db.SaveChangesAsync(CancellationToken);
        var assetIds = await db
            .PlexPhotoMediaData.Where(x => x.PlexLibraryId == first.PlexLibraryId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToArrayAsync(CancellationToken);
        assetIds.Length.ShouldBe(4);
        int[] folderIds = [first.Id, children[0].Id, second.Id, children[1].Id];
        long[] sizes = [10, 20, 40, 80];
        for (var i = 0; i < assetIds.Length; i++)
        {
            var id = assetIds[i];
            var folderId = folderIds[i];
            var size = sizes[i];
            (
                await db
                    .PlexPhotoMediaData.Where(x => x.Id == id)
                    .ExecuteUpdateAsync(
                        x => x.SetProperty(a => a.PlexPhotoFolderId, folderId).SetProperty(a => a.Size, size),
                        CancellationToken
                    )
            ).ShouldBe(1);
        }

        // Act and Assert
        await CheckPageAsync(1, SortDirection.Asc, first.Id, 30L);
        await CheckPageAsync(2, SortDirection.Asc, second.Id, 120L);
        await CheckPageAsync(1, SortDirection.Desc, second.Id, 120L);
        await CheckPageAsync(2, SortDirection.Desc, first.Id, 30L);

        async Task CheckPageAsync(int page, SortDirection direction, int rootId, long bytes)
        {
            var result = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(
                new GetPhotoSourceRootsQueryCommand(first.PlexLibraryId, page, 1, SortType.Title, direction)
            );
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            (result.Value.Page, result.Value.PageSize, result.Value.TotalCount).ShouldBe((page, 1, 2));
            var item = result.Value.Items.ShouldHaveSingleItem();
            (item.Id, item.PlexLibraryId, item.Title, item.RecursiveAssetCount, item.RecursiveAssetBytes).ShouldBe(
                (rootId, first.PlexLibraryId, first.Title, 2, bytes)
            );
        }
    }

    [Test]
    public async Task ShouldReturnAValidEmptyPageWhenNoActiveRootsRemain()
    {
        // Arrange
        await SetupDatabase(71012, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        await dbContext
            .PlexPhotoFolders.Where(x => x.PlexLibraryId == library.Id && x.ParentId == null)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsActive, false), CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(new GetPhotoSourceRootsQueryCommand(library.Id));

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Items.ShouldBeEmpty();
        result.Value.TotalCount.ShouldBe(0);
    }

    [Test]
    public async Task ShouldBoundLargeRootPagesAndBatchRecursiveTotals()
    {
        // Arrange
        await SetupDatabase(71016, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var library = await dbContext.PlexLibraries.SingleAsync(
            x => x.Type == PlexMediaType.PhotoAlbum,
            CancellationToken
        );
        var serverId = library.PlexServerId;
        await dbContext
            .PlexPhotoFolders.Where(x => x.PlexLibraryId == library.Id && x.ParentId == null)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Title, "Scale root"), CancellationToken);
        var roots = Enumerable
            .Range(1, 120)
            .Select(index => new PlexPhotoFolder
            {
                PlexServerId = serverId,
                PlexLibraryId = library.Id,
                ParentId = null,
                RelativePath = string.Empty,
                Title = "Scale root",
                RootIdentityKey = $"id:scale-{index}",
                SourceRootPath = $"/fixture/scale-{index}",
                PlexApiLocationId = index + 1L,
                IsActive = true,
            })
            .ToList();
        dbContext.PlexPhotoFolders.AddRange(roots);
        await dbContext.SaveChangesAsync(CancellationToken);
        var expectedRootIds = await dbContext
            .PlexPhotoFolders.Where(x => x.PlexLibraryId == library.Id && x.ParentId == null && x.IsActive == true)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(CancellationToken);

        var connectionString = ((DbContext)dbContext).Database.GetConnectionString();
        var commands = new ConcurrentQueue<string>();
        using var commandSubscriptions = new System.Reactive.Disposables.CompositeDisposable();
        var subscriptions = commandSubscriptions;
        using var listeners = DiagnosticListener.AllListeners.Subscribe(listener =>
        {
            if (listener.Name != "Microsoft.EntityFrameworkCore")
                return;
            subscriptions.Add(
                listener.Subscribe(entry =>
                {
                    if (
                        entry.Value is CommandExecutedEventData command
                        && command.Context?.Database.GetConnectionString() == connectionString
                    )
                        commands.Enqueue(command.Command.CommandText);
                })
            );
        });

        // Act
        var smallPage = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(
            new GetPhotoSourceRootsQueryCommand(library.Id, 1, 1)
        );
        var smallPageQueryCount = commands.Count;
        commands.Clear();
        var firstPage = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(
            new GetPhotoSourceRootsQueryCommand(library.Id)
        );
        var largePageQueryCount = commands.Count;
        var secondPage = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(
            new GetPhotoSourceRootsQueryCommand(library.Id, 2)
        );
        var descendingPage = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(
            new GetPhotoSourceRootsQueryCommand(library.Id, 1, 100, SortType.Title, SortDirection.Desc)
        );
        var invalidSort = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(
            new GetPhotoSourceRootsQueryCommand(library.Id, 1, 100, (SortType)999)
        );

        // Assert
        firstPage.IsSuccess.ShouldBeTrue();
        secondPage.IsSuccess.ShouldBeTrue();
        smallPage.IsSuccess.ShouldBeTrue();
        descendingPage.IsSuccess.ShouldBeTrue();
        smallPage.Errors.Count.ShouldBe(0);
        firstPage.Errors.Count.ShouldBe(0);
        secondPage.Errors.Count.ShouldBe(0);
        descendingPage.Errors.Count.ShouldBe(0);
        smallPage.Value.Items.Count.ShouldBe(1);
        smallPageQueryCount.ShouldBe(8);
        largePageQueryCount.ShouldBe(smallPageQueryCount);
        firstPage.Value.TotalCount.ShouldBe(121);
        secondPage.Value.TotalCount.ShouldBe(121);
        firstPage.Value.Items.Count.ShouldBe(100);
        secondPage.Value.Items.Count.ShouldBe(21);
        firstPage.Value.Items.Select(x => x.Id).ShouldBe(expectedRootIds.Take(100));
        descendingPage.Value.Items.Select(x => x.Id).ShouldBe(expectedRootIds.OrderByDescending(x => x).Take(100));
        firstPage.Value.Items.ShouldAllBe(x => x.RecursiveAssetCount >= 0 && x.RecursiveAssetBytes >= 0);
        invalidSort.IsFailed.ShouldBeTrue();
        invalidSort.Errors.Count.ShouldBe(2);
        invalidSort.Has400BadRequestError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldRejectUndefinedDirectionBeforeLoadingSourceRoots()
    {
        // Arrange
        var query = new GetPhotoSourceRootsQueryCommand(1, Direction: (SortDirection)999);

        // Act
        var result = await TestHandlerExecuteAsync<PhotoFolderPageDTO>(query);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Has400BadRequestError().ShouldBeTrue();
    }
}
