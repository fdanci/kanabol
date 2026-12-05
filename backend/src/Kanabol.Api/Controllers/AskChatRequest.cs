namespace Kanabol.Api.Controllers;

/// <summary>
/// The question, whether its searches also read archived tasks and the tasks of archived projects, and the
/// asker's conversation to add it to; without one, the question starts a new conversation (SPEC section 23.1).
/// Model is the id of a chat model for a new conversation, for chat.choose_model (section 25.4).
/// </summary>
public sealed record AskChatRequest(string Question, bool IncludeArchived = false, Guid? ConversationId = null, string? Model = null);
