using SortDirection = Reaparr.Domain.SortDirection;

namespace Reaparr.Application.UnitTests;

public class SearchPhotoAssetsQueryUnitTests : BaseCommandUnitTest<SearchPhotoAssetsQuery>
{
    [Test]
    public async Task ShouldSearchAcrossAllEligibleLibrariesWithoutDuplicateRows()
    {
        // Arrange
        await SetupDatabase(71007, config =>
        {
            config.PlexPhotoLibraryCount = 2;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 1;
            config.PhotoClipCount = 1;
        });
        var dbContext = IDbContext;
        var assets = await dbContext.PlexPhotoMediaData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        assets.Count.ShouldBeGreaterThan(1);
        var selectedIds = assets.GroupBy(x => x.PlexLibraryId).Select(group => group.First().Id).Take(2).ToArray();
        var searchTitle = "cross-library-search".ToSearchTitle();
        await dbContext
            .PlexPhotoMediaData.Where(x => selectedIds.Contains(x.Id))
            .ExecuteUpdateAsync(
                x => x.SetProperty(y => y.SearchTitle, searchTitle).SetProperty(y => y.Title, "Cross library"),
                CancellationToken
            );
        var inactiveAsset = assets.Single(x => x.Id == selectedIds[0]);
        var inactiveRoot = new PlexPhotoFolder
        {
            PlexServerId = inactiveAsset.PlexServerId,
            PlexLibraryId = inactiveAsset.PlexLibraryId,
            RelativePath = string.Empty,
            Title = "Search inactive",
            RootIdentityKey = "path:search-inactive",
            SourceRootPath = "/search-inactive",
            PlexApiLocationId = 9101,
            IsActive = false,
        };
        dbContext.PlexPhotoFolders.Add(inactiveRoot);
        await dbContext.SaveChangesAsync(CancellationToken);
        var inactiveChild = new PlexPhotoFolder
        {
            PlexServerId = inactiveAsset.PlexServerId,
            PlexLibraryId = inactiveAsset.PlexLibraryId,
            ParentId = inactiveRoot.Id,
            RelativePath = "search-inactive/child",
            Title = "Search inactive child",
        };
        dbContext.PlexPhotoFolders.Add(inactiveChild);
        await dbContext.SaveChangesAsync(CancellationToken);
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == inactiveAsset.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.PlexPhotoFolderId, inactiveChild.Id), CancellationToken);

        // Act
        var result = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(
            new SearchPhotoAssetsQuery("cross-library-search")
        );
        var descending = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(
            new SearchPhotoAssetsQuery("cross-library-search", 1, 100, SortType.Title, SortDirection.Desc)
        );
        var invalidSort = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(
            new SearchPhotoAssetsQuery("cross-library-search", 1, 100, (SortType)999)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        descending.IsSuccess.ShouldBeTrue();
        descending.Errors.Count.ShouldBe(0);
        result.Value.TotalCount.ShouldBe(2);
        result.Value.Items.Select(x => x.Id).Distinct().Count().ShouldBe(2);
        result.Value.Items.Select(x => x.Id).ShouldBe(selectedIds.OrderBy(x => x));
        descending.Value.Items.Select(x => x.Id).ShouldBe(selectedIds.OrderByDescending(x => x));
        result.Value.Items.Select(x => x.PlexLibraryId).Distinct().Count().ShouldBeGreaterThan(1);
        result.Value.Items.Single(x => x.Id == inactiveAsset.Id).SourceRootTitle.ShouldBe(inactiveRoot.Title);
        invalidSort.IsFailed.ShouldBeTrue();
        invalidSort.Errors.Count.ShouldBe(2);
        invalidSort.Has400BadRequestError().ShouldBeTrue();
    }

    [Test]
    [Arguments(1, new[] { 0, 3 })]
    [Arguments(2, new[] { 1, 4 })]
    [Arguments(3, new int[0])]
    public async Task ShouldPageTiedAssetsAfterApplyingAllTermsAndLibraryAccess(int page, int[] expectedIndexes)
    {
        // Arrange
        await SetupDatabase(71023, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexPhotoLibraryCount = 4;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 3;
        });
        var db = IDbContext;
        var assets = await db
            .PlexPhotoMediaData.OrderBy(x => x.PlexLibraryId)
            .ThenBy(x => x.Id)
            .ToListAsync(CancellationToken);
        var libraries = assets.Select(x => x.PlexLibraryId).Distinct().ToArray();
        libraries.Length.ShouldBe(4);
        assets.GroupBy(x => x.PlexLibraryId).Select(g => g.Count()).ShouldBe([3, 3, 3, 3]);
        assets[1].Id.ShouldBeLessThan(assets[3].Id);
        await db.PlexPhotoMediaData.ExecuteUpdateAsync(
            x => x.SetProperty(a => a.SearchTitle, "alpha beta excluded").SetProperty(a => a.Size, 500L),
            CancellationToken
        );
        string[] titles =
        [
            "alpha beta first",
            "alpha beta zulu",
            "alpha only",
            "alpha beta bravo",
            "alpha beta last",
            "beta only",
        ];
        long[] sizes = [30, 20, 100, 20, 10, 200];
        for (var i = 0; i < titles.Length; i++)
        {
            var id = assets[i].Id;
            var title = titles[i];
            var size = sizes[i];
            await db
                .PlexPhotoMediaData.Where(x => x.Id == id)
                .ExecuteUpdateAsync(
                    x =>
                        x.SetProperty(a => a.SearchTitle, title)
                            .SetProperty(a => a.Title, title)
                            .SetProperty(a => a.Size, size),
                    CancellationToken
                );
        }
        (
            await db
                .PlexLibraries.Where(x => x.Id == libraries[2])
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), CancellationToken)
        ).ShouldBe(1);
        (
            await db
                .PlexAccountLibraries.Where(x => x.PlexLibraryId == libraries[3])
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);

        // Act
        var result = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(
            new SearchPhotoAssetsQuery("alpha beta", page, 2, SortType.MediaSize, SortDirection.Desc)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        var value = result.Value;
        (value.Page, value.PageSize, value.TotalCount, value.TotalBytes).ShouldBe((page, 2, 4, 80L));
        value
            .Items.Select(x => (x.Id, x.PlexLibraryId, x.Size))
            .ShouldBe(expectedIndexes.Select(i => (assets[i].Id, assets[i].PlexLibraryId, sizes[i])));
    }

    [Test]
    public async Task ShouldRejectUndefinedDirectionBeforeSearchingAssets()
    {
        // Arrange
        var query = new SearchPhotoAssetsQuery("photo", Direction: (SortDirection)999);

        // Act
        var result = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(query);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Count.ShouldBe(2);
        result.Has400BadRequestError().ShouldBeTrue();
    }

    [Test]
    public async Task ShouldNormalizeUnicodePunctuationAndRejectQueriesWithOnlyShortTerms()
    {
        // Arrange
        await SetupDatabase(71015, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 3;
        });
        var dbContext = IDbContext;
        var assets = await dbContext.PlexPhotoMediaData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var matchingIds = assets.Take(2).Select(x => x.Id).ToArray();
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == matchingIds[0])
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "cafe resume"), CancellationToken);
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == matchingIds[1])
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "cafe resume extra"), CancellationToken);
        await dbContext
            .PlexPhotoMediaData.Where(x => x.Id == assets[2].Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, "unrelated"), CancellationToken);

        var telemetryCalls = new List<(PhotoSearchTelemetryDTO Query, Result<PhotoAssetPageDTO> Result)>();
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.PhotoSearchFinished(It.IsAny<PhotoSearchTelemetryDTO>(), It.IsAny<Result<PhotoAssetPageDTO>>())
            )
            .Callback<PhotoSearchTelemetryDTO, Result<PhotoAssetPageDTO>>(
                (query, result) => telemetryCalls.Add((query, result))
            )
            .Verifiable(Times.Exactly(3));

        // Act
        var normalized = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(
            new SearchPhotoAssetsQuery("The Café, résumé!")
        );
        var accentTerm = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(new SearchPhotoAssetsQuery("résumé"));
        var shortTerm = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(new SearchPhotoAssetsQuery("a"));

        // Assert
        normalized.IsSuccess.ShouldBeTrue();
        normalized.Errors.Count.ShouldBe(0);
        normalized.Value.TotalCount.ShouldBe(2);
        normalized.Value.Items.Select(x => x.Id).ShouldBe(matchingIds.OrderBy(x => x));
        accentTerm.IsSuccess.ShouldBeTrue();
        accentTerm.Errors.Count.ShouldBe(0);
        accentTerm.Value.TotalCount.ShouldBe(2);
        shortTerm.IsFailed.ShouldBeTrue();
        shortTerm.Errors.Count.ShouldBe(1);
        shortTerm.Has400BadRequestError().ShouldBeTrue();

        telemetryCalls.Count.ShouldBe(3);
        telemetryCalls.Select(call => call.Query.Page).ShouldBe([1, 1, 1]);
        telemetryCalls.Select(call => call.Query.PageSize).ShouldBe([100, 100, 100]);
        telemetryCalls.Select(call => call.Query.Sort).ShouldBe([SortType.Title, SortType.Title, SortType.Title]);
        telemetryCalls
            .Select(call => call.Query.Direction)
            .ShouldBe([SortDirection.Asc, SortDirection.Asc, SortDirection.Asc]);
        telemetryCalls.Select(call => call.Query.Search).ShouldBe(["The Café, résumé!", "résumé", "a"]);
        telemetryCalls[2].Result.IsFailed.ShouldBeTrue();
        telemetryCalls[2].Result.Errors.Count.ShouldBe(1);
        Mock.Mock<ITelemetry>().Verify();
    }

    [Test]
    public async Task ShouldPreserveSubstringAllTermAndTwoCharacterSearchSemantics()
    {
        // Arrange
        await SetupDatabase(71016, config =>
        {
            config.PlexPhotoLibraryCount = 1;
            config.PhotoAlbumCount = 1;
            config.PhotoCount = 4;
        });
        var dbContext = IDbContext;
        var assets = await dbContext.PlexPhotoMediaData.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var searchTitles = new[] { "alpha beta gamma", "alphabet betamax", "alpha only", "cafe resume" };
        for (var index = 0; index < searchTitles.Length; index++)
        {
            var assetId = assets[index].Id;
            var searchTitle = searchTitles[index];
            await dbContext
                .PlexPhotoMediaData.Where(x => x.Id == assetId)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.SearchTitle, searchTitle), CancellationToken);
        }

        // Act
        var substring = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(new SearchPhotoAssetsQuery("pha"));
        var allTerms = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(new SearchPhotoAssetsQuery("alpha beta"));
        var twoCharacter = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(new SearchPhotoAssetsQuery("ha"));
        var punctuation = await TestHandlerExecuteAsync<PhotoAssetPageDTO>(new SearchPhotoAssetsQuery("Café, résumé!"));

        // Assert
        substring.IsSuccess.ShouldBeTrue();
        substring.Errors.Count.ShouldBe(0);
        substring.Value.TotalCount.ShouldBe(3);
        substring.Value.TotalBytes.ShouldBe(assets.Take(3).Sum(x => x.Size));
        substring
            .Value.Items.Select(x => x.Id)
            .OrderBy(x => x)
            .ShouldBe(assets.Take(3).Select(x => x.Id).OrderBy(x => x));

        allTerms.IsSuccess.ShouldBeTrue();
        allTerms.Errors.Count.ShouldBe(0);
        allTerms.Value.TotalCount.ShouldBe(2);
        allTerms
            .Value.Items.Select(x => x.Id)
            .OrderBy(x => x)
            .ShouldBe(assets.Take(2).Select(x => x.Id).OrderBy(x => x));

        twoCharacter.IsSuccess.ShouldBeTrue();
        twoCharacter.Errors.Count.ShouldBe(0);
        twoCharacter.Value.TotalCount.ShouldBe(3);
        twoCharacter
            .Value.Items.Select(x => x.Id)
            .OrderBy(x => x)
            .ShouldBe(assets.Take(3).Select(x => x.Id).OrderBy(x => x));

        punctuation.IsSuccess.ShouldBeTrue();
        punctuation.Errors.Count.ShouldBe(0);
        punctuation.Value.TotalCount.ShouldBe(1);
        punctuation.Value.Items.Select(x => x.Id).ShouldBe([assets[3].Id]);
    }
}
