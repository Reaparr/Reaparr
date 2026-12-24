using System.Text.Json;

namespace Reaparr.Domain.UnitTests;

public class JobStatusUpdateMapperUnitTests : BaseUnitTest
{
    private sealed record JsonPayload(string Name, int Count);

    [Test]
    public void ShouldParseEveryJobTypeName_WhenGroupMatchesEnumName()
    {
        foreach (var name in Enum.GetNames<JobTypes>())
        {
            JobStatusUpdateMapper.ToJobType(name).ShouldBe(Enum.Parse<JobTypes>(name));
        }
    }

    [Test]
    public void ShouldThrow_WhenGroupIsUnknown()
    {
        // Act
        Action act = () => JobStatusUpdateMapper.ToJobType("NotARealJobGroup");

        // Assert
        Should.Throw<Exception>(act);
    }

    [Test]
    public void ShouldUseRawStringPayload_WhenDataIsString()
    {
        // Arrange
        var update = new JobStatusUpdate<string>(JobTypes.DownloadJob, JobStatus.Started, "raw payload");

        // Act
        var dto = update.ToDTO();

        // Assert
        dto.JsonString.ShouldBe("raw payload");
        dto.JobType.ShouldBe(JobTypes.DownloadJob);
        dto.Status.ShouldBe(JobStatus.Started);
        dto.Id.ShouldBe(update.Id);
        dto.JobStartTime.ShouldBe(update.JobStartTime);
    }

    [Test]
    public void ShouldUseEmptyString_WhenStringPayloadIsNull()
    {
        // Arrange
        var update = new JobStatusUpdate<string>(JobTypes.DownloadJob, JobStatus.Started, null!);

        // Act
        var dto = update.ToDTO();

        // Assert
        dto.JsonString.ShouldBe(string.Empty);
    }

    [Test]
    public void ShouldSerializeComplexPayloadToJson_WhenDataIsObject()
    {
        // Arrange
        var payload = new JsonPayload("movie", 42);
        var update = new JobStatusUpdate<JsonPayload>(JobTypes.DownloadJob, JobStatus.Started, payload);

        // Act
        var dto = update.ToDTO();

        // Assert
        JsonSerializer
            .Deserialize<JsonPayload>(dto.JsonString, DefaultJsonSerializerOptions.ConfigStandard)
            .ShouldBe(payload);
        dto.JobType.ShouldBe(JobTypes.DownloadJob);
        dto.Status.ShouldBe(JobStatus.Started);
    }

    [Test]
    public void ShouldMapEveryUpdate_WhenConvertingList()
    {
        // Arrange
        var updates = new List<JobStatusUpdate<string>>
        {
            new(JobTypes.DownloadJob, JobStatus.Started, "one"),
            new(JobTypes.MoveDownloadFileJob, JobStatus.Completed, "two"),
        };

        // Act
        var dtos = updates.ToDTO();

        // Assert
        dtos.Select(x => x.JsonString).ShouldBe(["one", "two"]);
        dtos.Select(x => x.JobType).ShouldBe([JobTypes.DownloadJob, JobTypes.MoveDownloadFileJob]);
    }
}
