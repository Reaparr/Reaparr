using Microsoft.AspNetCore.Http;

namespace Reaparr.EndToEndTests;

[Category("BrowserOnly")]
public sealed class MediaFamilyRangeTests
{
    [ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]
    public required BrowserSession Browser { get; init; }

    [Test]
    public async Task ShouldSelectCrossPageRangeAndPreviewEachMovieUnderItsLibrary()
    {
        var app = new BrowserApp(servers: 2);
        app.Settings.DisplaySettings.AllOverviewViewMode = PlexMediaType.Movie;
app.Settings.DisplaySettings.MovieViewMode = ViewMode.Table;
        app.Libraries[0].Count = 105;
        var other = app.Libraries[1];
        app.Media.Clear();
        for (var index = 1; index <= 105; index++)
        {
            var libraryId = index % 2 == 0 ? other.Id : 1;
var movie = BrowserApp.Item(index, "Movie", $"Movie {index:D3}", libraryId);
movie.PlexServerId = libraryId == 1 ? 1 : 2;
movie.SortIndex = index;
            app.Media.Add(movie);
        }
        DownloadPreviewRequest? previewRequest = null;
        DownloadPreviewRequest? createRequest = null;
        app.Post("/api/Download/preview", async context =>
        {
            previewRequest = await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>();
previewRequest!.DownloadMedias.Count.ShouldBe(2);
            return new { previews = new[] { new { key = "range", title = "Movies", size = 100, type = "Movie", children = Array.Empty<object>(), qualities = Array.Empty<object>() } }, totalSize = 100, expanded = new { } };
        });
        app.Post("/api/Download/create", async context =>
        {
            createRequest = (await context.Request.ReadFromJsonAsync<DownloadPreviewRequest>()).ShouldNotBeNull();
            createRequest.DownloadMedias.Count.ShouldBe(2);
            return new { movies = 3, total = 3 };
        });
        await app.RunAsync(Browser, async page =>
        {
            await page.GotoAsync("/");
            await page.GetByTestId("media-overview-bar-selection-button").ClickAsync();
            var bounds = page.Locator(".media-selection-content input[type=number]");
            await bounds.Nth(0).FillAsync("100");
            await bounds.Nth(1).FillAsync("102");
            var secondPageTask = page.WaitForResponseAsync(response => response.Url.Contains("/api/PlexMedia", StringComparison.Ordinal) && response.Url.Contains("page=2", StringComparison.Ordinal));
            await page.GetByTestId("apply-media-selection-range").ClickAsync();
            (await secondPageTask).Ok.ShouldBeTrue();
            await Expect(page.GetByTestId("media-overview-bar-download-button")).ToBeEnabledAsync();
            var createResponseTask = page.WaitForResponseAsync(response => response.Url.Contains("/api/Download/create", StringComparison.Ordinal));
            await page.GetByTestId("media-overview-bar-download-button").ClickAsync();
            await Expect(page.GetByTestId("download-confirmation-dialog")).ToBeVisibleAsync();
            await page.GetByTestId("download-confirmation-submit").Locator("button").First.ClickAsync();
            (await createResponseTask).Ok.ShouldBeTrue();
            await Expect(page.GetByTestId("download-confirmation-submit")).ToHaveCountAsync(0);
            foreach (var request in new[] { previewRequest, createRequest })
            {
                var selections = request.ShouldNotBeNull().DownloadMedias;
                selections.Select(item => item.PlexServerId).ShouldBe(new[] { 2, 1 });
                selections.Select(item => item.PlexLibraryId).ShouldBe(new[] { 2, 1 });
                selections[0].MediaIds.ShouldBe(new[] { 100, 102 });
                selections[1].MediaIds.ShouldBe(new[] { 101 });
                selections.ShouldAllBe(item => !item.KeepCompletedInDownloadFolder);
                selections.ShouldAllBe(item => item.Type == PlexMediaType.Movie);
                selections.ShouldAllBe(item => item.SelectionKind == null);
                selections.ShouldAllBe(item => item.Qualities.Count == 0);
                request.DestinationFolderPathId.ShouldBeNull();
                request.CustomDestinationFolderPath.ShouldBeEmpty();
            }
        });
    }
}
