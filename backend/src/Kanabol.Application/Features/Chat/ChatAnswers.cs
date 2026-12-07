using System.Collections.Concurrent;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The answers flowing now (SPEC section 28.4), in the API's memory, each with its asker and its stop. There is one
/// API, so a restart loses them, as it loses any answer under way. Start gives an answer its id, Stop stops one of the
/// asker's own and nobody else's, and End takes it out once it has ended. A singleton.
/// </summary>
public sealed class ChatAnswers
{
    private readonly ConcurrentDictionary<Guid, (Guid UserId, CancellationTokenSource Stop)> _flowing = new();

    /// <summary>How many answers are flowing now.</summary>
    public int Count => _flowing.Count;

    /// <summary>A new answer of the user's, with the id it's stopped by and the stop it reads.</summary>
    public (Guid Id, CancellationToken Stop) Start(Guid userId)
    {
        var id = Guid.CreateVersion7();
        var stop = new CancellationTokenSource();
        _flowing[id] = (userId, stop);
        return (id, stop.Token);
    }

    /// <summary>
    /// Stops the answer, if it's the user's and still flowing. Someone else's reads as one that doesn't exist, and is
    /// left alone; one that ended a moment before is gone already.
    /// </summary>
    public bool Stop(Guid userId, Guid answerId)
    {
        if (!_flowing.TryGetValue(answerId, out var flowing) || flowing.UserId != userId)
        {
            return false;
        }

        try
        {
            flowing.Stop.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            // It ended between the lookup and the stop.
            return false;
        }
    }

    /// <summary>Takes the answer out, once it has ended however it ended.</summary>
    public void End(Guid answerId)
    {
        if (_flowing.TryRemove(answerId, out var flowing))
        {
            flowing.Stop.Dispose();
        }
    }
}
