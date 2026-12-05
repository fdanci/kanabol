using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Auth;
using Kanabol.Application.Features.Chat;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Settings.Commands.SetDefaultChatModel;

/// <summary>
/// The default chat model (SPEC section 25.2). settings.manage is read again from the database, as for the work
/// schedule. With the chat off there is no list to choose from, 409 Chat.TurnedOff; a model not in Chat:Models is a
/// 400 on defaultModel. The one row's version makes the second of two changes at once a 409
/// Settings.ChangedMeanwhile, which changes nothing; without the row, as in tests, the first change makes it. Only
/// new conversations take it: a started one keeps its model (section 25.4).
/// </summary>
public sealed class SetDefaultChatModelCommandHandler(
    IAppDbContext db,
    CurrentPermissions currentPermissions,
    ICurrentUser currentUser,
    IClock clock,
    IOptions<ChatOptions> options,
    ILogger<SetDefaultChatModelCommandHandler> logger) : ICommandHandler<SetDefaultChatModelCommand, ChatModelSettingsDto>
{
    public async Task<Result<ChatModelSettingsDto>> Handle(SetDefaultChatModelCommand command, CancellationToken ct)
    {
        var held = await currentPermissions.Require(Permissions.SettingsManage, ct);
        if (held.IsFailure)
        {
            return held.Error;
        }

        if (!options.Value.Enabled)
        {
            return ChatErrors.TurnedOff;
        }

        if (options.Value.Find(command.DefaultModel) is not { } model)
        {
            return Error.Validation(new Dictionary<string, string[]>
            {
                [nameof(SetDefaultChatModelCommand.DefaultModel)] = ["This model isn't among the chat models of the server's configuration."],
            });
        }

        var before = (await db.DefaultChatModel(options.Value, ct)).Id;
        var settings = await db.ChatSettings.FirstOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = ChatSettings.Default();
            db.ChatSettings.Add(settings);
        }

        settings.ChooseDefaultModel(model.Id, currentUser.Id, clock.UtcNow);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return SettingsErrors.ChangedMeanwhile;
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            // Two first changes at once, each making the row.
            return SettingsErrors.ChangedMeanwhile;
        }

        logger.LogInformation("Default chat model changed by {UserId} from {OldModel} to {NewModel}", currentUser.Id, before, model.Id);
        return await db.ReadChatModelSettings(options.Value, ct);
    }
}
