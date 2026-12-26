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
    public void ShouldPreserveBothEpisodes_WhenOneNameNeedsGeneration()
    {
        var source = FakeData.GetLibraryMediaItemDTO(new Seed(628105), mediaType: PlexMediaType.Episode).Generate(2);
        var names = new[] { "Example.1920x1080.mkv", "Example.S01E02.mkv" };
        for (var index = 0; index < names.Length; index++)
        {
            var parts = source[index].Media.Single().Parts;
            parts[0] = parts[0] with { File = names[index] };
        }

        var episodes = source.ConsumePlexTvShowEpisodes();

        episodes
            .SelectMany(x => x.MediaDataList)
            .Select(x => (x.OriginalFilename, x.NeedsGeneratedName))
            .ShouldBe([(names[0], true), (names[1], false)]);
    }

    [Test]
    public void ShouldMapEveryEpisodeInSourceOrder_WhenSourceContainsMultipleEpisodes()
    {
        // Arrange
        var source = new List<LibraryMediaItemDTO>
        {
            FakeData.GetLibraryMediaItemDTO(new Seed(628101), mediaType: PlexMediaType.Episode).Generate(),
            FakeData.GetLibraryMediaItemDTO(new Seed(628102), mediaType: PlexMediaType.Episode).Generate(),
            FakeData.GetLibraryMediaItemDTO(new Seed(628103), mediaType: PlexMediaType.Episode).Generate(),
        };

        var expected = source
            .Select(x => new
            {
                x.RatingKey,
                FullTitle = $"{x.GrandparentTitle}/{x.ParentTitle}/{x.Title}",
                EpisodeNumber = x.Index,
                ExpectedSeasonNumber = x.ParentIndex,
                x.Guid,
                x.ParentGuid,
                StreamIds = x.Media.SelectMany(m => m.Parts).SelectMany(p => p.Stream).Select(s => s.Id).ToList(),
            })
            .ToList();

        // Act
        var episodes = source.ConsumePlexTvShowEpisodes();

        // Assert
        episodes.Count.ShouldBe(expected.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            episodes[index].PlexApiRatingKey.ShouldBe(expected[index].RatingKey);
            episodes[index].FullTitle.ShouldBe(expected[index].FullTitle);
            episodes[index].EpisodeNumber.ShouldBe(expected[index].EpisodeNumber);
            episodes[index].ExpectedSeasonNumber.ShouldBe(expected[index].ExpectedSeasonNumber);
            episodes[index].Guid.ShouldBe(expected[index].Guid);
            episodes[index].ParentGuid.ShouldBe(expected[index].ParentGuid);
            episodes[index]
                .MediaDataList.SelectMany(x => x.Streams)
                .Select(x => x.PlexApiStreamId)
                .ShouldBe(expected[index].StreamIds);
        }
    }

    [Test]
    public void ShouldReleaseEachRawEpisodeOnceMapped_WhenMappingTheFullSet()
    {
        // Arrange
        var source = new List<LibraryMediaItemDTO>
        {
            FakeData.GetLibraryMediaItemDTO(new Seed(628201), mediaType: PlexMediaType.Episode).Generate(),
            FakeData.GetLibraryMediaItemDTO(new Seed(628202), mediaType: PlexMediaType.Episode).Generate(),
            FakeData.GetLibraryMediaItemDTO(new Seed(628203), mediaType: PlexMediaType.Episode).Generate(),
        };

        // Act
        var episodes = source.ConsumePlexTvShowEpisodes();

        // Assert
        episodes.Count.ShouldBe(3);
        source.ShouldBeEmpty();
    }

    [Test]
    public void ShouldReturnEmptyList_WhenSourceIsEmpty()
    {
        // Arrange
        var source = new List<LibraryMediaItemDTO>();

        // Act
        var episodes = source.ConsumePlexTvShowEpisodes();

        // Assert
        episodes.ShouldBeEmpty();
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
