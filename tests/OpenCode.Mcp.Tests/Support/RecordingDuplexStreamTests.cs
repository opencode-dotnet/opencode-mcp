using System.Text;
using TUnit.Assertions.Enums;

namespace OpenCode.Mcp.Tests.Support;

/// <summary>Checks asynchronous transfer, exact observations and owned stream lifetime.</summary>
public sealed class RecordingDuplexStreamTests
{
    [Test]
    public async Task ReadAsync_Should_Complete_The_Transcript_When_The_Owned_Stream_Ends()
    {
        using var inner = new MemoryStream(Encoding.UTF8.GetBytes("trailing"));
        var transcript = new WireTranscript();
        await using var recorder = new RecordingDuplexStream(inner, transcript, fromServer: true);
        await recorder.CopyToAsync(Stream.Null);
        await Assert.That(transcript.MalformedLines).IsEquivalentTo(["trailing"], CollectionOrdering.Matching);
    }
}
