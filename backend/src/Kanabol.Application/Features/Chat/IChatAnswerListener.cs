namespace Kanabol.Application.Features.Chat;

/// <summary>
/// Who reads an answer as it flows (SPEC section 28.6): the API's stream of events. Started comes once, after the
/// checks that refuse a question and before any call to a model, with the id the answer is stopped by. Written gives
/// each piece of the text as the asker gets it, the names put back and no alias cut in two. Withdrawn says the text
/// so far isn't the answer: the model asked for tools after it. The end, the answer or the failure, is the handler's
/// result. None of them throws when the asker is gone: the answer goes on to its end (section 28.4).
/// </summary>
public interface IChatAnswerListener
{
    Task StartedAsync(Guid answerId);

    Task WrittenAsync(string text);

    Task WithdrawnAsync();
}
