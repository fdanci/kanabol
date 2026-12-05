using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Commands.DeleteConversation;
using Kanabol.Application.Features.Chat.Queries.GetConversation;
using Kanabol.Application.Features.Chat.Queries.GetConversations;
using Kanabol.Application.Features.Reports;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Tests.Features.Projects;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 23.1: the asker lists, reads and deletes their own conversations, and only those, the Admin's asking
/// included. The list has the latest question first, in pages; a conversation comes back with its questions in the
/// order they were asked, each as its asker got it. Someone else's conversation reads as one that doesn't exist, and
/// a delete leaves it alone. A deleted conversation takes its questions, and the calls to the models stay.
/// </summary>
public sealed class ChatConversationsTests(PostgresFixture postgres) : ProjectHandlerTest(postgres)
{
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static readonly ChatSourceDto _source =
        new(Guid.CreateVersion7(), "SUP-3", "Plăți refuzate", Guid.CreateVersion7(), "SUP", "Suport", Archived: false);

    private static readonly ChatSearchDto _search =
        new("plăți refuzate", "Suport", "Maria Stan", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), SearchDate.Completed, IncludeArchived: true, Found: 3);

    private static readonly ChatFiguresDto _figures =
        new("completed", null, "Maria Stan", new DateOnly(2026, 11, 2), new DateOnly(2026, 12, 1), ReportGranularity.Week);

    private static ChatQuestion Asked(
        string question,
        DateTimeOffset at,
        string answer = "Răspuns",
        ChatOutcome outcome = ChatOutcome.Answered,
        string model = "claude-sonnet-5-5") =>
        new(question, false, answer, outcome, "[]", "[]", "[]", 0, 0, 0, 0m, at, model);

    // The names come from Chat:Models with the chat off too (SPEC section 25.4).
    protected override void ConfigureServices(IServiceCollection services) =>
        services.Configure<ChatOptions>(options => options.Models = [FakeChatModel.Model("claude-sonnet-5-5", "Sonnet 5.5", "high")]);

    private async Task<ChatConversation> Saved(User owner, params ChatQuestion[] questions)
    {
        var conversation = new ChatConversation(owner.Id, questions[0]);
        foreach (var question in questions.Skip(1))
        {
            conversation.Add(question);
        }

        await using var db = Postgres.CreateContext();
        db.ChatConversations.Add(conversation);
        await db.SaveChangesAsync();
        return conversation;
    }

    [Fact]
    public async Task GetConversations_GivesOnlyTheAskersOwn_TheLatestQuestionFirst_WithHowManyQuestions()
    {
        var me = await CreateUser("me@example.com");
        var other = await CreateUser("other@example.com");
        var older = await Saved(me, Asked("Veche", _now), Asked("Tot veche", _now.AddMinutes(1)));
        var newer = await Saved(me, Asked("Nouă", _now.AddHours(1)));
        var revived = await Saved(me, Asked("Începută prima", _now.AddMinutes(-30)), Asked("Reluată", _now.AddHours(2)));
        await Saved(other, Asked("A altcuiva", _now.AddHours(3)));
        SignIn(me);

        var page = await Ask<GetConversationsQuery, Page<ChatConversationSummaryDto>>(new GetConversationsQuery());

        page.IsSuccess.Should().BeTrue();
        page.Value.Items.Should().Equal(
            new ChatConversationSummaryDto(revived.Id, "Începută prima", _now.AddMinutes(-30), _now.AddHours(2), 2),
            new ChatConversationSummaryDto(newer.Id, "Nouă", _now.AddHours(1), _now.AddHours(1), 1),
            new ChatConversationSummaryDto(older.Id, "Veche", _now, _now.AddMinutes(1), 2));
        page.Value.TotalCount.Should().Be(3);
    }

    [Fact]
    public async Task GetConversations_InPages_KeepsTheOrder_AcrossThem()
    {
        var me = await CreateUser("me@example.com");
        var saved = new List<ChatConversation>();
        for (var i = 0; i < 5; i++)
        {
            saved.Add(await Saved(me, Asked($"Întrebarea {i}", _now.AddMinutes(i))));
        }

        SignIn(me);

        var first = await Ask<GetConversationsQuery, Page<ChatConversationSummaryDto>>(new GetConversationsQuery { Page = 1, PageSize = 2 });
        var third = await Ask<GetConversationsQuery, Page<ChatConversationSummaryDto>>(new GetConversationsQuery { Page = 3, PageSize = 2 });

        first.Value.Items.Select(item => item.Id).Should().Equal(saved[4].Id, saved[3].Id);
        third.Value.Items.Select(item => item.Id).Should().Equal(saved[0].Id);
        third.Value.Should().BeEquivalentTo(new { Number = 3, PageSize = 2, TotalCount = 5 });
    }

    [Fact]
    public async Task GetConversations_ForSomeoneWithoutAny_IsAnEmptyPage()
    {
        var me = await CreateUser("me@example.com");
        await Saved(await CreateUser("other@example.com"), Asked("A altcuiva", _now));
        SignIn(me);

        var page = await Ask<GetConversationsQuery, Page<ChatConversationSummaryDto>>(new GetConversationsQuery());

        page.Value.Items.Should().BeEmpty();
        page.Value.TotalCount.Should().Be(0);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task GetConversations_WithAPageOutOfRange_IsAValidationError(int number, int size)
    {
        SignIn(await CreateUser("me@example.com"));

        var page = await Ask<GetConversationsQuery, Page<ChatConversationSummaryDto>>(new GetConversationsQuery { Page = number, PageSize = size });

        page.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public async Task GetConversation_GivesItsQuestionsInOrder_EachAsItsAskerGotIt()
    {
        var me = await CreateUser("me@example.com");
        var first = new ChatQuestion(
            "Ce probleme au fost la plăți?", true, "La plăți e SUP-3.", ChatOutcome.Answered,
            SavedLists.Write([_source]), SavedLists.Write([_search]), SavedLists.Write([_figures]), 12, 3401, 120, 0.0160043m, _now, "claude-sonnet-5-5");
        var conversation = await Saved(me, first, Asked("Și la livrări?", _now.AddMinutes(3), answer: "", outcome: ChatOutcome.RoundLimit));
        SignIn(me);

        var result = await Ask<GetConversationQuery, ChatConversationDto>(new GetConversationQuery(conversation.Id));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        var read = result.Value;
        read.Should().BeEquivalentTo(new { conversation.Id, Title = "Ce probleme au fost la plăți?", StartedAt = _now, LastAskedAt = _now.AddMinutes(3) });
        read.Questions.Select(question => question.Question).Should().Equal("Ce probleme au fost la plăți?", "Și la livrări?");
        var answered = read.Questions[0];
        answered.Should().BeEquivalentTo(new
        {
            first.Id,
            IncludeArchived = true,
            Text = "La plăți e SUP-3.",
            Outcome = ChatOutcome.Answered,
            Tokens = new ChatTokensDto(12, 3401, 120),
            AskedAt = _now,
        });
        answered.Sources.Should().Equal(_source);
        answered.Searches.Should().Equal(_search);
        answered.Figures.Should().Equal(_figures);
        read.Questions[1].Should().BeEquivalentTo(new { Text = "", Outcome = ChatOutcome.RoundLimit });
        read.Questions[1].Sources.Should().BeEmpty();
    }

    // SPEC section 23.1: nobody reads someone else's conversation, the Admin included, and it can't tell one exists.
    [Fact]
    public async Task GetConversation_OfSomeoneElse_IsNotFound_AsOneThatDoesntExist()
    {
        var owner = await CreateUser("owner@example.com");
        var conversation = await Saved(owner, Asked("A proprietarului", _now));
        SignIn(await CreateUser("admin@example.com"));

        var theirs = await Ask<GetConversationQuery, ChatConversationDto>(new GetConversationQuery(conversation.Id));
        var none = await Ask<GetConversationQuery, ChatConversationDto>(new GetConversationQuery(Guid.CreateVersion7()));

        theirs.Error.Should().Be(ChatErrors.ConversationNotFound);
        none.Error.Should().Be(ChatErrors.ConversationNotFound);
    }

    [Fact]
    public async Task DeleteConversation_TakesItsQuestions_LeavesTheOthers_AndTheCallsToTheModels()
    {
        var me = await CreateUser("me@example.com");
        var gone = await Saved(me, Asked("Prima", _now), Asked("A doua", _now.AddMinutes(1)));
        var kept = await Saved(me, Asked("Rămâne", _now));
        await using (var db = Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall("claude-opus-5-5", 3401, 120, 0, 0, 0.016004m, _now));
            db.EmbeddingCalls.Add(new EmbeddingCall(EmbeddingPurpose.Search, "text-embedding-3-small", 1, 12, 0.0000003m, _now));
            await db.SaveChangesAsync();
        }

        SignIn(me);

        var result = await Handle<DeleteConversationCommand, Unit>(new DeleteConversationCommand(gone.Id));

        result.IsSuccess.Should().BeTrue();
        await using var read = Postgres.CreateContext();
        (await read.ChatConversations.Select(conversation => conversation.Id).ToListAsync()).Should().Equal(kept.Id);
        (await read.ChatQuestions.Select(question => question.Question).ToListAsync()).Should().Equal("Rămâne");
        (await read.ChatCalls.CountAsync()).Should().Be(1);
        (await read.EmbeddingCalls.CountAsync()).Should().Be(1);
        Logs.Entries.Should().Contain(entry => entry.Message == $"Chat conversation {gone.Id} deleted with its questions");
        Logs.Entries.Should().NotContain(entry => entry.Message.Contains("Prima", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteConversation_OfSomeoneElse_IsNotFound_AndLeavesItAlone()
    {
        var owner = await CreateUser("owner@example.com");
        var conversation = await Saved(owner, Asked("A proprietarului", _now));
        SignIn(await CreateUser("admin@example.com"));

        var result = await Handle<DeleteConversationCommand, Unit>(new DeleteConversationCommand(conversation.Id));

        result.Error.Should().Be(ChatErrors.ConversationNotFound);
        await using var read = Postgres.CreateContext();
        (await read.ChatQuestions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DeleteConversation_ASecondTime_IsNotFound()
    {
        var me = await CreateUser("me@example.com");
        var conversation = await Saved(me, Asked("Prima", _now));
        SignIn(me);
        (await Handle<DeleteConversationCommand, Unit>(new DeleteConversationCommand(conversation.Id))).IsSuccess.Should().BeTrue();

        var again = await Handle<DeleteConversationCommand, Unit>(new DeleteConversationCommand(conversation.Id));

        again.Error.Should().Be(ChatErrors.ConversationNotFound);
    }

    // SPEC section 25.4: the conversation's model and each question's, by name from the configuration, with the chat
    // off; a question from before group 33 has none, and a model no longer in the list has no name.
    [Fact]
    public async Task GetConversation_NamesItsModelAndEachQuestions_NoneFromBefore_NoNameOutsideTheList()
    {
        var me = await CreateUser("me@example.com");
        var kept = await Saved(me, Asked("Veche", _now), Asked("Nouă", _now.AddMinutes(1)));
        var gone = await Saved(me, Asked("Pe Opus", _now, model: "claude-opus-5-5"));
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE chat_questions SET model = NULL WHERE question = 'Veche'");
        }

        SignIn(me);

        var read = (await Ask<GetConversationQuery, ChatConversationDto>(new GetConversationQuery(kept.Id))).Value;
        read.Model.Should().Be(new ChatModelDto("claude-sonnet-5-5", "Sonnet 5.5"));
        read.Questions.Select(question => question.Model).Should().Equal(null, new ChatModelDto("claude-sonnet-5-5", "Sonnet 5.5"));
        var outside = (await Ask<GetConversationQuery, ChatConversationDto>(new GetConversationQuery(gone.Id))).Value;
        outside.Model.Should().Be(new ChatModelDto("claude-opus-5-5", null));
        outside.Questions.Single().Model.Should().Be(new ChatModelDto("claude-opus-5-5", null));
    }
}
