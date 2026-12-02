namespace Kanabol.Api.Controllers;

/// <summary>
/// The question, whether its searches also read archived tasks and the tasks of archived projects, and the
/// asker's conversation to add it to; without one, the question starts a new conversation (SPEC section 23.1).
/// </summary>
public sealed record AskChatRequest(string Question, bool IncludeArchived = false, Guid? ConversationId = null);
