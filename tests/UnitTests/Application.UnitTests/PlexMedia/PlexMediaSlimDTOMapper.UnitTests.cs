namespace Reaparr.Application.UnitTests;

public class PlexMediaSlimDTOMapperUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldExposeParentIdsOnlyInDetails_WhenMappingAnAlbumAndTrack()
    {
        // Arrange
        var album = FakeData.GetPlexMusicAlbums(new Seed(62504), config => config.MusicTrackCount = 1).Generate();
        album.Id = 42;
        album.PlexArtistId = 17;
        var track = album.Tracks.Single();
        track.Id = 73;
        track.PlexAlbumId = album.Id;
        var options = DefaultJsonSerializerOptions.ConfigStandard;

        // Act
        var slimAlbum = JsonSerializer.SerializeToElement(album.ToSlimDTOMapper(), options);
        var slimTrack = JsonSerializer.SerializeToElement(track.ToSlimDTOMapper(), options);
        var detail = JsonSerializer.SerializeToElement(album.ToDTO(), options);

        // Assert
        slimAlbum.GetProperty("id").GetInt32().ShouldBe(42);
        slimTrack.GetProperty("id").GetInt32().ShouldBe(73);
        slimAlbum.TryGetProperty("parentId", out _).ShouldBeFalse();
        slimTrack.TryGetProperty("parentId", out _).ShouldBeFalse();
        slimAlbum.TryGetProperty("searchTitle", out _).ShouldBeFalse();
        slimTrack.TryGetProperty("searchTitle", out _).ShouldBeFalse();
        detail.TryGetProperty("searchTitle", out _).ShouldBeFalse();
        detail.GetProperty("parentId").GetInt32().ShouldBe(17);
        var child = detail.GetProperty("children").EnumerateArray().Single();
        child.GetProperty("id").GetInt32().ShouldBe(73);
        child.GetProperty("parentId").GetInt32().ShouldBe(42);
    }
}
