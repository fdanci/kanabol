using System.Text.Json.Nodes;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Comments;
using Kanabol.Application.Features.Comments.Commands.AddComment;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Search.Commands.SearchTasks;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Features.Tasks.Commands.ArchiveTask;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Search;
using Kanabol.Domain.Tasks;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 20.3: the chat's search tool takes the arguments the model wrote, as JSON, and runs the one search.
/// A project comes by key or name and a person by name, and one that isn't found goes back as not found, with the
/// names that exist, and nothing searched. The period is whole days, on the date of creation or of completion.
/// Archived tasks come only when the request asked, never by an argument. The content has the task's data, not
/// only its title, and no distance. On a real PostgreSQL with pgvector, against the fake embedding model.
/// </summary>
public sealed class SearchTasksToolTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Query = "raportul pe luna asta";

    private static readonly float[] _east = [1f, 0f];
    private static readonly float[] _northEast = [0.8f, 0.6f];
    private static readonly float[] _north = [0f, 1f];

    private readonly FakeEmbeddingModel _model = new();
    private User? _owner;

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.FilesEnabled = true;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        });
        services.AddSingleton<IEmbeddingModel>(_model);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _model.Give(Query, _east);
    }

    private async Task<Result<SearchToolRun>> Call(string arguments, bool includeArchived = false)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<SearchTasksTool>().RunAsync(arguments, includeArchived, CancellationToken.None);
    }

    private async Task<SearchToolRun> Run(string arguments, bool includeArchived = false)
    {
        var result = await Call(arguments, includeArchived);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private static string Asking(string more = "") => $$"""{"query":"{{Query}}"{{(more.Length == 0 ? "" : "," + more)}}}""";

    private static JsonNode Content(SearchToolRun run) => JsonNode.Parse(run.Content)!;

    private static IEnumerable<string> Titles(SearchToolRun run) => run.Tasks.Select(task => task.Title);

    private async Task Embed()
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
    }

    /// <summary>Every project has the same owner, who stays signed in, so a test can make tasks in any of them.</summary>
    private async Task<Project> AProject(string key, string name, params User[] members)
    {
        _owner ??= await CreateUser("owner@example.com");
        var project = await CreateProject(builder => members.Aggregate(builder.WithKey(key).WithName(name).OwnedBy(_owner), (built, member) => built.WithMember(member)));
        SignIn(_owner);
        return project;
    }

    private async Task<TaskItemDto> ATask(Project project, string title, float[] vector, string? description = null, IReadOnlyList<Guid>? assigneeIds = null)
    {
        _model.Give(description is null ? title : $"{title}\n\n{description}", vector);
        _model.Give(title, vector);
        var result = await Create(NewTask(project, title, description: description, assigneeIds: assigneeIds));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task Dated(TaskItemDto task, DateTimeOffset? created = null, DateTimeOffset? completed = null)
    {
        await using var db = Postgres.CreateContext();
        var stored = await db.TaskItems.IgnoreQueryFilters().SingleAsync(row => row.Id == task.Id);
        if (created is { } when)
        {
            stored.CreatedAt = when;
        }

        if (completed is not null)
        {
            db.Entry(stored).Property(row => row.CompletedAt).CurrentValue = completed;
        }

        await db.SaveChangesAsync();
    }

    private async Task<int> SearchesRecorded()
    {
        await using var db = Postgres.CreateContext();
        return await db.EmbeddingCalls.CountAsync(call => call.Purpose == Domain.Search.EmbeddingPurpose.Search);
    }

    [Fact]
    public void Definition_DescribesTheToolToTheModel_WithQueryAsTheOnlyRequiredArgument()
    {
        var schema = JsonNode.Parse(SearchTasksTool.Definition.ParametersSchema)!;

        SearchTasksTool.Definition.Name.Should().Be("search_tasks");
        SearchTasksTool.Definition.Description.Should().NotBeNullOrWhiteSpace();
        schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("query");
        schema["properties"]!.AsObject().Select(property => property.Key)
            .Should().Equal("query", "project", "person", "from", "to", "date", "limit");
        schema["properties"]!.AsObject().Should().NotContainKey("include_archived", "archived tasks are the person's choice, not the model's");
    }

    [Fact]
    public async Task Run_GivesTheModelTheTasksData_NearestFirst_WithoutTheDistance()
    {
        var ioana = await CreateUserNamed("Ioana Rus", "ioana@example.com");
        var project = await AProject("SUP", "Suport", ioana);
        await ATask(project, "Situația facturilor", _northEast);
        var monthly = await ATask(project, "Raport lunar pentru client", _east, "Cifrele pe noiembrie, pentru ședința de luni.", [ioana.Id]);
        await Embed();

        var run = await Run(Asking());

        run.Failed.Should().BeFalse();
        Titles(run).Should().Equal("Raport lunar pentru client", "Situația facturilor");
        run.Tokens.Should().BePositive();
        var first = Content(run)["tasks"]![0]!;
        first["key"]!.GetValue<string>().Should().Be(monthly.Key);
        first["title"]!.GetValue<string>().Should().Be("Raport lunar pentru client");
        first["description"]!.GetValue<string>().Should().Be("Cifrele pe noiembrie, pentru ședința de luni.");
        first["project"]!.GetValue<string>().Should().Be("Suport (SUP)");
        first["column"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        first["assignees"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("Ioana Rus");
        first["created"]!.GetValue<string>().Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}$");
        first["completed"].Should().BeNull();
        first["archived"]!.GetValue<bool>().Should().BeFalse();
        first.AsObject().Should().NotContainKey("distance").And.NotContainKey("id");
        run.Content.Should().Contain("ședința", "Romanian goes as it is, not as \\u escapes");
    }

    [Theory]
    [InlineData("SUP")]
    [InlineData("sup")]
    [InlineData("Suport clienți")]
    [InlineData("suport clienti")]
    [InlineData("Suport")]
    public async Task Run_WithAProject_ByKeyOrName_SearchesOnlyInIt(string asked)
    {
        var support = await AProject("SUP", "Suport clienți");
        var shop = await AProject("MAG", "Magazin");
        await ATask(support, "Raport de suport", _northEast);
        await ATask(shop, "Raport de magazin", _east);
        await Embed();

        var run = await Run(Asking($"\"project\":\"{asked}\""));

        Titles(run).Should().Equal("Raport de suport");
        run.Filters!.Project.Should().Be("Suport clienți (SUP)");
        Content(run)["searched"]!["project"]!.GetValue<string>().Should().Be("Suport clienți (SUP)");
    }

    [Fact]
    public async Task Run_WithAProjectThatDoesntExist_SaysSo_WithTheOnesThatDo_AndSearchesNothing()
    {
        var support = await AProject("SUP", "Suport clienți");
        await AProject("MAG", "Magazin");
        await ATask(support, "Raport de suport", _east);
        await Embed();

        var run = await Run(Asking("\"project\":\"Contabilitate\""));

        run.Failed.Should().BeFalse("the call was right; the model only named a project that isn't there");
        run.Tasks.Should().BeEmpty();
        run.Filters.Should().BeNull();
        var content = Content(run);
        content["error"]!.GetValue<string>().Should().Be("project_not_found");
        content["asked"]!.GetValue<string>().Should().Be("Contabilitate");
        content["projects"]!.AsArray().Select(one => one!["name"]!.GetValue<string>()).Should().Equal("Magazin", "Suport clienți");
        (await SearchesRecorded()).Should().Be(0, "a search without the filter asked for would answer another question");
    }

    [Fact]
    public async Task Run_WithAPerson_ByFirstNameOrWholeName_WithoutDiacritics_TakesOnlyTheirTasks()
    {
        var stefan = await CreateUserNamed("Ștefan Popa", "stefan@example.com");
        var ioana = await CreateUserNamed("Ioana Rus", "ioana@example.com");
        var project = await AProject("SUP", "Suport", stefan, ioana);
        await ATask(project, "Raportul lui Ștefan", _northEast, assigneeIds: [stefan.Id]);
        await ATask(project, "Raportul Ioanei", _east, assigneeIds: [ioana.Id]);
        await Embed();

        var byFirstName = await Run(Asking("\"person\":\"stefan\""));
        var byWholeName = await Run(Asking("\"person\":\"Ioana Rus\""));

        Titles(byFirstName).Should().Equal("Raportul lui Ștefan");
        byFirstName.Filters!.Person.Should().Be("Ștefan Popa");
        Titles(byWholeName).Should().Equal("Raportul Ioanei");
    }

    [Fact]
    public async Task Run_WithANameTwoPeopleShare_OrNobodyHas_SaysSo_WithTheNames_AndSearchesNothing()
    {
        await AProject("SUP", "Suport");
        await CreateUserNamed("Ioana Rus", "ioana.rus@example.com");
        await CreateUserNamed("Ioana Pop", "ioana.pop@example.com");

        var shared = await Run(Asking("\"person\":\"Ioana\""));
        var nobody = await Run(Asking("\"person\":\"Zoltan\""));

        Content(shared)["error"]!.GetValue<string>().Should().Be("person_not_found");
        Content(shared)["people"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("Ioana Pop", "Ioana Rus");
        Content(nobody)["error"]!.GetValue<string>().Should().Be("person_not_found");
        Content(nobody)["people"]!.AsArray().Should().NotBeEmpty("with no close name, it gets the first ones there are");
        shared.Tasks.Should().BeEmpty();
        (await SearchesRecorded()).Should().Be(0);
    }

    [Fact]
    public async Task Run_WithAPeriod_TakesWholeDays_OnTheDateOfCreationUnlessToldOtherwise()
    {
        var project = await AProject("SUP", "Suport");
        var made = new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        await Dated(await ATask(project, "Creat pe 10, terminat pe 20", _east), created: made, completed: made.AddDays(10));
        await Dated(await ATask(project, "Creat pe 20, neterminat", _northEast), created: made.AddDays(10));
        await Dated(await ATask(project, "Creat pe 1, terminat pe 10", _north), created: made.AddDays(-9), completed: made);
        await Embed();

        var created = await Run(Asking("\"from\":\"2026-11-10\",\"to\":\"2026-11-10\""));
        var completed = await Run(Asking("\"from\":\"2026-11-10\",\"to\":\"2026-11-10\",\"date\":\"completed\""));
        var lateNovember = await Run(Asking("\"from\":\"2026-11-15\",\"date\":\"completed\""));

        Titles(created).Should().Equal("Creat pe 10, terminat pe 20");
        Titles(completed).Should().Equal("Creat pe 1, terminat pe 10");
        Titles(lateNovember).Should().Equal(["Creat pe 10, terminat pe 20"], "a task that isn't finished is outside a period of completion");
        created.Filters.Should().BeEquivalentTo(new { From = new DateOnly(2026, 11, 10), To = new DateOnly(2026, 11, 10), Date = SearchDate.Created });
        Content(completed)["searched"]!["date"]!.GetValue<string>().Should().Be("completed");
        Content(completed)["tasks"]![0]!["completed"]!.GetValue<string>().Should().Be("2026-11-10");
    }

    [Fact]
    public async Task Run_BringsArchivedTasksOnlyWhenTheRequestAsked_WhateverTheArgumentsSay()
    {
        var project = await AProject("SUP", "Suport");
        HoldsInToken(Domain.Authorization.Permissions.TasksArchive);
        var archived = await ATask(project, "Raport arhivat", _east);
        await ATask(project, "Raport curent", _northEast);
        await Embed();
        (await Handle<ArchiveTaskCommand, Unit>(new ArchiveTaskCommand(archived.Id))).IsSuccess.Should().BeTrue();

        var byArgument = await Run(Asking("\"include_archived\":true,\"includeArchived\":true"));
        var byRequest = await Run(Asking(), includeArchived: true);

        Titles(byArgument).Should().Equal("Raport curent");
        byArgument.Filters!.IncludeArchived.Should().BeFalse();
        Titles(byRequest).Should().Equal("Raport arhivat", "Raport curent");
        Content(byRequest)["tasks"]![0]!["archived"]!.GetValue<bool>().Should().BeTrue();
        Content(byRequest)["searched"]!["archived_included"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task Run_GivesFiveTasksUnlessAsked_AndNeverMoreThanTen()
    {
        var project = await AProject("SUP", "Suport");
        for (var i = 1; i <= 12; i++)
        {
            await ATask(project, $"Raport {i:00}", _east);
        }

        await Embed();

        (await Run(Asking())).Tasks.Should().HaveCount(SearchTasksTool.DefaultLimit);
        (await Run(Asking("\"limit\":2"))).Tasks.Should().HaveCount(2);
        (await Run(Asking("\"limit\":50"))).Tasks.Should().HaveCount(SearchTasksTool.MaxLimit);
    }

    [Fact]
    public async Task Run_ATaskFoundByAFile_GivesTheModelTheChunk_CutAsADescription_WithTheFilesName()
    {
        var project = await AProject("INF", "Infrastructură");
        var plan = await ATask(project, "Planul de recuperare", _north);
        await Embed();
        var chunk = "Copiile de siguranță sunt la Frankfurt. " + new string('b', 1200);
        await using (var db = Postgres.CreateContext())
        {
            var file = new Attachment(plan.Id, "plan-copii.docx", "application/octet-stream", 1000, "2026/12/plan.docx", _owner!.Id);
            db.Attachments.Add(file);
            await db.SaveChangesAsync();
            db.TaskEmbeddings.Add(TaskEmbedding.OfFile(plan.Id, file.Id, 0, chunk, _east, FakeEmbeddingModel.DefaultName, Now));
            db.AttachmentTexts.Add(new AttachmentText(file.Id, AttachmentTextState.Read, 1, false, Now));
            await db.SaveChangesAsync();
        }

        var run = await Run(Asking());

        var found = Content(run)["tasks"]![0]!;
        found["found_in"]!.GetValue<string>().Should().Be("file");
        found["file"]!["name"]!.GetValue<string>().Should().Be("plan-copii.docx");
        found["file"]!["text"]!.GetValue<string>().Should().StartWith("Copiile de siguranță sunt la Frankfurt.")
            .And.HaveLength(SearchTasksTool.MaxDescriptionLength + 1).And.EndWith("…");
        found.AsObject().Should().NotContainKey("comment");
        run.Tasks.Should().ContainSingle().Which.FoundIn!.Should().BeEquivalentTo(new { Kind = EmbeddingSource.File, FileName = "plan-copii.docx" });
    }

    [Fact]
    public async Task Run_ATaskFoundByAComment_GivesTheModelTheComment_CutAsADescription_WithItsAuthorAndDay()
    {
        var project = await AProject("SUP", "Suport");
        var printer = await ATask(project, "Imprimanta de la etajul 2", _north);
        var monthly = await ATask(project, "Raport lunar pentru client", _northEast);
        var body = "Raportul se scoate de aici. " + new string('a', 1200);
        _model.Give(body, _east);
        (await Handle<AddCommentCommand, CommentDto>(new AddCommentCommand(printer.Id, body))).IsSuccess.Should().BeTrue();
        await Embed();

        var run = await Run(Asking());

        Titles(run).Should().Equal("Imprimanta de la etajul 2", "Raport lunar pentru client");
        var first = Content(run)["tasks"]![0]!;
        first["found_in"]!.GetValue<string>().Should().Be("comment");
        first["comment"]!["author"]!.GetValue<string>().Should().Be(_owner!.DisplayName, "the loop hides it behind an alias, as every name");
        first["comment"]!["date"]!.GetValue<string>().Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}$");
        first["comment"]!["text"]!.GetValue<string>().Should().StartWith("Raportul se scoate de aici.")
            .And.HaveLength(SearchTasksTool.MaxDescriptionLength + 1).And.EndWith("…");
        first.AsObject().Should().NotContainKey("file");
        Content(run)["tasks"]![1]!.AsObject().Should().NotContainKeys(["found_in", "comment", "file"], "a task found by its own text costs nothing more");
        run.Tasks[0].FoundIn!.Kind.Should().Be(EmbeddingSource.Comment);
        run.Tasks[1].FoundIn.Should().BeNull();
        run.Tasks[1].Id.Should().Be(monthly.Id);
    }

    [Fact]
    public async Task Run_CutsALongDescription_SoOneResultDoesntCostAsTen()
    {
        var project = await AProject("SUP", "Suport");
        await ATask(project, "Raport cu descriere lungă", _east, new string('a', 1200));
        await Embed();

        var run = await Run(Asking());

        var description = Content(run)["tasks"]![0]!["description"]!.GetValue<string>();
        description.Should().HaveLength(SearchTasksTool.MaxDescriptionLength + 1).And.EndWith("…");
    }

    [Fact]
    public async Task Run_WhenNothingIsFound_GivesNoTasks_AndWhatItSearched()
    {
        await AProject("SUP", "Suport");

        var run = await Run(Asking());

        run.Failed.Should().BeFalse();
        Content(run)["tasks"]!.AsArray().Should().BeEmpty();
        Content(run)["searched"]!["query"]!.GetValue<string>().Should().Be(Query);
    }

    [Theory]
    [InlineData("nu e json", "JSON")]
    [InlineData("""{"project":"SUP"}""", "query")]
    [InlineData("""{"query":"   "}""", "query")]
    [InlineData("""{"query":"raport","from":"10 noiembrie"}""", "AAAA-LL-ZZ")]
    [InlineData("""{"query":"raport","from":"2026-11-10","to":"2026-11-01"}""", "to e înaintea lui from")]
    [InlineData("""{"query":"raport","date":"updated"}""", "created sau completed")]
    public async Task Run_WithArgumentsItCantRead_TellsTheModelWhatIsWrong_AndSearchesNothing(string arguments, string problem)
    {
        await AProject("SUP", "Suport");

        var run = await Run(arguments);

        run.Failed.Should().BeTrue();
        Content(run)["error"]!.GetValue<string>().Should().Be("invalid_arguments");
        Content(run)["message"]!.GetValue<string>().Should().Contain(problem);
        (await SearchesRecorded()).Should().Be(0);
    }

    [Fact]
    public async Task Run_WhenTheEmbeddingModelDoesntAnswer_Fails_SoTheWholeAnswerStops()
    {
        await AProject("SUP", "Suport");
        _model.Fail();

        var result = await Call(Asking());

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(SearchErrors.ModelFailed);
    }

    [Fact]
    public async Task TheSearchEndpointsCommand_TakesTheSamePeriodOfCompletion()
    {
        var project = await AProject("SUP", "Suport");
        var made = new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        await Dated(await ATask(project, "Terminat pe 20", _east), created: made, completed: made.AddDays(10));
        await Dated(await ATask(project, "Neterminat", _northEast), created: made.AddDays(10));
        await Embed();

        var found = await Handle<SearchTasksCommand, FoundTasksDto>(
            new SearchTasksCommand(Query, From: made.AddDays(5), To: made.AddDays(15), Date: SearchDate.Completed));

        found.IsSuccess.Should().BeTrue();
        found.Value.Tasks.Select(task => task.Title).Should().Equal("Terminat pe 20");
    }
}
