using System.Text.Json.Nodes;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kanabol.Application.Tests.Database;

/// <summary>
/// chat_conversations and chat_questions on a real PostgreSQL (SPEC section 23.1): a conversation comes back with
/// its questions in order and everything they kept; the JSON comes back the same content; a deleted conversation
/// takes its questions and leaves the calls to the models, which give the costs; and the database itself refuses a
/// text that isn't JSON and a user who has conversations.
/// </summary>
public sealed class ChatConversationPersistenceTests(PostgresFixture postgres) : PostgresTest(postgres)
{
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private const string Sources =
        """[{"id":"0193a7c0-0000-7000-8000-000000000001","key":"FAC-3","title":"Plăți refuzate","projectId":"0193a7c0-0000-7000-8000-000000000002","projectKey":"FAC","projectName":"Facturare","archived":false}]""";

    private const string Searches =
        """[{"query":"plăți refuzate","project":"Facturare","person":"Ștefan Pădure","from":"2026-11-01","to":"2026-11-30","date":"Created","includeArchived":false,"found":3}]""";

    private const string Figures =
        """[{"kind":"completed","project":null,"person":"Ștefan Pădure","from":"2026-11-02","to":"2026-12-01","by":null}]""";

    [Fact]
    public async Task Save_ThenRead_GivesTheConversation_WithItsQuestionsInOrder_AndAllTheyKept()
    {
        var owner = await AUser();
        var first = new ChatQuestion(
            "Ce probleme au fost la plăți?", true, "La plăți e FAC-3.", ChatOutcome.Answered,
            Sources, Searches, Figures, 12, 3401, 120, 0.0160043m, _now, "claude-sonnet-5-5");
        var second = new ChatQuestion("Și la livrări?", false, "", ChatOutcome.RoundLimit, "[]", "[]", "[]", 0, 9000, 300, 0.042m, _now.AddMinutes(3), "claude-sonnet-5-5");
        var conversation = new ChatConversation(owner.Id, first);
        conversation.Add(second);
        await Save(conversation);

        await using var read = Postgres.CreateContext();
        var stored = await read.ChatConversations.Include(row => row.Questions).SingleAsync();

        stored.Should().BeEquivalentTo(new
        {
            conversation.Id,
            UserId = owner.Id,
            Title = "Ce probleme au fost la plăți?",
            StartedAt = _now,
            LastAskedAt = _now.AddMinutes(3),
        });
        stored.Questions.OrderBy(question => question.AskedAt).Should().BeEquivalentTo(
            new object[]
            {
                new
                {
                    first.Id,
                    ConversationId = conversation.Id,
                    Question = "Ce probleme au fost la plăți?",
                    IncludeArchived = true,
                    Answer = "La plăți e FAC-3.",
                    Outcome = ChatOutcome.Answered,
                    SearchTokens = 12,
                    InputTokens = 3401,
                    OutputTokens = 120,
                    CostUsd = 0.0160043m,
                    AskedAt = _now,
                },
                new { second.Id, Answer = "", Outcome = ChatOutcome.RoundLimit, CostUsd = 0.042m, AskedAt = _now.AddMinutes(3) },
            },
            options => options.WithStrictOrdering());
    }

