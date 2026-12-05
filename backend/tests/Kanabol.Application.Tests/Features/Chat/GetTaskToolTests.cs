using System.Text.Json.Nodes;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Features.Tasks.Queries.GetTaskByKey;
using Kanabol.Application.Tests.Features.Reports;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Tasks;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 21.5: the chat's tool for one task by its key, for a question that names one. The model gets the
/// task's own data, with names, days and durations in words, and nothing else: no comment, no history, no id. A key
/// no task has goes back as not found. An archived task, or one in an archived project, comes only when the request
/// asked for the archived ones; otherwise the model is told it is archived, and nothing of it. chat.use is enough,
/// without being in the project.
/// </summary>
public sealed class GetTaskToolTests(PostgresFixture postgres) : ReportsHandlerTest(postgres)
{
    private const string Description = "Clienta nu primește factura pe e-mail din 3 octombrie.";

    private User _ana = null!;
    private User _dan = null!;
    private Project _support = null!;

    private async Task<TaskToolRun> Run(string key, bool includeArchived = false)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<GetTaskTool>().RunAsync($$"""{"key":"{{key}}"}""", includeArchived, CancellationToken.None);
    }

    private static JsonNode Content(TaskToolRun run) => JsonNode.Parse(run.Content)!;

    /// <summary>
    /// SUP-1, in Suport: Dan's and Ana's, High, due on 30 October, estimated at 2 hours, created on 1 October, in
    /// În lucru from 09:00 to 13:00 on Monday 5 October, 4 hours of the schedule, then done.
    /// </summary>
    private async Task<TaskItem> ATask(string? description = Description)
    {
        _ana = await CreatePerson("Ana Pop", "ana.pop@example.com");
        _dan = await CreatePerson("Dan Ionescu", "dan@example.com");
        _support = await CreateProject(builder => builder.WithKey("SUP").WithName("Suport").OwnedBy(_ana).WithMember(_dan));
        var task = new TaskItemBuilder().InProject(_support).CreatedBy(_ana).WithNumber(1)
            .WithTitle("Factura nu ajunge la client").WithDescription(description)
            .WithPriority(TaskPriority.High).AssignedTo(_dan, _ana).DueAt(October(30)).Build();
        task.CreatedAt = October(1, 9);
        task.SetEstimate(120, _ana.Id, task.CreatedAt);
        task.MoveTo(ColumnAt(_support, 1), 0, _ana.Id, October(5, 9), hours: Hours);
        task.MoveTo(DoneColumn(_support), 0, _ana.Id, October(5, 13), hours: Hours);
        await AddTasks(_support, task);
        return task;
    }

    private async Task ArchiveTheTask(TaskItem task)
    {
        await using var db = Postgres.CreateContext();
        await db.TaskItems.Where(stored => stored.Id == task.Id).ExecuteUpdateAsync(set => set.SetProperty(stored => stored.ArchivedAt, Now));
    }

    [Fact]
    public void Definition_DescribesTheToolToTheModel_WithTheKeyAsItsOnlyArgument()
    {
        var schema = JsonNode.Parse(GetTaskTool.Definition.ParametersSchema)!;

        GetTaskTool.Definition.Name.Should().Be("get_task");
        GetTaskTool.Definition.Description.Should().ContainAll("SUP-12", "Fără comentarii");
        schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("key");
        schema["properties"]!.AsObject().Select(property => property.Key).Should().Equal(["key"], "archived tasks are the person's choice, not the model's");
    }

    [Fact]
    public async Task Run_GivesTheModelTheTasksOwnData_WithNames_Days_AndDurationsInWords_AndNothingElse()
    {
        var task = await ATask();

        var run = await Run("SUP-1");

        run.Failed.Should().BeFalse();
        var given = Content(run)["task"]!;
        given.AsObject().Select(property => property.Key).Should().Equal(
            ["key", "title", "description", "project", "column", "priority", "assignees", "due", "estimated", "worked", "created", "completed"],
            "the task's own data, without comments, history, attachments, the pause reason or an id");
        given["key"]!.GetValue<string>().Should().Be("SUP-1");
        given["title"]!.GetValue<string>().Should().Be("Factura nu ajunge la client");
        given["description"]!.GetValue<string>().Should().Be(Description);
        given["project"]!.GetValue<string>().Should().Be("Suport (SUP)");
        given["column"]!.GetValue<string>().Should().Be("Gata");
        given["priority"]!.GetValue<string>().Should().Be("High");
        given["assignees"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("Ana Pop", "Dan Ionescu");
        given["due"]!.GetValue<string>().Should().Be("2026-10-30");
        given["estimated"]!.GetValue<string>().Should().Be("2 h");
        given["worked"]!.GetValue<string>().Should().Be("4 h");
        given["created"]!.GetValue<string>().Should().Be("2026-10-01");
        given["completed"]!.GetValue<string>().Should().Be("2026-10-05");
        run.Content.Should().NotContain("null").And.Contain("primește", "Romanian goes as it is, not as \\u escapes");
        run.Task.Should().Be(new ToolTask(task.Id, "SUP-1", "Factura nu ajunge la client", _support.Id, "SUP", "Suport", false));
    }

    [Theory]
    [InlineData("sup-1")]
    [InlineData(" SUP-1 ")]
    public async Task Run_TakesTheKeyInAnyCase_AsTheTasksPageDoes(string key)
    {
        await ATask();

        (await Run(key)).Task!.Key.Should().Be("SUP-1");
    }

    [Theory]
    [InlineData("SUP-99")]
    [InlineData("ALT-1")]
    [InlineData("factura")]
    public async Task Run_WithAKeyNoTaskHas_SaysSo_AndGivesNoTask(string key)
    {
        await ATask();

        var run = await Run(key);

        run.Failed.Should().BeFalse("the call was right; the model only named a task that isn't there");
        run.Task.Should().BeNull();
        Content(run)["error"]!.GetValue<string>().Should().Be("task_not_found");
        Content(run)["asked"]!.GetValue<string>().Should().Be(key);
    }

    [Theory]
    [InlineData("nu e json")]
    [InlineData("{}")]
    [InlineData("""{"key":"  "}""")]
    [InlineData("""{"key":12}""")]
    public async Task Run_WithoutAKeyItCanRead_TellsTheModelWhatIsMissing(string arguments)
    {
        await using var scope = NewScope();

        var run = await scope.ServiceProvider.GetRequiredService<GetTaskTool>().RunAsync(arguments, includeArchived: false, CancellationToken.None);

        run.Failed.Should().BeTrue();
        run.Task.Should().BeNull();
        Content(run)["error"]!.GetValue<string>().Should().Be("invalid_arguments");
        Content(run)["message"]!.GetValue<string>().Should().Contain("key");
    }

    [Fact]
    public async Task Run_WithAnArchivedTask_GivesItOnlyWhenTheRequestAskedForTheArchivedOnes()
    {
        var task = await ATask();
        await ArchiveTheTask(task);

        var without = await Run("SUP-1");
        var with = await Run("SUP-1", includeArchived: true);

        without.Task.Should().BeNull();
        Content(without)["error"]!.GetValue<string>().Should().Be("task_archived");
        without.Content.Should().NotContain("Factura", "nothing of an archived task goes to the model unasked").And.NotContain("factura");
        Content(with)["task"]!["archived"]!.GetValue<bool>().Should().BeTrue();
        Content(with)["task"]!["title"]!.GetValue<string>().Should().Be("Factura nu ajunge la client");
        with.Task!.Archived.Should().BeTrue();
    }

    [Fact]
    public async Task Run_WithATaskOfAnArchivedProject_GivesItOnlyWhenTheRequestAskedForTheArchivedOnes()
    {
        await ATask();
        await Archive(_support, _ana);

        var without = await Run("SUP-1");
        var with = await Run("SUP-1", includeArchived: true);

        Content(without)["error"]!.GetValue<string>().Should().Be("task_archived");
        without.Task.Should().BeNull();
        Content(with)["task"]!["project_archived"]!.GetValue<bool>().Should().BeTrue();
        Content(with)["task"]!.AsObject().Should().NotContainKey("archived", "the task itself isn't archived");
        with.Task!.Archived.Should().BeTrue("a source is archived when the task or its project is");
    }

    [Fact]
    public async Task Run_CutsAVeryLongDescription_AndSaysItDid()
    {
        await ATask(new string('a', GetTaskTool.MaxDescriptionLength + 500));

        var given = Content(await Run("SUP-1"))["task"]!;

        given["description"]!.GetValue<string>().Should().HaveLength(GetTaskTool.MaxDescriptionLength + 1).And.EndWith("…");
        given["description_cut"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task Run_WithoutADescription_ADeadlineOrWork_LeavesThemOut()
    {
        var ana = await CreatePerson("Ana Pop", "ana.pop@example.com");
        var project = await CreateProject(builder => builder.WithKey("SUP").WithName("Suport").OwnedBy(ana));
        await AddTasks(project, new TaskItemBuilder().InProject(project).CreatedBy(ana).WithNumber(1).WithTitle("Doar titlu").Build());

        var given = Content(await Run("SUP-1"))["task"]!;

        given.AsObject().Select(property => property.Key).Should().Equal("key", "title", "project", "column", "priority", "assignees", "created");
        given["assignees"]!.AsArray().Should().BeEmpty("an empty list says the task is nobody's");
    }

    // SPEC section 21.3: chat.use is enough, without being in the project, which the task's own endpoint asks for.
    [Fact]
    public async Task Run_ForSomeoneWithOnlyChatUse_WhoIsntInTheProject_GivesTheTask_WhichTheTasksEndpointRefusesThem()
    {
        await ATask();
        SignIn(await CreatePerson("Carla Chat", "carla@example.com"));
        HoldsInToken(Permissions.ChatUse);

        var fromThePage = await Ask<GetTaskByKeyQuery, TaskItemDto>(new GetTaskByKeyQuery("SUP-1", IncludeArchived: false));
        var run = await Run("SUP-1");

        fromThePage.IsFailure.Should().BeTrue("the task's page stays for the project's members");
        run.Task!.Key.Should().Be("SUP-1");
        Content(run)["task"]!["description"]!.GetValue<string>().Should().Be(Description);
    }
}
