namespace Reaparr.PlexApi.UnitTests;

public class PlexMediaDataMapperPlexTvShowEpisodeUnitTests : BaseUnitTest
{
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
}
