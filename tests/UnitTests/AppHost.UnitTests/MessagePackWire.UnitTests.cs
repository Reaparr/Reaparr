using MessagePack;
using MessagePack.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Reaparr.SignalR;

namespace Reaparr.AppHost.UnitTests;

public class MessagePackWireUnitTests
{
    public MessagePackWireUnitTests() { }

    [Test]
    public void ShouldPreservePatchEnumNamesAndFieldPositions_WhenSerializingForBrowser()
    {
        // Arrange
        var entry = new DownloadPatchEntryMessagePackDTO
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            ParentId = Guid.Empty,
            Status = DownloadStatus.Downloading,
            Percentage = 25m,
            DataReceived = 100,
            DataTotal = 400,
            DownloadSpeed = 50,
            TimeRemaining = 6,
        };

        // Act
        var bytes = MessagePackSerializer.Serialize(entry);
        using var reader = new MessagePackReader(bytes);

        // Assert
        reader.ReadArrayHeader().ShouldBe(8);
        reader.ReadString().ShouldBe(entry.Id.ToString());
        reader.ReadString().ShouldBe(Guid.Empty.ToString());
        reader.ReadString().ShouldBe("Downloading");
        reader.ReadString().ShouldBe("25");
        reader.ReadInt64().ShouldBe(100);
        reader.ReadInt64().ShouldBe(400);
        reader.ReadInt64().ShouldBe(50);
        reader.ReadInt32().ShouldBe(6);
        reader.End.ShouldBeTrue();
    }

    [Test]
    public void ShouldPreserveNestedProgressAndSignalREnvelope_WhenSendingToBrowser()
    {
        // Arrange
        var progress = new DownloadProgressMessagePackDTO
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000002"),
            Title = "Episode",
            MediaType = PlexMediaType.Episode,
            Status = DownloadStatus.Downloading,
            Percentage = 50m,
            DataReceived = 200,
            DataTotal = 400,
            DownloadSpeed = 100,
            TimeRemaining = 2,
            Children = [],
        };
        var message = new ServerDownloadProgressMessagePackDTO
        {
            Id = 7,
            DownloadableTasksCount = 1,
            Downloads = [progress],
        };
        var protocol = new MessagePackHubProtocol(MessagePackSerializerOptions.Default);

        // Act
        var framed = protocol.GetMessageBytes(new InvocationMessage("Progress", [message]));
        var prefixLength = 0;
        var payloadLength = 0;
        byte lengthByte;
        do
        {
            lengthByte = framed.Span[prefixLength];
            payloadLength |= (lengthByte & 0x7f) << (prefixLength * 7);
            prefixLength++;
        } while ((lengthByte & 0x80) != 0);
        using var reader = new MessagePackReader(framed[prefixLength..]);

        // Assert
        payloadLength.ShouldBe(framed.Length - prefixLength);
        reader.ReadArrayHeader().ShouldBe(6);
        reader.ReadInt32().ShouldBe(1);
        reader.ReadMapHeader().ShouldBe(0);
        reader.TryReadNil().ShouldBeTrue();
        reader.ReadString().ShouldBe("Progress");
        reader.ReadArrayHeader().ShouldBe(1);
        reader.ReadArrayHeader().ShouldBe(3);
        reader.ReadInt32().ShouldBe(7);
        reader.ReadInt32().ShouldBe(1);
        reader.ReadArrayHeader().ShouldBe(1);
        reader.ReadArrayHeader().ShouldBe(10);
        reader.ReadString().ShouldBe(progress.Id.ToString());
        reader.ReadString().ShouldBe("Episode");
        reader.ReadString().ShouldBe("Episode");
        reader.ReadString().ShouldBe("Downloading");
        reader.ReadString().ShouldBe("50");
        reader.ReadInt64().ShouldBe(200);
        reader.ReadInt64().ShouldBe(400);
        reader.ReadInt64().ShouldBe(100);
        reader.ReadInt32().ShouldBe(2);
        reader.ReadArrayHeader().ShouldBe(0);
        reader.ReadArrayHeader().ShouldBe(0);
        reader.End.ShouldBeTrue();
    }
}
