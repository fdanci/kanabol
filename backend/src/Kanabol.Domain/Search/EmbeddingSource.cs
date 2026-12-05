namespace Kanabol.Domain.Search;

/// <summary>Where a vectorized text comes from, stored as text (SPEC sections 19.2 and 26.5).</summary>
public enum EmbeddingSource
{
    /// <summary>The task's title and description.</summary>
    Task,

    /// <summary>One of its comments.</summary>
    Comment,

    /// <summary>A chunk of the text of one of its files.</summary>
    File,
}
