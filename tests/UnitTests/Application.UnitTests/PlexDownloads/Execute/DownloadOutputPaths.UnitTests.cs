namespace Reaparr.Application.UnitTests;

public class DownloadOutputPathsUnitTests
{
    [Test]
    public void ShouldExcludeOverlappingWritersUntilRelease()
    {
        var outputs = new DownloadOutputPaths();
        using (var first = outputs.TryReserve("movie.mkv", "legacy.mkv"))
        {
            first.ShouldNotBeNull();
            outputs.TryReserve(Path.Combine(".", "movie.mkv")).ShouldBeNull();
            outputs.TryReserve("other.mkv", "legacy.mkv").ShouldBeNull();
            using var independent = outputs.TryReserve("other.mkv");
            independent.ShouldNotBeNull();
        }

        using var next = outputs.TryReserve("legacy.mkv", "movie.mkv");
        next.ShouldNotBeNull();
    }
}
