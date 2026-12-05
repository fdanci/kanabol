using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Auth;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Application.Features.Settings.Commands.SetDefaultChatModel;
using Kanabol.Application.Features.Settings.Queries.GetChatModelSettings;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Settings;

/// <summary>
/// The default chat model (SPEC section 25.2, group 33): settings.manage reads the models of Chat:Models with their
/// list prices and the default one, the first until the Admin chooses; a change, with settings.manage read again from
/// the database, saves the one row, logs who made it from which model to which, and refuses a model outside the list,
/// the chat off and the second of two changes at once.
/// </summary>
public sealed class ChatModelSettingsHandlerTests(PostgresFixture postgres) : ManagementHandlerTest(postgres)
{
    private const string Haiku = "claude-haiku-5-5";
    private const string Sonnet = "claude-sonnet-5-5";

    // On, the chat needs the vectorization on as well (SPEC section 20.6).
    protected override void ConfigureServices(IServiceCollection services) =>
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        }).Configure<ChatOptions>(options =>
        {
            options.Enabled = true;
            var haiku = FakeChatModel.Model(Haiku, "Haiku 5.5");
            (haiku.InputUsdPerMillionTokens, haiku.OutputUsdPerMillionTokens) = (0.1m, 0.5m);
            var sonnet = FakeChatModel.Model(Sonnet, "Sonnet 5.5", "high");
            (sonnet.InputUsdPerMillionTokens, sonnet.OutputUsdPerMillionTokens) = (2m, 10m);
            options.Models = [haiku, new ChatModelOptions(), sonnet];
            options.MonthlyLimitUsd = FakeChatModel.MonthlyLimitUsd;
        });

    private Task<Result<ChatModelSettingsDto>> Read() =>
        Get<IQueryHandler<GetChatModelSettingsQuery, ChatModelSettingsDto>>().Handle(new GetChatModelSettingsQuery(), CancellationToken.None);

    private Task<Result<ChatModelSettingsDto>> Set(string model) =>
        Get<ICommandHandler<SetDefaultChatModelCommand, ChatModelSettingsDto>>().Handle(new SetDefaultChatModelCommand(model), CancellationToken.None);

    private async Task<List<ChatSettings>> Stored()
    {
        await using var db = Postgres.CreateContext();
        return await db.ChatSettings.AsNoTracking().ToListAsync();
    }

    private void ChatIs(bool enabled) => Get<IOptions<ChatOptions>>().Value.Enabled = enabled;

    // The tests empty every table first; the migration's row has no model either.
    [Fact]
    public async Task Get_GivesTheModelsInTheirOrder_WithTheirListPrices_AndTheFirstAsDefault()
    {
        await SignInWith(Permissions.SettingsManage);

        (await Read()).Value.Should().BeEquivalentTo(new ChatModelSettingsDto(
            Enabled: true,
            [new ChatModelPriceDto(Haiku, "Haiku 5.5", 0.1m, 0.5m), new ChatModelPriceDto(Sonnet, "Sonnet 5.5", 2m, 10m)],
            Haiku));
    }

    [Fact]
    public async Task Get_WithTheChatOff_IsOff_WithNoModelAndNoDefault()
    {
        await SignInWith(Permissions.SettingsManage);
        ChatIs(enabled: false);

        (await Read()).Value.Should().BeEquivalentTo(new ChatModelSettingsDto(Enabled: false, [], DefaultModel: null));
    }

    [Fact]
    public async Task Set_WithSettingsManage_SavesItAndAnswersIt()
    {
        var manager = await SignInWith(Permissions.SettingsManage);

        var result = await Set(Sonnet);

        result.Value.DefaultModel.Should().Be(Sonnet);
        (await Read()).Value.DefaultModel.Should().Be(Sonnet);
        var stored = (await Stored()).Should().ContainSingle().Subject;
        stored.Id.Should().Be(ChatSettings.TheId);
        (stored.DefaultModel, stored.UpdatedById, stored.UpdatedAt).Should().Be((Sonnet, manager.Id, Now));
    }

    [Fact]
    public async Task Set_Always_LogsWhoChangedItFromWhichModelToWhich()
    {
        var manager = await SignInWith(Permissions.SettingsManage);

        await Set(Sonnet);
        await Set(Haiku);

        Logs.Entries.Where(entry => entry.Level == LogLevel.Information && entry.Message.StartsWith("Default chat model", StringComparison.Ordinal))
            .Select(entry => entry.Message)
            .Should().Equal(
                $"Default chat model changed by {manager.Id} from {Haiku} to {Sonnet}",
                $"Default chat model changed by {manager.Id} from {Sonnet} to {Haiku}");
    }

    [Theory]
    [InlineData("claude-opus-5-5")]
    [InlineData("claude-sonnet-5-5 ")]
    [InlineData("Sonnet 5.5")]
    [InlineData("")]
    public async Task Set_AModelNotInTheList_ReturnsAValidationErrorOnDefaultModel_AndChangesNothing(string model)
    {
        await SignInWith(Permissions.SettingsManage);

        (await Set(model)).Error.Should().BeOfType<ValidationError>().Which.Errors.Keys.Should().Equal(nameof(SetDefaultChatModelCommand.DefaultModel));
        (await Stored()).Should().BeEmpty();
    }

    [Fact]
    public async Task Set_WithTheChatOff_ReturnsTurnedOff()
    {
        await SignInWith(Permissions.SettingsManage);
        ChatIs(enabled: false);

        (await Set(Sonnet)).Error.Should().Be(ChatErrors.TurnedOff);
        (await Stored()).Should().BeEmpty();
    }

    [Fact]
    public async Task Set_WithoutSettingsManage_ReturnsPermissionRequiredAndChangesNothing()
    {
        SignIn(await CreateUser(permissions: Permissions.ChatChooseModel));

        (await Set(Sonnet)).Error.Should().Be(AuthErrors.PermissionRequired);
        (await Stored()).Should().BeEmpty();
    }

    // The token may still say settings.manage after the role lost it: the database decides (SPEC section 4.4).
    [Fact]
    public async Task Set_WhenTheRoleLostSettingsManage_ReturnsPermissionRequired()
    {
        var manager = await SignInWith(Permissions.SettingsManage);
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM role_permissions WHERE role_id = (SELECT role_id FROM users WHERE id = {manager.Id})");
        }

        (await Set(Sonnet)).Error.Should().Be(AuthErrors.PermissionRequired);
    }

    [Fact]
    public async Task Set_TwoAtOnce_TheSecondGetsChangedMeanwhile()
    {
        var manager = await SignInWith(Permissions.SettingsManage);
        await Set(Haiku);

        // The first read of the clock comes after the row was read, right before the save.
        var first = await PausedAtClockCall(
            1,
            () => HandleInOwnScope<SetDefaultChatModelCommand, ChatModelSettingsDto>(new SetDefaultChatModelCommand(Sonnet)),
            async () => (await HandleInOwnScope<SetDefaultChatModelCommand, ChatModelSettingsDto>(new SetDefaultChatModelCommand(Sonnet))).IsSuccess.Should().BeTrue());

        first.Error.Should().Be(SettingsErrors.ChangedMeanwhile);
        (await Read()).Value.DefaultModel.Should().Be(Sonnet, $"{manager.Id} made both");
    }
}
