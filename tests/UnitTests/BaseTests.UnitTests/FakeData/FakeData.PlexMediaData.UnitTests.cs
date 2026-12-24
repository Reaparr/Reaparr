using ByteSizeLib;

namespace Reaparr.BaseTests.UnitTests;

public class FakeDataPlexMediaDataUnitTests : BaseUnitTest
{
    [Test]
    public void PlexMovieMediaData_ShouldUseConfiguredDownloadFileSize_WhenProvided()
    {
        // Arrange
        var seed = new Seed(24680);
        const int configuredSizeMb = 128;
        var single = FakeData
            .GetPlexMovieMediaData(seed, options => options.DownloadFileSizeInMb = configuredSizeMb)
            .RuleFor(x => x.PlexApiMediaId, 1);
        var multipart = FakeData.GetPlexMovieMediaData(seed).RuleFor(x => x.PlexApiMediaId, 2);

        // Act
        var mediaData = single.Generate();
        var parts = multipart.Generate(2);

        // Assert
        mediaData.PlexApiMediaId.ShouldBe(1);
        parts.Select(x => x.PlexApiMediaId).ShouldBe([2L, 2L]);
        mediaData.Size.ShouldBe((long)ByteSize.FromMebiBytes(configuredSizeMb).Bytes);
    }

    [Test]
    public void PlexTvShowEpisodeMediaData_ShouldUseConfiguredDownloadFileSize_WhenProvided()
    {
        // Arrange
        var seed = new Seed(13579);
        const int configuredSizeMb = 64;
        var first = FakeData.GetPlexTvShowEpisodeMediaData(seed, options =>
            options.DownloadFileSizeInMb = configuredSizeMb
        );
        var second = FakeData.GetPlexTvShowEpisodeMediaData(seed, options => options.DownloadFileSizeInMb = 16);

        // Act
        var mediaData = first.Generate();
        var other = second.Generate();

        // Assert
        other.Size.ShouldBe((long)ByteSize.FromMebiBytes(16).Bytes);
        mediaData.Size.ShouldBe((long)ByteSize.FromMebiBytes(configuredSizeMb).Bytes);
    }
}
