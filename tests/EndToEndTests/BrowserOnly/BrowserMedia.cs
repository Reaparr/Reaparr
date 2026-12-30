using System.Text.Json;

namespace Reaparr.EndToEndTests;

internal sealed record DownloadRequest(JsonElement Payload)
{
    public DownloadPreviewRequest Body { get; } = Payload.Deserialize<DownloadPreviewRequest>(JsonSerializerOptions.Web)!;
    public JsonElement Selections => Payload.Deserialize<DownloadSelections>(JsonSerializerOptions.Web)!.DownloadMedias;
}

internal sealed record DownloadSelections(JsonElement DownloadMedias)
{
    public void ShouldMatch(DownloadMediaDTO[] expected) =>
        JsonElement.DeepEquals(DownloadMedias, JsonSerializer.SerializeToElement(expected, JsonSerializerOptions.Web)).ShouldBeTrue(DownloadMedias.GetRawText());
}

internal sealed record BrowserNavigationIndex(string Label, int Index);

internal sealed record BrowserMediaData
{
    public int Id { get; set; }
    public int PlexApiMediaId { get; set; }
    public int PlexApiPartId { get; set; }
    public string FileName { get; set; } = "";
    public string AudioCodec { get; set; } = "";
    public string AudioQuality { get; set; } = "None";
    public string VideoCodec { get; set; } = "";
    public string VideoQuality { get; set; } = "None";
    public int Duration { get; set; } = 60000;
    public long Size { get; set; } = 1024;
}

internal sealed record BrowserMedia
{
    public int Id { get; set; }
    public int SortIndex { get; set; } = 1;
    public int Year { get; set; } = 2025;
public int AudioQuality { get; set; }
public int Duration { get; set; } = 60000;
    public long MediaSize { get; set; } = 1024;
    public int PlexServerId { get; set; } = 1;
    public int PlexLibraryId { get; set; } = 1;
    public int PlexApiRatingKey { get; set; }
    public int PlexApiMetaDataKey { get; set; }
    public int ComparisonId { get; set; }
    public string Title { get; set; } = "";
    public string Type { get; set; } = "Movie";
    public string Summary { get; set; } = "";
    public bool HasThumb { get; set; }
    public bool HasArt { get; set; }
    public int? ParentId { get; set; }
    public int ChildCount { get; set; }
    public int GrandChildCount { get; set; }
    public int DiscNumber { get; set; }
    public int TrackNumber { get; set; }
    public int EpisodeNumber { get; set; }
    public int SeasonNumber { get; set; }
    public DateTime AddedAt { get; set; } = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public DateTime UpdatedAt { get; set; } = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public DateTime? OriginallyAvailableAt { get; set; }
    public List<BrowserMedia> Children { get; set; } = [];
    public List<BrowserMediaData> MediaData { get; set; } = [];
    public List<PlexMediaQualityDTO> Qualities { get; set; } = [];
    public List<object> Genres { get; set; } = [];
    public List<object> Countries { get; set; } = [];
    public List<object> Roles { get; set; } = [];
}

internal sealed record BrowserMediaStats
{
    public List<BrowserMedia> MediaList { get; set; } = [];
    public int MediaCount { get; set; }
    public int TotalCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
    public string QueryHash { get; set; } = "browse-";
    public long MediaSize { get; set; }
    public long TotalMediaSize { get; set; }
    public int MovieCount { get; set; }
    public int TotalMovieCount { get; set; }
    public int TvShowCount { get; set; }
    public int TotalTvShowCount { get; set; }
    public int SeasonCount { get; set; }
    public int TotalSeasonCount { get; set; }
    public int EpisodeCount { get; set; }
    public int TotalEpisodeCount { get; set; }
    public List<BrowserNavigationIndex> NavigationIndexes { get; set; } = [];
    public List<object> Roles { get; set; } = [];
    public List<object> Genres { get; set; } = [];
    public List<object> Countries { get; set; } = [];
    public List<PlexMediaQualityDTO> Qualities { get; set; } = [];
}
