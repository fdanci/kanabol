using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Search;
using Kanabol.Domain.Settings;
using Kanabol.Domain.Tasks;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 22, in the tool loop: people's names don't reach the chat model. The question and every tool's
/// result go to it with aliases; the arguments of its calls and its answer come back with the names, so the tools
/// run on names and the person reads names. What the model wrote goes back to it as it wrote it. The filters of
/// the searches and of the figures and the logs come from the application, not through the model. On a real
/// PostgreSQL, against the fake models, which keep every request they got.
/// </summary>
public sealed class AskChatAliasesTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string OtherHyphen = "\u2011";

    private static readonly float[] _east = [1f, 0f];
    private static readonly float[] _northEast = [0.8f, 0.6f];

    private readonly FakeEmbeddingModel _embeddings = new();
    private readonly FakeChatModel _chat = new();

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.FilesEnabled = true;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        });
        services.Configure<ChatOptions>(options =>
        {
            options.Enabled = true;
            options.Models = [FakeChatModel.Model()];
            options.MonthlyLimitUsd = FakeChatModel.MonthlyLimitUsd;
        });
        services.AddSingleton<IEmbeddingModel>(_embeddings);
        services.AddSingleton<IChatModel>(_chat);
    }

    private async Task<ChatAnswerDto> Answer(string question)
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand(question, IncludeArchived: false), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    /// <summary>The builder names everyone Ana Pop, so every user here has a name of their own, the owner too.</summary>
    private async Task<(Project Project, User Owner)> AProject()
    {
        var owner = await CreateUserNamed("Maria Stan", "owner@example.com");
        var project = await CreateProject(builder => builder.WithKey("SUP").WithName("Suport").OwnedBy(owner));
        SignIn(owner);
        return (project, owner);
    }

    private async Task Embed()
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
    }

    /// <summary>Everything a request carries that a person or a tool wrote: the question and the results of the tools.</summary>
    private static string Sent(ChatRequest request) => string.Join('\n', request.Messages.SelectMany(message => message switch
    {
        ChatMessage.FromPerson person => [person.Text],
        ChatMessage.ToolResults results => results.Results.Select(result => result.Content),
        _ => (IEnumerable<string>)[],
    }));

    [Fact]
    public async Task Handle_SendsTheModelAliases_InTheQuestionAndInEveryToolsResult_AndGivesThePersonAndTheToolsTheNames()
    {
        var (project, owner) = await AProject();
        var dan = await CreateUserNamed("Dan Ionescu", "dan@example.com");
        var ioana = await CreateUserNamed("Ioana Marin", "ioana@example.com");
        const string Description = "Cerut de Ioana Marin, de văzut cu dan ionescu.";
        var open = new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(1).WithTitle("Backup zilnic").WithDescription(Description).AssignedTo(dan).Build();
        var done = new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(2).WithTitle("Restaurare de probă").AssignedTo(ioana).Build();
        var hours = new WorkingHours(WorkSchedule.Default(), TimeZoneInfo.Utc);
        done.CreatedAt = new DateTimeOffset(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
        done.MoveTo(ColumnAt(project, 1), 0, owner.Id, new DateTimeOffset(2026, 10, 5, 9, 0, 0, TimeSpan.Zero), hours: hours);
        done.MoveTo(DoneColumn(project), 0, owner.Id, new DateTimeOffset(2026, 10, 5, 13, 0, 0, TimeSpan.Zero), hours: hours);
        await AddTasks(project, open, done);
        _embeddings.Give("Backup zilnic" + TaskText.Separator + Description, _east);
        _embeddings.Give("Restaurare de probă", _northEast);
        _embeddings.Give("backup", _east);
        await Embed();
        const string SearchByAlias = """{"query":"backup","person":"Om-1"}""";
        _chat.AskFor(
                (SearchTasksTool.Name, SearchByAlias),
                (GetTaskTool.Name, """{"key":"SUP-1"}"""),
                (CountTasksTool.Name, """{"person":"Om-1"}"""),
                (ReportTool.Name, """{"report":"completed","from":"2026-10-05","to":"2026-10-11"}"""))
            .Answer("Om-1 are un task deschis, SUP-1, cerut de Om-2. **Om-2** a terminat unul.");

        var answer = await Answer("Ce are de făcut Dan Ionescu și ce a terminat ioana marin?");

        _chat.Calls.Should().HaveCount(2);
        _chat.Calls[0].Messages.Should().Equal(new ChatMessage.FromPerson("Ce are de făcut Om-1 și ce a terminat Om-2?"));
        var second = _chat.Calls[1].Messages;
        var results = second[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results;
        results.Should().HaveCount(4).And.OnlyContain(result => !result.Failed);
        foreach (var call in _chat.Calls)
        {
            Sent(call).Should().NotContainEquivalentOf("Ionescu").And.NotContainEquivalentOf("Marin");
            call.Instructions.Should().NotContainEquivalentOf("Ionescu").And.NotContainEquivalentOf("Marin");
        }

        results[0].Content.Should().Contain("\"person\":\"Om-1\"", "the search ran for the person the alias stands for")
            .And.Contain("Cerut de Om-2, de văzut cu Om-1.", "a whole name in a task's text is hidden too");
        results[1].Content.Should().Contain("\"assignees\":[\"Om-1\"]");
        results[2].Content.Should().Contain("\"person\":\"Om-1\"").And.Contain("\"open\":1");
        results[3].Content.Should().Contain("{\"name\":\"Om-2\",\"count\":1}", "a row by person has the alias and the same figure");
        second[1].Should().BeOfType<ChatMessage.FromModel>().Which.Reply.ToolCalls[0].Arguments
            .Should().Be(SearchByAlias, "what the model wrote goes back to it as it wrote it");

        answer.Text.Should().Be("Dan Ionescu are un task deschis, SUP-1, cerut de Ioana Marin. **Ioana Marin** a terminat unul.");
        answer.Sources.Select(source => source.Key).Should().Equal("SUP-1");
        answer.Searches.Should().ContainSingle().Which.Should().Match<ChatSearchDto>(search => search.Person == "Dan Ionescu" && search.Found == 1);
        answer.Figures.Select(figures => (figures.Kind, figures.Person)).Should().Equal((FigureFilters.TasksNow, "Dan Ionescu"), ("completed", null));
        Logs.Entries.Should().Contain(entry => entry.Message.EndsWith("2 names went as aliases", StringComparison.Ordinal));
        Logs.Entries.Should().NotContain(entry =>
            entry.Message.Contains("Ionescu", StringComparison.OrdinalIgnoreCase)
            || entry.Message.Contains("Marin", StringComparison.OrdinalIgnoreCase)
            || entry.Message.Contains("Om-1", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Handle_ATaskFoundByAComment_SendsTheCommentWithItsAuthorAsAnAlias_AndItsSourceSaysWhereItWasFound()
    {
        var (project, owner) = await AProject();
        var dan = await CreateUserNamed("Dan Ionescu", "dan@example.com");
        var printer = new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(1).WithTitle("Imprimanta").Build();
        var monthly = new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(2).WithTitle("Raport lunar").Build();
        await AddTasks(project, printer, monthly);
        const string Body = "Raportul lunar l-a scos Dan Ionescu de pe ea.";
        DateTimeOffset written;
        await using (var db = Postgres.CreateContext())
        {
            var comment = new Comment(printer.Id, dan.Id, Body);
            db.Comments.Add(comment);
            await db.SaveChangesAsync();
            written = comment.CreatedAt;
        }

        _embeddings.Give("Imprimanta", [0f, 1f]);
        _embeddings.Give("Raport lunar", _northEast);
        _embeddings.Give(Body, _east);
        _embeddings.Give("raport", _east);
        await Embed();
        _chat.AskFor((SearchTasksTool.Name, """{"query":"raport"}""")).Answer("L-a scos Om-1, de pe imprimanta din SUP-1; raportul e SUP-2.");

        var answer = await Answer("Cine a scos raportul?");

        var result = _chat.Calls[1].Messages[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results.Single().Content;
        result.Should().Contain("\"found_in\":\"comment\"").And.Contain("\"author\":\"Om-1\"").And.Contain("l-a scos Om-1 de pe ea");
        Sent(_chat.Calls[1]).Should().NotContainEquivalentOf("Ionescu");
        answer.Text.Should().Be("L-a scos Dan Ionescu, de pe imprimanta din SUP-1; raportul e SUP-2.");
        answer.Sources.Select(source => source.Key).Should().Equal("SUP-1", "SUP-2");
        answer.Sources[0].FoundIn.Should().Be(new FoundInDto(EmbeddingSource.Comment, "Dan Ionescu", written, null), "the person reads the name");
        answer.Sources[1].FoundIn.Should().BeNull();
        answer.Searches.Should().ContainSingle().Which.Should().Match<ChatSearchDto>(search => search.Found == 2 && search.InComments == 1 && search.InFiles == 0);

        await using var read = Postgres.CreateContext();
        var saved = await read.ChatQuestions.SingleAsync();
        SavedLists.Read<ChatSourceDto>(saved.Sources).Should().Equal(answer.Sources, "a saved question gives back where its sources were found");
        SavedLists.Read<ChatSearchDto>(saved.Searches).Should().Equal(answer.Searches);
    }

    // SPEC section 26.4: a file's chunk goes to the model as a comment does, its names behind aliases, with the file's name.
    [Fact]
    public async Task Handle_ATaskFoundByAFile_SendsTheChunkWithItsNamesAsAliases_AndItsSourceSaysWhichFile()
    {
        var (project, owner) = await AProject();
        await CreateUserNamed("Dan Ionescu", "dan@example.com");
        var plan = new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(1).WithTitle("Planul de recuperare").Build();
        await AddTasks(project, plan);
        const string Chunk = "Copiile sunt la Frankfurt; le verifică Dan Ionescu în fiecare trimestru.";
        _embeddings.Give("Planul de recuperare", [0f, 1f]);
        _embeddings.Give("copii", _east);
        await Embed();
        await using (var db = Postgres.CreateContext())
        {
            var file = new Attachment(plan.Id, "plan-copii.pdf", "application/pdf", 1000, "2026/12/plan.pdf", owner.Id);
            db.Attachments.Add(file);
            await db.SaveChangesAsync();
            db.TaskEmbeddings.Add(TaskEmbedding.OfFile(plan.Id, file.Id, 0, Chunk, _east, FakeEmbeddingModel.DefaultName, Now));
            db.AttachmentTexts.Add(new AttachmentText(file.Id, AttachmentTextState.Read, 1, false, Now));
            await db.SaveChangesAsync();
        }

        _chat.AskFor((SearchTasksTool.Name, """{"query":"copii"}""")).Answer("Sunt la Frankfurt, după SUP-1; le verifică Om-1.");

        var answer = await Answer("Unde sunt copiile?");

        var result = _chat.Calls[1].Messages[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results.Single().Content;
        result.Should().Contain("\"found_in\":\"file\"").And.Contain("\"name\":\"plan-copii.pdf\"").And.Contain("le verifică Om-1 în fiecare trimestru");
        Sent(_chat.Calls[1]).Should().NotContainEquivalentOf("Ionescu");
        answer.Text.Should().Be("Sunt la Frankfurt, după SUP-1; le verifică Dan Ionescu.");
        answer.Sources.Should().ContainSingle().Which.FoundIn.Should().Be(new FoundInDto(EmbeddingSource.File, null, null, "plan-copii.pdf"));
        answer.Searches.Should().ContainSingle().Which.Should().Match<ChatSearchDto>(search => search.Found == 1 && search.InComments == 0 && search.InFiles == 1);
    }

    [Fact]
    public async Task Handle_WhenANameIsNotFound_OffersTheModelAliases_AndThePersonNames()
    {
        await AProject();
        await CreateUserNamed("Dan Ionescu", "dan@example.com");
        await CreateUserNamed("Maria Ionescu", "maria@example.com");
        _chat.AskFor((ReportTool.Name, """{"report":"completed","person":"Ionescu"}"""))
            .Answer("Sunt doi oameni cu numele ăsta: Om-1 și Om-2.");

        var answer = await Answer("Ce a terminat Ionescu?");

        _chat.Calls[0].Messages.Should().Equal(
            [new ChatMessage.FromPerson("Ce a terminat Ionescu?")],
            "a last name alone isn't a whole name, so it passes as written");
        var result = _chat.Calls[1].Messages[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results.Should().ContainSingle().Subject;
        result.Content.Should().Contain("person_not_found").And.Contain("\"people\":[\"Om-1\",\"Om-2\"]");
        result.Content.Should().NotContain("Dan").And.NotContain("Maria");
        answer.Text.Should().Be("Sunt doi oameni cu numele ăsta: Dan Ionescu și Maria Ionescu.");
        answer.Figures.Should().BeEmpty("nothing ran");
    }

    [Fact]
    public async Task Handle_HidesTheNameOfAUserWhoIsNoLongerActive_AndLeavesAnAliasTheModelMadeUpAsItWroteIt()
    {
        await AProject();
        var dan = await CreateUserNamed("Dan Ionescu", "dan@example.com");
        await using (var db = Postgres.CreateContext())
        {
            (await db.Users.SingleAsync(user => user.Id == dan.Id)).Deactivate();
            await db.SaveChangesAsync();
        }

        _chat.Answer("Despre Om-1 nu am nimic, nici despre Om-7.");

        var answer = await Answer("Ce a făcut Dan Ionescu?");

        _chat.Calls.Should().ContainSingle().Which.Messages.Should().Equal(new ChatMessage.FromPerson("Ce a făcut Om-1?"));
        answer.Text.Should().Be("Despre Dan Ionescu nu am nimic, nici despre Om-7.");
    }

    [Fact]
    public async Task Handle_WithWhatAPersonWroteAsAnAlias_SendsItSetApart_SearchesForItAsWritten_AndGivesItBackAsWritten()
    {
        var (project, owner) = await AProject();
        var dan = await CreateUserNamed("Dan Ionescu", "dan@example.com");
        await AddTasks(project, new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(1).WithTitle("Robotul Om-1").AssignedTo(dan).Build());
        _embeddings.Give("Robotul Om-1", _east);
        _embeddings.Give("robotul Om-1", _east);
        await Embed();
        _chat.AskFor((SearchTasksTool.Name, $$"""{"query":"robotul Om{{OtherHyphen}}1"}"""))
            .Answer($"SUP-1, „Robotul Om{OtherHyphen}1”, e la Om-1.");

        var answer = await Answer("Cine are task-ul despre robotul Om-1?");

        _chat.Calls[0].Messages.Should().Equal(new ChatMessage.FromPerson($"Cine are task-ul despre robotul Om{OtherHyphen}1?"));
        var result = _chat.Calls[1].Messages[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results.Should().ContainSingle().Subject;
        result.Content.Should().Contain($"Robotul Om{OtherHyphen}1").And.Contain("[\"Om-1\"]").And.NotContain("Dan Ionescu");
        answer.Searches.Should().ContainSingle().Which.Query.Should().Be("robotul Om-1", "the search ran for what the person wrote");
        answer.Text.Should().Be("SUP-1, „Robotul Om-1”, e la Dan Ionescu.");
        answer.Sources.Select(source => source.Key).Should().Equal("SUP-1");
    }
}
