namespace Reaparr.PlexApi.UnitTests;

public class PlexMediaDataMapperPlexTvShowEpisodeUnitTests : BaseUnitTest
{
    [Test]
    [Arguments("Show_12x103_Title.mkv", false)]
    [Arguments("Show.1280x720.mkv", true)]
    public void ShouldUseOnlyTheEpisodeBasename_WhenParentContainsEpisodeNumber(string name, bool needsGeneratedName)
    {
        // Arrange
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(628104), mediaType: PlexMediaType.Episode).Generate();
        var parts = source.Media.ShouldHaveSingleItem().Parts;
        var part = parts.ShouldHaveSingleItem();
        parts[0] = part with { File = $@"\\server\series\Show.S01E02\{name}" };

        // Act
        var episode = source.ToPlexTvShowEpisode();

        // Assert
        var mapped = episode.MediaDataList.ShouldHaveSingleItem();
        (mapped.PlexApiPartId, mapped.OriginalFilename, mapped.NeedsGeneratedName).ShouldBe(
            (part.Id, name, needsGeneratedName)
        );
    }

    [Test]
    public void ShouldPreservePartOrderAndTotalSize_WhenAnEpisodeHasMultipleVersions()
    {
        // Arrange
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(628104), mediaType: PlexMediaType.Episode).Generate();
        var media = source.Media.ShouldHaveSingleItem();
        var part = media.Parts.ShouldHaveSingleItem();
        source.Media[0] = media with
        {
            Id = 10,
            Parts = [part with { Id = 11, Size = 100 }, part with { Id = 12, Size = 200 }],
        };
        source.Media.Add(media with { Id = 20, Parts = [part with { Id = 21, Size = 400 }] });

        // Act
        var episode = source.ToPlexTvShowEpisode();

        // Assert
        episode.MediaSize.ShouldBe(700L);
        episode
            .MediaDataList.Select(x => (x.PlexApiMediaId, x.PlexApiPartId, x.Size))
            .ShouldBe([(10L, 11L, 100L), (10L, 12L, 200L), (20L, 21L, 400L)]);
    }

    [Test]
    public void ShouldConsumeFromTailIncrementallyAndPreserveExistingTargetOrder_WhenConsumingIntoTarget()
    {
        // Arrange
        var first = FakeData.GetLibraryMediaItemDTO(new Seed(628301), mediaType: PlexMediaType.Movie).Generate();
        var second = FakeData.GetLibraryMediaItemDTO(new Seed(628302), mediaType: PlexMediaType.Movie).Generate();
        var third = FakeData.GetLibraryMediaItemDTO(new Seed(628303), mediaType: PlexMediaType.Movie).Generate();
        var expectedRatingKeys = new[] { -1, first.RatingKey, second.RatingKey, third.RatingKey };
        var source = new List<LibraryMediaItemDTO> { first, second, third };
        var target = new List<int> { -1 };
        var observedSourceCounts = new List<int>();

        // Act
        source.ConsumeInto(target, item =>
        {
            observedSourceCounts.Add(source.Count);
            return item.RatingKey;
        });

        // Assert
        source.ShouldBeEmpty();
        observedSourceCounts.ShouldBe([3, 2, 1]);
        target.ShouldBe(expectedRatingKeys);
    }
}
