namespace Kanabol.Api.Controllers;

/// <summary>The question, and whether its searches also read archived tasks and the tasks of archived projects.</summary>
public sealed record AskChatRequest(string Question, bool IncludeArchived = false);
