using System.Text;

namespace Reaparr.Domain.UnitTests;

public class FilePathExtensionsUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldKeepNormalFileNameUnchanged_WhenAddingAndRemovingTempSuffix()
    {
        // Arrange
        const string fileName = "Track 01 - Example Song.flac";

        // Act
        var tempFileName = fileName.AddReaparrTempSuffixToFileName();
        var plainFileName = tempFileName.RemoveReapTempSuffix();

        // Assert
        tempFileName.ShouldBe("Track 01 - Example Song.flac.reaptemp");
        plainFileName.ShouldBe(fileName);
    }

    [Test]
    public void ShouldBoundTempFileNameWithin255CharactersAndBytes_WhenSourceFileNameIs255Characters()
    {
        // Arrange — matches the 255-char filename that previously overflowed to 264 chars with ".reaptemp".
        var fileName = new string('a', 250) + ".flac";
        fileName.Length.ShouldBe(255);

        // Act
        var tempFileName = fileName.AddReaparrTempSuffixToFileName();
        var repeated = fileName.AddReaparrTempSuffixToFileName();

        // Assert
        tempFileName.Length.ShouldBeLessThanOrEqualTo(255);
        Encoding.UTF8.GetByteCount(tempFileName).ShouldBeLessThanOrEqualTo(255);
        tempFileName.EndsWith(".flac.reaptemp", StringComparison.Ordinal).ShouldBeTrue();
        tempFileName.ShouldBe(repeated);
        tempFileName.RemoveReapTempSuffix().Length.ShouldBeLessThanOrEqualTo(246);
        tempFileName.RemoveReapTempSuffix().EndsWith(".flac", StringComparison.Ordinal).ShouldBeTrue();
    }

    [Test]
    public void ShouldDisambiguateLongFileNamesSharingPrefix_WhenAddingTempSuffix()
    {
        // Arrange
        var prefix = new string('b', 240);
        var first = $"{prefix}_track_01.flac";
        var second = $"{prefix}_track_02.flac";

        // Act
        var firstTemp = first.AddReaparrTempSuffixToFileName();
        var secondTemp = second.AddReaparrTempSuffixToFileName();

        // Assert
        firstTemp.Length.ShouldBeLessThanOrEqualTo(255);
        secondTemp.Length.ShouldBeLessThanOrEqualTo(255);
        firstTemp.ShouldNotBe(secondTemp);
    }

    [Test]
    public void ShouldBoundMultiByteUtf8FileNameWithin255Bytes_WhenAddingTempSuffix()
    {
        // Arrange — 90 CJK characters = 90 UTF-16 chars, 270 UTF-8 bytes (> 255 bytes on ext4/APFS).
        var fileName = new string('あ', 90) + ".mp3";

        // Act
        var tempFileName = fileName.AddReaparrTempSuffixToFileName();

        // Assert
        tempFileName.Length.ShouldBeLessThanOrEqualTo(255);
        Encoding.UTF8.GetByteCount(tempFileName).ShouldBeLessThanOrEqualTo(255);
        tempFileName.EndsWith(".mp3.reaptemp", StringComparison.Ordinal).ShouldBeTrue();
    }
}
