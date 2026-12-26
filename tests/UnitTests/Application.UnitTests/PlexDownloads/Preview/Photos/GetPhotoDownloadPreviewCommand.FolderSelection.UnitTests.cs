namespace Reaparr.Application.UnitTests;

public class GetPhotoDownloadPreviewCommandFolderSelectionUnitTests
    : BaseCommandUnitTest<GetPhotoDownloadPreviewCommand>
{
    [Test]
    public async Task ShouldPreviewEveryDescendant_WhenPhysicalFolderIsSelected()
    {
        // Arrange
        await SetupDatabase(62409, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoCount = 2;
        });
        var dbContext = IDbContext;
        var root = await dbContext.PlexPhotoFolders.SingleAsync(x => x.ParentId == null, CancellationToken);
        var media = await dbContext.PlexPhotoMediaData.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var child = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            ParentId = root.Id,
            RelativePath = "Trips",
            Title = "Trips",
        };
        dbContext.PlexPhotoFolders.Add(child);
        await dbContext.SaveChangesAsync(CancellationToken);
        var grandchild = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            ParentId = child.Id,
            RelativePath = "Trips/Day 1",
            Title = "Day 1",
        };
        dbContext.PlexPhotoFolders.Add(grandchild);
        await dbContext.SaveChangesAsync(CancellationToken);
        media[0].PlexPhotoFolderId = child.Id;
        media[1].PlexPhotoFolderId = grandchild.Id;
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new GetPhotoDownloadPreviewCommand(
            new DownloadPreviewRequest
            {
                DownloadMedias =
                [
                    new DownloadMediaDTO
                    {
                        Type = PlexMediaType.PhotoImage,
                        SelectionKind = PhotoItemKind.Folder,
                        PlexServerId = root.PlexServerId,
                        PlexLibraryId = root.PlexLibraryId,
                        MediaIds = [child.Id],
                        Qualities = [],
                    },
                ],
                CustomDestinationFolderPath = "/folder-preview",
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var preview = result.Value.Single();
        preview.ChildCount.ShouldBe(2);
        preview.Size.ShouldBe(media.Sum(x => x.Size));
        preview
            .Children.Single(x => x.Title == "Trips")
            .Children.Single(x => x.Title == "Day 1")
            .Children.Count.ShouldBe(1);
    }

    [Test]
    public async Task ShouldPreserveNestedOrderingAndAggregateOnce_WhenFolderAlbumAndAssetSelectionsOverlap()
    {
        // Arrange
        await SetupDatabase(62413, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 3;
        });
        var dbContext = IDbContext;
        var root = await dbContext.PlexPhotoFolders.SingleAsync(x => x.ParentId == null, CancellationToken);
        var media = await dbContext.PlexPhotoMediaData.AsTracking().OrderBy(x => x.Id).ToListAsync(CancellationToken);
        media.Count.ShouldBe(3);
        var album = await dbContext.PlexPhotoAlbums.SingleAsync(CancellationToken);
        var members = await dbContext
            .PlexPhotoAlbumMemberships.Where(x => x.PlexPhotoAlbumId == album.Id)
            .Select(x => x.PlexPhotoMediaDataId)
            .Order()
            .ToListAsync(CancellationToken);
        members.ShouldBe(media.Select(x => x.Id));
        // Both levels arrive in reverse natural order.
        media[0].UpdateInitProperty(nameof(PlexPhotoMediaData.OriginalFilename), "lake.jpg");
        media[1].UpdateInitProperty(nameof(PlexPhotoMediaData.OriginalFilename), "10.jpg");
        media[2].UpdateInitProperty(nameof(PlexPhotoMediaData.OriginalFilename), "2.jpg");
        var trips = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            ParentId = root.Id,
            RelativePath = "Trips",
            Title = "Trips",
        };
        var day10 = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            Parent = trips,
            RelativePath = "Trips/Day 10",
            Title = "Day 10",
        };
        var day2 = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            Parent = trips,
            RelativePath = "Trips/Day 2",
            Title = "Day 2",
        };
        dbContext.PlexPhotoFolders.AddRange(day10, day2);
        media[0].PlexPhotoFolder = day10;
        media[1].PlexPhotoFolder = day2;
        media[2].PlexPhotoFolder = day2;
        await dbContext.SaveChangesAsync(CancellationToken);
        var folder = new DownloadMediaDTO
        {
            Type = PlexMediaType.PhotoImage,
            SelectionKind = PhotoItemKind.Folder,
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            MediaIds = [trips.Id],
            Qualities = [],
        };
        var command = new GetPhotoDownloadPreviewCommand(
            new DownloadPreviewRequest
            {
                DownloadMedias =
                [
                    folder,
                    folder with
                    {
                        Type = PlexMediaType.PhotoAlbum,
                        SelectionKind = PhotoItemKind.Album,
                        MediaIds = [album.Id],
                    },
                    folder with
                    {
                        SelectionKind = PhotoItemKind.Asset,
                        MediaIds = [media[0].Id],
                    },
                ],
                CustomDestinationFolderPath = "/nested-preview",
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        var preview = result.Value.Single();
        preview.Id.ShouldBe(root.PlexLibraryId);
        preview.MediaType.ShouldBe(PlexMediaType.PhotoAlbum);
        preview.Size.ShouldBe(media.Sum(x => x.Size));
        preview.ChildCount.ShouldBe(3);
        var tripsPreview = preview.Children.Single();
        tripsPreview.Title.ShouldBe("Trips");
        tripsPreview.MediaType.ShouldBe(PlexMediaType.PhotoAlbum);
        tripsPreview.Size.ShouldBe(media.Sum(x => x.Size));
        tripsPreview.ChildCount.ShouldBe(3);
        tripsPreview.Children.Select(x => x.Title).ShouldBe(["Day 2", "Day 10"]);
        var day2Preview = tripsPreview.Children[0];
        day2Preview.Size.ShouldBe(media[1].Size + media[2].Size);
        day2Preview.ChildCount.ShouldBe(2);
        day2Preview
            .Children.Select(x => (x.Id, x.Title, x.MediaType, x.Size, x.ChildCount))
            .ShouldBe([
                (media[2].Id, "2.jpg", PlexMediaType.PhotoImage, media[2].Size, 0),
                (media[1].Id, "10.jpg", PlexMediaType.PhotoImage, media[1].Size, 0),
            ]);
        var day10Preview = tripsPreview.Children[1];
        day10Preview.Size.ShouldBe(media[0].Size);
        day10Preview.ChildCount.ShouldBe(1);
        day10Preview
            .Children.Select(x => (x.Id, x.Title, x.MediaType, x.Size, x.ChildCount))
            .ShouldBe([(media[0].Id, "lake.jpg", PlexMediaType.PhotoImage, media[0].Size, 0)]);
    }

    [Test]
    public async Task ShouldReturnSuccessfulEmptyPreview_WhenSelectedFolderHasNoAssets()
    {
        // Arrange
        await SetupDatabase(62410, config =>
        {
            config.PlexServerCount = 1;
            config.PlexPhotoLibraryCount = 1;
            config.PhotoCount = 1;
        });
        var dbContext = IDbContext;
        var root = await dbContext.PlexPhotoFolders.SingleAsync(x => x.ParentId == null, CancellationToken);
        var empty = new PlexPhotoFolder
        {
            PlexServerId = root.PlexServerId,
            PlexLibraryId = root.PlexLibraryId,
            ParentId = root.Id,
            RelativePath = "Empty",
            Title = "Empty",
        };
        dbContext.PlexPhotoFolders.Add(empty);
        await dbContext.SaveChangesAsync(CancellationToken);
        var command = new GetPhotoDownloadPreviewCommand(
            new DownloadPreviewRequest
            {
                DownloadMedias =
                [
                    new DownloadMediaDTO
                    {
                        Type = PlexMediaType.PhotoImage,
                        SelectionKind = PhotoItemKind.Folder,
                        PlexServerId = root.PlexServerId,
                        PlexLibraryId = root.PlexLibraryId,
                        MediaIds = [empty.Id],
                        Qualities = [],
                    },
                ],
                CustomDestinationFolderPath = "/empty-preview",
            }
        );

        // Act
        var result = await TestHandlerExecuteAsync<IEnumerable<DownloadPreview>>(command);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeEmpty();
    }
}
