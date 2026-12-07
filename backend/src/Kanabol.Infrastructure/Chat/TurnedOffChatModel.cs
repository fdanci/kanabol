using Kanabol.Application.Abstractions;

namespace Kanabol.Infrastructure.Chat;

/// <summary>
/// The chat model while Chat:Enabled is false (SPEC section 20.6): there's no model to call, so a call fails at
/// once instead of going anywhere. Nothing should call it: the chat answers 409 before asking a model.
/// </summary>
public sealed class TurnedOffChatModel : IChatModel
{
    public Task<ChatReply> AskAsync(ChatRequest request, CancellationToken ct) =>
        throw new ChatFailedException("The chat is off: Chat:Enabled is false.");

    public Task<ChatReply> StreamAsync(ChatRequest request, ChatListener listener, CancellationToken ct) => AskAsync(request, ct);
}
