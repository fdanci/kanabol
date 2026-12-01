using System.Text.Json.Nodes;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Tests.Features.Reports;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Tasks;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 21.4: the chat's count of the tasks as they are now, which no report gives. Open tasks are those not
/// finished, done ones are in Gata; archived tasks and archived projects aren't counted. By project and by column,
/// the open ones by priority, with a project and a person by name. On the work of ReportsHandlerTest as it stands
/// after it: KAN has KAN-5 open in Backlog and five done (KAN-3 and KAN-4 are archived), WEB has WEB-3 open and two
/// done, and OLD is archived.
/// </summary>
public sealed class CountTasksToolTests(PostgresFixture postgres) : ReportsHandlerTest(postgres)
{
    private async Task<CountToolRun> Run(string arguments = "{}")
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<CountTasksTool>().RunAsync(arguments, CancellationToken.None);
    }

    private static JsonNode Content(CountToolRun run) => JsonNode.Parse(run.Content)!;

    /// <summary>"Kanabol (KAN) 1/5 [Backlog:1 Gata:5]": the project, its open and done tasks, and its columns in order.</summary>
    private static string Projects(JsonNode content) =>
        string.Join(", ", content["by_project"]!.AsArray().Select(row =>
            $"{row!["project"]!.GetValue<string>()} {row["open"]!.GetValue<int>()}/{row["done"]!.GetValue<int>()} [{Map(row["columns"]!)}]"));

    private static string Map(JsonNode map) => string.Join(' ', map.AsObject().Select(pair => $"{pair.Key}:{pair.Value!.GetValue<int>()}"));

    [Fact]
    public void Definition_DescribesTheToolToTheModel_WithNoRequiredArgumentAndNoPeriod()
    {
        var schema = JsonNode.Parse(CountTasksTool.Definition.ParametersSchema)!;

        CountTasksTool.Definition.Name.Should().Be("count_tasks");
        CountTasksTool.Definition.Description.Should().ContainAll("acum", "deschise", "arhivate", "get_report");
        schema["properties"]!.AsObject().Select(property => property.Key).Should().Equal("project", "person");
        schema.AsObject().Should().NotContainKey("required");
    }

    [Fact]
    public async Task Run_CountsTheTasksOfNow_OpenAndDone_ByProjectAndColumn_WithoutTheArchivedOnes()
    {
        await FinishedWork();

        var run = await Run();

        run.Failed.Should().BeFalse();
        var content = Content(run);
        content["open"]!.GetValue<int>().Should().Be(2);
        content["done"]!.GetValue<int>().Should().Be(7);
        Projects(content).Should().Be("Kanabol (KAN) 1/5 [Backlog:1 Gata:5], Site (WEB) 1/2 [Backlog:1 Gata:2]");
        Map(content["open_by_priority"]!).Should().Be("Medium:2");
        run.Content.Should().NotContain("Vechi", "an archived project has nothing in progress");
        run.Content.Should().NotContain("id\"", "the model gets names, never ids").And.NotContain("null");
        content.AsObject().Should().NotContainKey("project").And.NotContainKey("person").And.NotContainKey("projects_not_listed");
        run.Filters.Should().Be(new CountFilters(null, null));
    }

    [Fact]
    public async Task Run_PutsEachTaskInTheColumnItIsInNow_AndTheOpenOnesByPriority_FromTheHighest()
    {
        var team = await FinishedWork();
        TaskItemBuilder In() => new TaskItemBuilder().InProject(team.Web).CreatedBy(team.Ana);
        await AddTasks(
            team.Web,
            In().InColumn(ColumnAt(team.Web, 1)).WithTitle("În lucru, critic").WithPriority(TaskPriority.Critical).Build(),
            In().InColumn(ColumnAt(team.Web, 2)).WithTitle("În pauză, mic").WithPriority(TaskPriority.Low).Build(),
            Through(In().WithTitle("Terminat, critic").WithPriority(TaskPriority.Critical), October(20), team.Ana, (DoneColumn(team.Web), October(21))));

        var content = Content(await Run("""{"project":"WEB"}"""));

        Projects(content).Should().Be("Site (WEB) 3/3 [Backlog:1 În lucru:1 În pauză:1 Gata:3]");
        Map(content["open_by_priority"]!).Should().Be("Critical:1 Medium:1 Low:1", "a finished task isn't open, whatever its priority");
    }

    [Fact]
    public async Task Run_WithAPerson_ByName_CountsOnlyTheTasksGivenToThem()
    {
        await FinishedWork();

        var run = await Run("""{"person":"dan"}""");

        // Dan has KAN-5 open, and KAN-1, 2, 6, 7 and 8 done; nothing in WEB.
        Content(run)["open"]!.GetValue<int>().Should().Be(1);
        Content(run)["done"]!.GetValue<int>().Should().Be(5);
        Projects(Content(run)).Should().Be("Kanabol (KAN) 1/5 [Backlog:1 Gata:5]");
        Content(run)["person"]!.GetValue<string>().Should().Be("Dan Ionescu");
        run.Filters.Should().Be(new CountFilters(null, "Dan Ionescu"));
    }

    [Fact]
    public async Task Run_WithAProject_CountsOnlyItsTasks_AndListsItAlsoWhenItHasNone()
    {
        var team = await FinishedWork();
        await CreateProject(builder => builder.WithKey("GOL").WithName("Gol").OwnedBy(team.Ana));

        var ofWeb = await Run("""{"project":"site"}""");
        var ofTheEmptyOne = await Run("""{"project":"GOL"}""");

        Projects(Content(ofWeb)).Should().Be("Site (WEB) 1/2 [Backlog:1 Gata:2]");
        ofWeb.Filters.Should().Be(new CountFilters("Site (WEB)", null));
        Content(ofTheEmptyOne)["open"]!.GetValue<int>().Should().Be(0);
        Projects(Content(ofTheEmptyOne)).Should().Be("Gol (GOL) 0/0 []", "zero is an answer for the project asked for");
        Content(ofTheEmptyOne).AsObject().Should().NotContainKey("open_by_priority");
    }

    [Fact]
    public async Task Run_WithAnArchivedProject_OrANameThatIsntThere_SaysSo_AndCountsNothing()
    {
        await FinishedWork();

        var archived = await Run("""{"project":"OLD"}""");
        var nobody = await Run("""{"person":"Zoltan"}""");

        archived.Failed.Should().BeFalse();
        archived.Filters.Should().BeNull();
        Content(archived)["error"]!.GetValue<string>().Should().Be("project_not_found");
        Content(archived)["message"]!.GetValue<string>().Should().EndWith("Nu s-a numărat nimic.");
        Content(archived).AsObject().Should().NotContainKey("open");
        Content(nobody)["error"]!.GetValue<string>().Should().Be("person_not_found");
    }

    [Fact]
    public async Task Run_ListsAtMost20Projects_TheOnesWithMostOpenTasks_AndSaysHowManyAreLeftOut()
    {
        var ana = await CreatePerson("Ana Pop", "ana.pop@example.com");
        for (var number = 1; number <= 22; number++)
        {
            // A project key takes only letters.
            var letter = (char)('A' + number - 1);
            var project = await CreateProject(builder => builder.WithKey($"P{letter}").WithName($"Proiect {letter}").OwnedBy(ana));
            // PV, the last one, has two open tasks, so the first row is its.
            await AddTasks(project, [.. Enumerable.Range(0, number == 22 ? 2 : 1).Select(task =>
                new TaskItemBuilder().InProject(project).CreatedBy(ana).WithTitle($"Task {number}.{task}").Build())]);
        }

        var content = Content(await Run());

        content["open"]!.GetValue<int>().Should().Be(23, "the totals are of every project, listed or not");
        content["by_project"]!.AsArray().Should().HaveCount(ReportTool.MaxRows);
        content["by_project"]![0]!["project"]!.GetValue<string>().Should().Be("Proiect V (PV)");
        content["projects_not_listed"]!.GetValue<int>().Should().Be(2);
    }

    // SPEC section 21.3: chat.use is enough for the figures, without a role in any project.
    [Fact]
    public async Task Run_ForSomeoneWithOnlyChatUse_InNoProject_CountsEveryProject()
    {
        await FinishedWork();
        SignIn(await CreatePerson("Carla Chat", "carla@example.com"));
        HoldsInToken(Permissions.ChatUse);

        var content = Content(await Run());

        content["open"]!.GetValue<int>().Should().Be(2);
        content["by_project"]!.AsArray().Should().HaveCount(2);
    }

    [Theory]
    [InlineData("nu e json")]
    [InlineData("{\"project\":")]
    public async Task Run_WithArgumentsThatArentJson_TellsTheModel_AndCountsNothing(string arguments)
    {
        var run = await Run(arguments);

        run.Failed.Should().BeTrue();
        run.Filters.Should().BeNull();
        Content(run)["error"]!.GetValue<string>().Should().Be("invalid_arguments");
    }
}
