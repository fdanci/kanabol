using Kanabol.Domain.Common;

namespace Kanabol.Domain.Chat;

/// <summary>
/// The chat's settings that the Admin changes from "Setări generale" (SPEC section 25.2): for now the default model,
/// one row for the whole application, as the work schedule. DefaultModel is the id of a model of Chat:Models, empty
/// until the first choice; the list itself stays in the server's configuration, so a model that leaves it isn't
/// rewritten here, and is the default again if it comes back.
/// </summary>
public sealed class ChatSettings : Entity
{
    /// <summary>The one row's id, so a second can't be made: shaped as UUID v7, as every id is.</summary>
    public static readonly Guid TheId = Guid.Parse("00000000-0000-7000-8000-000000000002");

    private ChatSettings()
    {
    }

    /// <summary>The id of the default model the Admin chose; empty until then, when the first of the list is.</summary>
    public string? DefaultModel { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedById { get; private set; }

    /// <summary>No model chosen, as the migration puts it.</summary>
    public static ChatSettings Default() => new() { Id = TheId };

    /// <summary>Whether the model is in the list is the application's to check: the list is configuration.</summary>
    public void ChooseDefaultModel(string model, Guid changedById, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        DefaultModel = model;
        UpdatedAt = now;
        UpdatedById = changedById;
    }
}
