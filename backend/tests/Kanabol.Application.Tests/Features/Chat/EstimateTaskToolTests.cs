using System.Text.Json.Nodes;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Features.Tasks.Commands.ArchiveTask;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Search;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 27: the estimate takes a task's key, or the text of one not created yet, and finds the finished
/// tasks like it, with some time worked, by the one search by meaning, the task asked about left out, the 10 nearest
/// at most, archived ones only when the request asked. From their worked time it gives the median and the 25th to
/// 75th percentile, in work hours, the median of their worked time against their estimates, and that times the
/// estimate of the task asked about; under 3 similar tasks, no duration at all. On a real PostgreSQL with pgvector,
/// against the fake embedding model, with the tasks' worked time and estimates written in the table.
/// </summary>
public sealed class EstimateTaskToolTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Described = "Migrarea bazei de date pe serverul nou";

    private const int Hour = 3600;

    private static readonly float[] _east = [1f, 0f];
    private static readonly float[] _north = [0f, 1f];

    private static readonly DateTimeOffset _finished = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeEmbeddingModel _model = new();
    private User? _owner;
    private Project _project = null!;

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        });
        services.AddSingleton<IEmbeddingModel>(_model);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _model.Give(Described, _east);
        _owner = await CreateUser("owner@example.com");
        _project = await CreateProject(builder => builder.WithKey("SUP").WithName("Suport").OwnedBy(_owner));
        SignIn(_owner);
    }

    private async Task<Result<EstimateToolRun>> Call(string arguments, bool includeArchived = false)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<EstimateTaskTool>().RunAsync(arguments, includeArchived, CancellationToken.None);
    }

    private async Task<EstimateToolRun> Run(string arguments, bool includeArchived = false)
    {
        var result = await Call(arguments, includeArchived);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private static string ByKey(TaskItemDto task) => $$"""{"key":"{{task.Key}}"}""";

    private static string ByText(string text = Described) => $$"""{"text":"{{text}}"}""";

    private static JsonNode Content(EstimateToolRun run) => JsonNode.Parse(run.Content)!;

    private static IEnumerable<string> Similar(EstimateToolRun run) =>
        Content(run)["similar"]!.AsArray().Select(task => task!["title"]!.GetValue<string>());

    /// <summary>A task whose text, its title alone, gets the vector given: a step further from east is a step less alike.</summary>
    private async Task<TaskItemDto> ATask(string title, float[] vector)
    {
        _model.Give(title, vector);
        var result = await Create(NewTask(_project, title));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    /// <summary>The nth vector from east toward north, so the tasks come back in the order they were made.</summary>
    private static float[] Away(int step) => [MathF.Cos(step * 0.05f), MathF.Sin(step * 0.05f)];

    /// <summary>A task written as finished, with the hours worked and the hours of its estimate, none for no estimate.</summary>
    private async Task<TaskItemDto> AFinished(string title, double worked, double? estimated = null, int step = 1)
    {
        var task = await ATask(title, Away(step));
        await Write(task, _finished, worked, estimated);
        return task;
    }

    private async Task Write(TaskItemDto task, DateTimeOffset? completed, double worked, double? estimated)
    {
        await using var db = Postgres.CreateContext();
        var stored = await db.TaskItems.IgnoreQueryFilters().SingleAsync(row => row.Id == task.Id);
        db.Entry(stored).Property(row => row.CompletedAt).CurrentValue = completed;
        db.Entry(stored).Property(row => row.WorkedSeconds).CurrentValue = (int)(worked * Hour);
        db.Entry(stored).Property(row => row.EstimatedMinutes).CurrentValue = estimated is { } hours ? (int)(hours * 60) : null;
        await db.SaveChangesAsync();
    }

    private async Task Embed()
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
    }

    private async Task<int> SearchesRecorded()
    {
        await using var db = Postgres.CreateContext();
        return await db.EmbeddingCalls.CountAsync(call => call.Purpose == EmbeddingPurpose.Search);
    }

    [Fact]
    public void Definition_TakesAKeyOrAText_AndNeitherIsRequired()
    {
        var schema = JsonNode.Parse(EstimateTaskTool.Definition.ParametersSchema)!;

        EstimateTaskTool.Definition.Name.Should().Be("estimate_task");
        EstimateTaskTool.Definition.Description.Should().Contain("Sub 3 task-uri asemănătoare nu dă nicio durată")
            .And.Contain("nu ajung ca durata să fie apreciată din ele", "the model judges the duration from the description first (SPEC section 27.3)");
        schema.AsObject().Should().NotContainKey("required", "one of the two is required, which the tool checks itself");
        schema["properties"]!.AsObject().Select(property => property.Key).Should().Equal("key", "text");
    }

    [Fact]
    public async Task Run_ByKey_GivesTheMedianAndTheQuartiles_OfTheSimilarTasksWorkedTime_NearestFirst()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await AFinished("Migrarea serverului de mail", worked: 8, step: 1);
        await AFinished("Mutarea backup-urilor", worked: 2, step: 2);
        await AFinished("Schimbarea furnizorului de hosting", worked: 6, step: 3);
        await AFinished("Actualizarea PostgreSQL", worked: 4, step: 4);
        await Embed();

        var run = await Run(ByKey(asked));

        run.Failed.Should().BeFalse();
        var content = Content(run);
        content["task"]!["key"]!.GetValue<string>().Should().Be(asked.Key);
        content["task"]!["title"]!.GetValue<string>().Should().Be("Migrarea bazei de date");
        content["task"]!["project"]!.GetValue<string>().Should().Be("Suport (SUP)");
        content["similar_found"]!.GetValue<int>().Should().Be(4);
        Similar(run).Should().Equal("Migrarea serverului de mail", "Mutarea backup-urilor", "Schimbarea furnizorului de hosting", "Actualizarea PostgreSQL");
        content["similar"]![0]!["worked"]!.GetValue<string>().Should().Be("8 h");
        content["similar"]![0]!.AsObject().Should().NotContainKey("estimated", "a task without an estimate has none written");
        // 2, 4, 6 and 8 hours: the median is the mean of the two in the middle, and the quartiles lie between ranks.
        content["worked_time"]!["median"]!.GetValue<string>().Should().Be("5 h");
        content["worked_time"]!["p25"]!.GetValue<string>().Should().Be("3 h 30 min");
        content["worked_time"]!["p75"]!.GetValue<string>().Should().Be("6 h 30 min");
        content.AsObject().Should().NotContainKey("history_too_small").And.NotContainKey("from_estimate");
        content["over_estimate_missing"]!.GetValue<string>().Should().StartWith("Niciunul dintre ele n-are estimare");
        content["archived_included"]!.GetValue<bool>().Should().BeFalse();
        run.Content.Should().NotContain("distance").And.NotContain(asked.Id.ToString());
    }

    [Fact]
    public async Task Run_ByKey_GivesTheMedianRatioToTheEstimate_AndTheTasksEstimateTimesIt()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await Write(asked, completed: null, worked: 0, estimated: 4);
        await AFinished("Unu", worked: 3, estimated: 2, step: 1);
        await AFinished("Doi", worked: 4, estimated: 4, step: 2);
        await AFinished("Trei", worked: 6, estimated: 3, step: 3);
        await AFinished("Fără estimare", worked: 20, step: 4);
        await Embed();

        var run = await Run(ByKey(asked));

        // 1.5, 1.0 and 2.0 times their estimates: the median is 1.5, whatever the task without an estimate took.
        var content = Content(run);
        content["over_estimate"]!["times"]!.GetValue<string>().Should().Be("de 1,5 ori estimarea");
        content["over_estimate"]!["tasks"]!.GetValue<int>().Should().Be(3);
        content["from_estimate"]!.GetValue<string>().Should().Be("6 h", "4 hours estimated, times 1.5");
        content["task"]!["estimated"]!.GetValue<string>().Should().Be("4 h");
        content["similar"]![0]!["estimated"]!.GetValue<string>().Should().Be("2 h");
        content.AsObject().Should().NotContainKey("over_estimate_missing");
    }

    [Fact]
    public async Task Run_TakesTheMedianOfTheRatios_NotTheRatioOfTheSums_SoOneBigTaskDoesntHideTheRest()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await AFinished("Unu", worked: 1, estimated: 1, step: 1);
        await AFinished("Doi", worked: 1, estimated: 1, step: 2);
        await AFinished("Mare", worked: 100, estimated: 20, step: 3);
        await Embed();

        var run = await Run(ByKey(asked));

        Content(run)["over_estimate"]!["times"]!.GetValue<string>().Should().Be("de 1,0 ori estimarea", "the sums would give 4.6");
    }

    [Fact]
    public async Task Run_WithFewerThanThreeSimilarTasksWithAnEstimate_GivesTheDuration_ButNoRatio()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await Write(asked, completed: null, worked: 0, estimated: 4);
        await AFinished("Unu", worked: 3, estimated: 2, step: 1);
        await AFinished("Doi", worked: 4, estimated: 4, step: 2);
        await AFinished("Trei", worked: 6, step: 3);
        await Embed();

        var content = Content(await Run(ByKey(asked)));

        content["worked_time"]!["median"]!.GetValue<string>().Should().Be("4 h");
        content.AsObject().Should().NotContainKey("over_estimate").And.NotContainKey("from_estimate");
        content["over_estimate_missing"]!.GetValue<string>().Should().StartWith("Doar 2 dintre ele au estimare");
    }

    [Theory]
    [InlineData(0, "Niciun task terminat")]
    [InlineData(1, "Doar 1 task terminat")]
    [InlineData(2, "Doar 2 task-uri terminate")]
    public async Task Run_WithFewerThanThreeSimilarTasks_SaysTheHistoryIsTooSmall_AndGivesNoDurationAtAll(int count, string message)
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await Write(asked, completed: null, worked: 0, estimated: 4);
        for (var i = 1; i <= count; i++)
        {
            await AFinished($"Terminat {i}", worked: 3, estimated: 2, step: i);
        }

        await Embed();

        var run = await Run(ByKey(asked));

        var content = Content(run);
        content["history_too_small"]!.GetValue<bool>().Should().BeTrue();
        content["message"]!.GetValue<string>().Should().StartWith(message).And.EndWith("istoricul e prea mic pentru o durată.");
        content["similar_found"]!.GetValue<int>().Should().Be(count);
        content.AsObject().Should().NotContainKey("worked_time").And.NotContainKey("over_estimate").And.NotContainKey("from_estimate")
            .And.NotContainKey("over_estimate_missing");
        content["similar"]!.AsArray().Should().HaveCount(count)
            .And.NotContain(task => task!.AsObject().ContainsKey("worked") || task.AsObject().ContainsKey("estimated"));
        run.Figures.Should().BeEquivalentTo(new { Kind = "duration", Task = asked.Key, Text = (string?)null, Similar = count });
    }

    [Fact]
    public async Task Run_TakesOnlyTasksFinishedWithTimeWorked_AndLeavesTheTaskAskedAboutOut()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await Write(asked, _finished, worked: 9, estimated: 6);
        await Write(await ATask("Început, nu terminat", Away(1)), completed: null, worked: 5, estimated: null);
        await Write(await ATask("Terminat fără timp lucrat", Away(2)), _finished, worked: 0, estimated: null);
        await ATask("Nici început", Away(3));
        await AFinished("Unu", worked: 2, step: 4);
        await AFinished("Doi", worked: 3, step: 5);
        await AFinished("Trei", worked: 4, step: 6);
        await Embed();

        var run = await Run(ByKey(asked));

        Similar(run).Should().Equal("Unu", "Doi", "Trei");
        var task = Content(run)["task"]!;
        task["worked"]!.GetValue<string>().Should().Be("9 h", "a finished task has its own worked time beside the others'");
        task["completed"]!.GetValue<string>().Should().Be("2026-11-20");
        run.Tasks.Select(one => one.Title).Should().Equal("Migrarea bazei de date", "Unu", "Doi", "Trei");
    }

    [Fact]
    public async Task Run_TakesTheTenNearest_AtMost()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        for (var i = 1; i <= 12; i++)
        {
            await AFinished($"Terminat {i:00}", worked: i, step: i);
        }

        await Embed();

        var run = await Run(ByKey(asked));

        Content(run)["similar_found"]!.GetValue<int>().Should().Be(EstimateTaskTool.MaxSimilar);
        Similar(run).Should().HaveCount(10).And.NotContain("Terminat 11").And.NotContain("Terminat 12");
    }

    [Fact]
    public async Task Run_ForATaskNotCreatedYet_SearchesByTheText_AndGivesNoTaskOfItsOwn()
    {
        await AFinished("Unu", worked: 2, step: 1);
        await AFinished("Doi", worked: 3, step: 2);
        await AFinished("Trei", worked: 4, step: 3);
        await Embed();

        var run = await Run(ByText());

        var content = Content(run);
        content.AsObject().Should().NotContainKey("task").And.NotContainKey("from_estimate");
        content["worked_time"]!["median"]!.GetValue<string>().Should().Be("3 h");
        Similar(run).Should().Equal("Unu", "Doi", "Trei");
        run.Tokens.Should().BePositive();
        run.CostUsd.Should().BePositive();
        _model.Calls[^1].Should().Equal(Described);
        run.Figures.Should().BeEquivalentTo(new { Kind = "duration", Task = (string?)null, Text = Described, Similar = 3 });
        run.Tasks.Select(one => one.Title).Should().Equal("Unu", "Doi", "Trei");
    }

    [Fact]
    public async Task Run_ByKey_SearchesByTheTasksOwnText_ItsTitleAndDescription()
    {
        var result = await Create(NewTask(_project, "Migrarea bazei de date", description: "Pe serverul nou, cu oprire de o oră."));
        result.IsSuccess.Should().BeTrue();

        await Run(ByKey(result.Value));

        _model.Calls[^1].Should().Equal("Migrarea bazei de date\n\nPe serverul nou, cu oprire de o oră.");
    }

    [Fact]
    public async Task Run_CutsADescribedTask_AsTheTextOfASearch()
    {
        var run = await Run(ByText(new string('a', 1500)));

        _model.Calls[^1].Single().Should().HaveLength(EstimateTaskTool.MaxText);
        run.Figures!.Text.Should().HaveLength(EstimateTaskTool.MaxText);
    }

    [Fact]
    public async Task Run_TakesArchivedTasksIntoTheHistory_OnlyWhenTheRequestAsked()
    {
        HoldsInToken(Domain.Authorization.Permissions.TasksArchive);
        var archived = await ATask("Arhivat", Away(1));
        var archiving = await Handle<ArchiveTaskCommand, Unit>(new ArchiveTaskCommand(archived.Id));
        archiving.IsSuccess.Should().BeTrue(archiving.IsFailure ? archiving.Error.ToString() : "");
        await Write(archived, _finished, worked: 5, estimated: null);
        await AFinished("Unu", worked: 2, step: 2);
        await AFinished("Doi", worked: 3, step: 3);
        await AFinished("Trei", worked: 4, step: 4);
        await Embed();

        var without = await Run(ByText());
        var with = await Run(ByText(), includeArchived: true);

        Similar(without).Should().Equal("Unu", "Doi", "Trei");
        Similar(with).Should().Equal("Arhivat", "Unu", "Doi", "Trei");
        Content(with)["archived_included"]!.GetValue<bool>().Should().BeTrue();
        with.Tasks[0].Archived.Should().BeTrue();
    }

    [Fact]
    public async Task Run_ForAnArchivedTask_NotAskedFor_SaysOnlyThatItIsArchived_AndSearchesNothing()
    {
        HoldsInToken(Domain.Authorization.Permissions.TasksArchive);
        var asked = await ATask("Migrarea bazei de date", _east);
        (await Handle<ArchiveTaskCommand, Unit>(new ArchiveTaskCommand(asked.Id))).IsSuccess.Should().BeTrue();

        var without = await Run(ByKey(asked));
        var with = await Run(ByKey(asked), includeArchived: true);

        without.Failed.Should().BeFalse();
        Content(without)["error"]!.GetValue<string>().Should().Be("task_archived");
        without.Content.Should().NotContain("Migrarea");
        without.Figures.Should().BeNull();
        without.Tasks.Should().BeEmpty();
        Content(with)["task"]!["title"]!.GetValue<string>().Should().Be("Migrarea bazei de date");
        with.Tasks.Single().Archived.Should().BeTrue();
        (await SearchesRecorded()).Should().Be(1, "only the call with the archived ones searched");
    }

    [Fact]
    public async Task Run_ForAKeyNoTaskHas_SaysSo_AndSearchesNothing()
    {
        var run = await Run("""{"key":"SUP-99"}""");

        run.Failed.Should().BeFalse();
        Content(run)["error"]!.GetValue<string>().Should().Be("task_not_found");
        run.Figures.Should().BeNull();
        (await SearchesRecorded()).Should().Be(0);
    }

    [Theory]
    [InlineData("nu e json", "JSON")]
    [InlineData("{}", "Lipsește key")]
    [InlineData("""{"key":"  ","text":""}""", "Lipsește key")]
    [InlineData("""{"key":"SUP-1","text":"Migrarea bazei de date"}""", "nu amândouă")]
    public async Task Run_WithArgumentsItCantRead_TellsTheModelWhatIsWrong_AndSearchesNothing(string arguments, string problem)
    {
        var run = await Run(arguments);

        run.Failed.Should().BeTrue();
        Content(run)["error"]!.GetValue<string>().Should().Be("invalid_arguments");
        Content(run)["message"]!.GetValue<string>().Should().Contain(problem);
        run.Figures.Should().BeNull();
        (await SearchesRecorded()).Should().Be(0);
    }

    [Fact]
    public async Task Run_WhenTheEmbeddingModelDoesntAnswer_Fails_SoTheWholeAnswerStops()
    {
        _model.Fail();

        var result = await Call(ByText());

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(SearchErrors.ModelFailed);
    }

    [Fact]
    public async Task RunAsATool_GivesTheLoopTheTasks_TheSearchsTokensAndCost_AndTheFigures()
    {
        var asked = await ATask("Migrarea bazei de date", _east);
        await AFinished("Unu", worked: 2, step: 1);
        await AFinished("Doi", worked: 3, step: 2);
        await AFinished("Trei", worked: 4, step: 3);
        await Embed();

        await using var scope = NewScope();
        var tool = scope.ServiceProvider.GetServices<IChatTool>().Single(one => one.Definition.Name == EstimateTaskTool.Name);
        var run = await tool.RunAsync(ByKey(asked), includeArchived: false, CancellationToken.None);

        run.IsSuccess.Should().BeTrue();
        run.Value.Tasks.Select(task => task.Key).Should().HaveCount(4).And.StartWith(asked.Key);
        run.Value.Tasks.Should().OnlyContain(task => task.Distance == null && task.FoundIn == null, "the estimate doesn't say where the search found them");
        run.Value.SearchTokens.Should().BePositive();
        run.Value.SearchCostUsd.Should().BePositive();
        run.Value.Search.Should().BeNull("a duration is a figure, not a search the answer lists");
        run.Value.Figures.Should().BeEquivalentTo(new { Kind = "duration", Project = (string?)null, From = (DateOnly?)null, By = (object?)null, Task = asked.Key, Similar = 3 });
    }

    [Fact]
    public void TheToolsOfTheChat_HaveTheEstimateFifth()
    {
        using var scope = NewScope();

        scope.ServiceProvider.GetServices<IChatTool>().Select(tool => tool.Definition.Name)
            .Should().Equal("search_tasks", "get_report", "count_tasks", "get_task", "estimate_task");
    }
}
