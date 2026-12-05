using Kanabol.Domain.Search;

namespace Kanabol.Domain.Tests.Search;

/// <summary>
/// What reading a file gave (SPEC section 26.5): a file read has at least one chunk and may have been cut; one with
/// no text, or one that couldn't be read, has neither chunks nor a cut.
/// </summary>
public sealed class AttachmentTextTests
{
    private static readonly Guid _file = Guid.CreateVersion7();
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_AFileRead_KeepsItsChunksAndWhetherItWasCut()
    {
        var read = new AttachmentText(_file, AttachmentTextState.Read, 100, isCut: true, _now);

        read.Should().BeEquivalentTo(new { AttachmentId = _file, State = AttachmentTextState.Read, Chunks = 100, IsCut = true, ReadAt = _now });
    }

    [Theory]
    [InlineData(AttachmentTextState.NoText)]
    [InlineData(AttachmentTextState.Unreadable)]
    public void Create_AFileWithoutText_HasNoChunks(AttachmentTextState state)
    {
        var row = new AttachmentText(_file, state, 0, isCut: false, _now);
        var withChunks = () => new AttachmentText(_file, state, 2, isCut: false, _now);
        var cut = () => new AttachmentText(_file, state, 0, isCut: true, _now);

        row.Chunks.Should().Be(0);
        withChunks.Should().Throw<ArgumentException>();
        cut.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_AFileRead_WithoutChunks_IsRefused()
    {
        var create = () => new AttachmentText(_file, AttachmentTextState.Read, 0, isCut: false, _now);

        create.Should().Throw<ArgumentException>();
    }
}
