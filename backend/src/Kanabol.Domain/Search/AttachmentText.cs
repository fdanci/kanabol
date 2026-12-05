using Kanabol.Domain.Common;

namespace Kanabol.Domain.Search;

/// <summary>
/// What reading a file for the search gave (SPEC sections 26.4 and 26.5), one row per file read, gone with the file.
/// A file with a row isn't read again. It holds no text: the text is in the file's chunks, in task_embeddings.
/// </summary>
public sealed class AttachmentText : Entity
{
    public AttachmentText(Guid attachmentId, AttachmentTextState state, int chunks, bool isCut, DateTimeOffset readAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(chunks);
        if (state != AttachmentTextState.Read && (chunks != 0 || isCut))
        {
            throw new ArgumentException("Only a file read has chunks, or was cut.", nameof(state));
        }

        if (state == AttachmentTextState.Read && chunks == 0)
        {
            throw new ArgumentException("A file read has at least one chunk.", nameof(chunks));
        }

        AttachmentId = attachmentId;
        State = state;
        Chunks = chunks;
        IsCut = isCut;
        ReadAt = readAt;
    }

    private AttachmentText()
    {
    }

    public Guid AttachmentId { get; private set; }

    public AttachmentTextState State { get; private set; }

    /// <summary>How many chunks its text gave; 0 unless it was read.</summary>
    public int Chunks { get; private set; }

    /// <summary>Whether only its start went in, at Embeddings:MaxFileChunks chunks.</summary>
    public bool IsCut { get; private set; }

    public DateTimeOffset ReadAt { get; private set; }
}