    // jsonb keeps the content, not the spelling: the keys may come back in another order.
    [Fact]
    public async Task TheSourcesSearchesAndFigures_ComeBackTheSameJson_WithTheDiacritics()
    {
        var owner = await AUser();
        await Save(new ChatConversation(owner.Id, new ChatQuestion("Întrebare", false, "Răspuns", ChatOutcome.Answered, Sources, Searches, Figures, 0, 0, 0, 0m, _now, "claude-sonnet-5-5")));

        await using var read = Postgres.CreateContext();
        var stored = await read.ChatQuestions.SingleAsync();

        JsonNode.DeepEquals(JsonNode.Parse(stored.Sources), JsonNode.Parse(Sources)).Should().BeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(stored.Searches), JsonNode.Parse(Searches)).Should().BeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(stored.Figures), JsonNode.Parse(Figures)).Should().BeTrue();
        stored.Searches.Should().Contain("Ștefan Pădure");
    }

    // Section 23.2: the questions saved before the prices have no cost, and read as such, not as 0.
    [Fact]
    public async Task AQuestionSavedBeforeThePrices_HasNoCost()
    {
        var owner = await AUser();
        await Save(new ChatConversation(owner.Id, new ChatQuestion("Întrebare", false, "Răspuns", ChatOutcome.Answered, "[]", "[]", "[]", 12, 3401, 120, 0.0160043m, _now, "claude-sonnet-5-5")));
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE chat_questions SET cost_usd = NULL");
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatQuestions.SingleAsync()).CostUsd.Should().BeNull();
    }

    [Fact]
    public async Task TheOutcome_IsStoredAsItsName()
    {
        var owner = await AUser();
        await Save(new ChatConversation(owner.Id, new ChatQuestion("Întrebare", false, "", ChatOutcome.Refused, "[]", "[]", "[]", 0, 0, 0, 0m, _now, "claude-sonnet-5-5")));

        await using var read = Postgres.CreateContext();
        var outcome = await read.Database.SqlQuery<string>($"SELECT outcome AS \"Value\" FROM chat_questions").SingleAsync();

        outcome.Should().Be("Refused");
    }

    [Fact]
    public async Task AQuestionAddedLater_IsSavedIntoTheSameConversation()
    {
        var owner = await AUser();
        var conversation = new ChatConversation(owner.Id, new ChatQuestion("Prima", false, "Unu", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now, "claude-sonnet-5-5"));
        await Save(conversation);

        await using (var db = Postgres.CreateContext())
        {
            var stored = await db.ChatConversations.Include(row => row.Questions).SingleAsync();
            stored.Add(new ChatQuestion("A doua", false, "Doi", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now.AddHours(1), "claude-sonnet-5-5"));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatQuestions.Where(question => question.ConversationId == conversation.Id).CountAsync()).Should().Be(2);
        (await read.ChatConversations.SingleAsync()).LastAskedAt.Should().Be(_now.AddHours(1));
    }

    [Fact]
    public async Task Deleting_AConversation_TakesItsQuestions_AndLeavesTheCallsToTheModels()
    {
        var owner = await AUser();
        var gone = new ChatConversation(owner.Id, new ChatQuestion("Prima", false, "Unu", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now, "claude-sonnet-5-5"));
        gone.Add(new ChatQuestion("A doua", false, "Doi", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now.AddMinutes(1), "claude-sonnet-5-5"));
        var kept = new ChatConversation(owner.Id, new ChatQuestion("Alta", false, "Trei", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now, "claude-sonnet-5-5"));
        await Save(gone, kept);
        await using (var db = Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall("claude-opus-5-5", 3401, 120, 0, 0, 0.016004m, _now));
            db.EmbeddingCalls.Add(new EmbeddingCall(EmbeddingPurpose.Search, "text-embedding-3-small", 1, 12, 0.0000003m, _now));
            await db.SaveChangesAsync();
        }

        await using (var db = Postgres.CreateContext())
        {
            db.ChatConversations.Remove(await db.ChatConversations.SingleAsync(row => row.Id == gone.Id));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatConversations.Select(row => row.Id).ToListAsync()).Should().Equal(kept.Id);
        (await read.ChatQuestions.Select(row => row.Question).ToListAsync()).Should().Equal("Alta");
        (await read.ChatCalls.CountAsync()).Should().Be(1);
        (await read.EmbeddingCalls.CountAsync()).Should().Be(1);
    }

    // The domain checks the lists too; this is the database's own guard, for whatever writes around it.
    [Fact]
    public async Task TheDatabase_RefusesSourcesThatArentJson()
    {
        var owner = await AUser();
        var conversation = new ChatConversation(owner.Id, new ChatQuestion("Întrebare", false, "Răspuns", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now, "claude-sonnet-5-5"));
        await Save(conversation);

        await using var db = Postgres.CreateContext();
        // A plain literal, with no cast of its own: only the column's type can refuse it.
        var writing = () => db.Database.ExecuteSqlAsync($"UPDATE chat_questions SET sources = 'nu e JSON'");

        (await writing.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.InvalidTextRepresentation);
    }

    // Users are deactivated, never deleted; the key keeps a conversation from losing its owner.
    [Fact]
    public async Task AUserWithConversations_CantBeDeleted()
    {
        var owner = await AUser();
        await Save(new ChatConversation(owner.Id, new ChatQuestion("Întrebare", false, "Răspuns", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, 0m, _now, "claude-sonnet-5-5")));

        await using var db = Postgres.CreateContext();
        var deleting = () => db.Database.ExecuteSqlAsync($"DELETE FROM users WHERE id = {owner.Id}");

        (await deleting.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("fk_chat_conversations_users_user_id");
    }

    [Fact]
    public async Task TheListOfSomeonesConversations_HasAnIndexOnTheOwnerAndTheLastMoment()
    {
        await using var db = Postgres.CreateContext();
        var definition = await db.Database
            .SqlQuery<string>($"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_chat_conversations_user_id_last_asked_at'")
            .SingleAsync();

        definition.Should().Contain("(user_id, last_asked_at)");
    }

    private async Task<User> AUser()
    {
        var role = new Role("Member", isSystem: false);
        var user = new UserBuilder().InRole(role).Build();
        await using var db = Postgres.CreateContext();
        db.AddRange(role, user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task Save(params ChatConversation[] conversations)
    {
        await using var db = Postgres.CreateContext();
        db.ChatConversations.AddRange(conversations);
        await db.SaveChangesAsync();
    }
}
