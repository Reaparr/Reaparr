namespace Reaparr.Domain.UnitTests;

public class DownloadTaskKeyUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldBeValid_WhenAllIdentityFieldsArePresent()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 2,
        };

        // Act
        var valid = key.IsValid;

        // Assert
        valid.ShouldBeTrue();
    }

    [Test]
    public void ShouldBeInvalid_WhenIdIsEmpty()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = Guid.Empty,
            PlexServerId = 1,
            PlexLibraryId = 2,
        };

        // Act
        var valid = key.IsValid;

        // Assert
        valid.ShouldBeFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public void ShouldBeInvalid_WhenServerIdIsNotPositive(int serverId)
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = Guid.NewGuid(),
            PlexServerId = serverId,
            PlexLibraryId = 2,
        };

        // Act
        var valid = key.IsValid;

        // Assert
        valid.ShouldBeFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public void ShouldBeInvalid_WhenLibraryIdIsNotPositive(int libraryId)
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = libraryId,
        };

        // Act
        var valid = key.IsValid;

        // Assert
        valid.ShouldBeFalse();
    }

    [Test]
    public void ShouldBeInvalid_WhenTypeIsNone()
    {
        // Arrange
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.None,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 2,
        };

        // Act
        var valid = key.IsValid;

        // Assert
        valid.ShouldBeFalse();
    }

    [Test]
    public void ShouldTreatKeysWithSameIdentityAsEqual_WhenComparedByValue()
    {
        // Arrange
        var id = Guid.NewGuid();
        var first = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = id,
            PlexServerId = 1,
            PlexLibraryId = 2,
        };
        var second = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = id,
            PlexServerId = 1,
            PlexLibraryId = 2,
        };

        // Act
        var equal = first.Equals(second);
        var hashEqual = first.GetHashCode() == second.GetHashCode();
        var setContains = new HashSet<DownloadTaskKey> { first }.Contains(second);

        // Assert
        equal.ShouldBeTrue();
        hashEqual.ShouldBeTrue();
        setContains.ShouldBeTrue();
    }

    [Test]
    public void ShouldTreatKeysWithDifferentIdentityAsDistinct_WhenComparedByValue()
    {
        // Arrange
        var first = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = Guid.NewGuid(),
            PlexServerId = 1,
            PlexLibraryId = 2,
        };
        var second = first with { PlexLibraryId = 3 };

        // Act
        var equal = first.Equals(second);
        var hashEqual = first.GetHashCode() == second.GetHashCode();

        // Assert
        equal.ShouldBeFalse();
        hashEqual.ShouldBeFalse();
    }

    [Test]
    public void ShouldFormatToString_WithIdentityFields()
    {
        // Arrange
        var id = Guid.NewGuid();
        var key = new DownloadTaskKey
        {
            Type = DownloadTaskType.Movie,
            Id = id,
            PlexServerId = 1,
            PlexLibraryId = 2,
        };

        // Act
        var text = key.ToString();

        // Assert
        text.ShouldBe($"Movie Id: {id}, Server: 1, Library: 2");
    }
}
