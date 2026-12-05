namespace Kanabol.Infrastructure.Search;

/// <summary>A file FileText gives up on, with why in words of ours, which go in the log: never anything of the file.</summary>
internal sealed class UnreadableFileException(string problem) : Exception(problem);
