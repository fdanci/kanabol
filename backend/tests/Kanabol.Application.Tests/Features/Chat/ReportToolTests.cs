using System.Text.Json.Nodes;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Reports;
using Kanabol.Application.Features.Reports.Queries.GetCompletedReport;
using Kanabol.Application.Features.Reports.Queries.GetCycleTimeReport;
using Kanabol.Application.Features.Reports.Queries.GetDeadlinesReport;
using Kanabol.Application.Features.Reports.Queries.GetWorkTimeReport;
using Kanabol.Application.Tests.Features.Reports;
using Kanabol.Domain.Authorization;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 21.1 and 21.2: the chat's report tool takes the arguments the model wrote, as JSON, and runs the
/// reading the Reports page runs, so both give the same numbers on the same filters. The project and the person come
/// by name, and one that isn't found goes back as not found, with nothing counted. The period is whole days in the
/// schedule's zone; without one it is the last 30 days, today included, and the result says so. A period the reports
/// don't take goes back to the model with what is wrong. The content has names, never ids, and durations in words,
/// rounded as the page rounds them. It stays short (SPEC section 21.8): a series only when asked for, by months
/// when the weeks would be more than 26, lists of 20 rows at most, and nothing written for what isn't there. On the work of ReportsHandlerTest: seven tasks finished between 5 October and
/// 1 November 2026, an eighth on 2 November; and, for the worked time, its tasks with estimates.
/// </summary>
public sealed class ReportToolTests(PostgresFixture postgres) : ReportsHandlerTest(postgres)
{
    /// <summary>The four weeks from Monday 5 October 2026, as days.</summary>
    private const string FourWeeks = "\"from\":\"2026-10-05\",\"to\":\"2026-11-01\"";

    private const string ByWeek = ",\"by\":\"week\"";

    private async Task<ReportToolRun> Run(string arguments)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ReportTool>().RunAsync(arguments, CancellationToken.None);
    }

    /// <summary>What the Reports page sends for those days: the midnights where the person is, each with its own offset.</summary>
    private static readonly DateTimeOffset _pageFrom = new(2026, 10, 5, 0, 0, 0, TimeSpan.FromHours(3));

    private static readonly DateTimeOffset _pageTo = new(2026, 11, 2, 0, 0, 0, TimeSpan.FromHours(2));

    private static string Asking(string more = "", string report = "completed") =>
        $$"""{"report":"{{report}}"{{(more.Length == 0 ? "" : "," + more)}}}""";

    private static JsonNode Content(ReportToolRun run) => JsonNode.Parse(run.Content)!;

    private static string Rows(JsonNode content, string list, string name) =>
        string.Join(", ", content[list]!.AsArray().Select(row => $"{row![name]!.GetValue<string>()}:{row["count"]!.GetValue<int>()}"));

    private static string Series(JsonNode content) =>
        string.Join(' ', content["series"]!["periods"]!.AsObject().Select(period => $"{period.Key[5..]}:{period.Value!.GetValue<int>()}"));

    [Fact]
    public void Definition_DescribesTheToolToTheModel_WithTheReportAsTheOnlyRequiredArgument()
    {
        var schema = JsonNode.Parse(ReportTool.Definition.ParametersSchema)!;

        ReportTool.Definition.Name.Should().Be("get_report");
        ReportTool.Definition.Description.Should().ContainAll("completed:", "cycle_time:", "deadlines:", "work_time:");
        schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("report");
        schema["properties"]!.AsObject().Select(property => property.Key).Should().Equal("report", "project", "person", "from", "to", "by");
        schema["properties"]!["report"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("completed", "cycle_time", "deadlines", "work_time");
    }

    [Fact]
    public async Task Run_GivesTheModelTheReportsFigures_WithNames_ThePeriodAndNoIds()
    {
        await FinishedWork();

        var run = await Run(Asking(FourWeeks + ByWeek));

        run.Failed.Should().BeFalse();
        var content = Content(run);
        content["report"]!.GetValue<string>().Should().Be("completed");
        content["total"]!.GetValue<int>().Should().Be(7);
        Rows(content, "by_project", "project").Should().Be("Kanabol (KAN):4, Site (WEB):2, Vechi (OLD):1");
        Rows(content, "by_person", "name").Should().Be("Dan Ionescu:5, Ana Pop:2, Eva Marin:1");
        content["series"]!["by"]!.GetValue<string>().Should().Be("week");
        Series(content).Should().Be("10-05:2 10-12:2 10-19:1 10-26:2", "the clock changes on 25 October, and the week after it still starts on Monday");
        content["period"]!["from"]!.GetValue<string>().Should().Be("2026-10-05");
        content["period"]!["to"]!.GetValue<string>().Should().Be("2026-11-01");
        content["period"]!["note"].Should().BeNull("the question gave the period");
        content["project"].Should().BeNull();
        content["person"].Should().BeNull();
        run.Content.Should().NotContain("id\"", "the model gets names, never ids");
        run.Filters.Should().Be(new ReportFilters("completed", null, null, new DateOnly(2026, 10, 5), new DateOnly(2026, 11, 1), ReportGranularity.Week));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("KAN", "Dan")]
    public async Task Run_GivesTheNumbersTheReportsEndpointGives_OnTheSameFilters(string? project, string? person)
    {
        var team = await FinishedWork();
        // What the Reports page sends for these days: the midnights where the person is, each with its own offset.
        var fromThePage = await Ask<GetCompletedReportQuery, CompletedReportDto>(new GetCompletedReportQuery(
            new DateTimeOffset(2026, 10, 5, 0, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.FromHours(2)),
            project is null ? null : team.Kan.Id,
            person is null ? null : team.Dan.Id,
            ReportGranularity.Week));
        var filters = (project is null ? "" : $",\"project\":\"{project}\"") + (person is null ? "" : $",\"person\":\"{person}\"");

        var content = Content(await Run(Asking(FourWeeks + ByWeek + filters)));

        var page = fromThePage.Value;
        content["total"]!.GetValue<int>().Should().Be(page.Total);
        Rows(content, "by_person", "name").Should().Be(string.Join(", ", page.ByUser.Select(row => $"{row.Name}:{row.Count}")));
        Rows(content, "by_project", "project").Should().Be(string.Join(", ", page.ByProject.Select(row => $"{row.Name} ({row.Key}):{row.Count}")));
        Series(content).Should().Be(string.Join(' ', page.Series.Select(row => $"{row.PeriodStart:MM-dd}:{row.Count}")));
        page.Total.Should().BePositive("a comparison of two empty reports would prove nothing");
    }

    [Fact]
    public async Task Run_WithoutAPeriod_TakesTheLast30Days_TodayIncluded_AndSaysSo()
    {
        await FinishedWork();
        Clock.UtcNow.Returns(new DateTimeOffset(2026, 11, 3, 10, 0, 0, TimeSpan.Zero));

        var run = await Run(Asking());

        var content = Content(run);
        content["period"]!["from"]!.GetValue<string>().Should().Be("2026-10-05");
        content["period"]!["to"]!.GetValue<string>().Should().Be("2026-11-03");
        content["period"]!["note"]!.GetValue<string>().Should().Contain("ultimele 30 de zile");
        content["total"]!.GetValue<int>().Should().Be(8, "the task finished on 2 November is in the last 30 days");
        run.Filters!.From.Should().Be(new DateOnly(2026, 10, 5));
        run.Filters.To.Should().Be(new DateOnly(2026, 11, 3));
    }

    [Fact]
    public async Task Run_WithoutAPeriod_TakesTodayFromTheSchedulesZone_NotFromUtc()
    {
        Clock.UtcNow.Returns(new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero));

        var content = Content(await Run(Asking()));

        content["period"]!["to"]!.GetValue<string>().Should().Be("2026-11-04", "at 22:30 UTC it is already 4 November in Bucharest");
        content["period"]!["from"]!.GetValue<string>().Should().Be("2026-10-06");
        content["total"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task Run_WithAProjectOrAPerson_ByName_CountsOnlyTheirs()
    {
        await FinishedWork();

        var ofTheProject = await Run(Asking(FourWeeks + ",\"project\":\"kanabol\""));
        var ofThePerson = await Run(Asking(FourWeeks + ",\"person\":\"dan\""));

        Content(ofTheProject)["total"]!.GetValue<int>().Should().Be(4);
        Content(ofTheProject)["project"]!.GetValue<string>().Should().Be("Kanabol (KAN)");
        ofTheProject.Filters!.Project.Should().Be("Kanabol (KAN)");
        Content(ofThePerson)["total"]!.GetValue<int>().Should().Be(5);
        Rows(Content(ofThePerson), "by_person", "name").Should().Be("Dan Ionescu:5");
        ofThePerson.Filters!.Person.Should().Be("Dan Ionescu");
    }

    [Fact]
    public async Task Run_FindsAnArchivedProject_BecauseTheReportsCountItToo()
    {
        await FinishedWork();

        var content = Content(await Run(Asking(FourWeeks + ",\"project\":\"OLD\"")));

        content["project"]!.GetValue<string>().Should().Be("Vechi (OLD)");
        content["total"]!.GetValue<int>().Should().Be(1);
    }

    [Fact]
    public async Task Run_WithANameThatIsntThere_SaysSo_AndCountsNothing()
    {
        await FinishedWork();

        var noProject = await Run(Asking(FourWeeks + ",\"project\":\"Contabilitate\""));
        var noPerson = await Run(Asking(FourWeeks + ",\"person\":\"Zoltan\""));

        noProject.Failed.Should().BeFalse("the call was right; the model only named a project that isn't there");
        noProject.Filters.Should().BeNull();
        Content(noProject)["error"]!.GetValue<string>().Should().Be("project_not_found");
        Content(noProject)["message"]!.GetValue<string>().Should().EndWith("Nu s-a calculat nimic.");
        Content(noProject).AsObject().Should().NotContainKey("total");
        Content(noPerson)["error"]!.GetValue<string>().Should().Be("person_not_found");
        noPerson.Filters.Should().BeNull();
    }

    [Fact]
    public async Task Run_ByTheMonth_StepsTheSeriesByCalendarMonths()
    {
        await FinishedWork();

        var run = await Run(Asking(FourWeeks + ",\"by\":\"month\""));

        Content(run)["series"]!["by"]!.GetValue<string>().Should().Be("month");
        Series(Content(run)).Should().Be("10-05:7");
        run.Filters!.By.Should().Be(ReportGranularity.Month);
    }

    [Theory]
    [InlineData("nu e json", "JSON")]
    [InlineData("{}", "report e completed, cycle_time, deadlines sau work_time")]
    [InlineData("""{"report":"sales"}""", "report e completed, cycle_time, deadlines sau work_time")]
    [InlineData("""{"report":"completed","from":"ieri"}""", "AAAA-LL-ZZ")]
    [InlineData("""{"report":"completed","from":"2026-11-10","to":"2026-11-01"}""", "to e înaintea lui from")]
    [InlineData("""{"report":"completed","by":"day"}""", "week sau month")]
    [InlineData("""{"report":"completed","from":"2026-01-01","to":"2027-01-02"}""", "cel mult 366 de zile")]
    public async Task Run_WithArgumentsTheReportsDontTake_TellsTheModelWhatIsWrong_AndCountsNothing(string arguments, string problem)
    {
        var run = await Run(arguments);

        run.Failed.Should().BeTrue();
        run.Filters.Should().BeNull();
        Content(run)["error"]!.GetValue<string>().Should().Be("invalid_arguments");
        Content(run)["message"]!.GetValue<string>().Should().Contain(problem);
    }

    [Fact]
    public async Task Run_TakesAPeriodOf366Days_TheMostTheReportsTake()
    {
        var run = await Run(Asking("\"from\":\"2026-01-01\",\"to\":\"2027-01-01\",\"by\":\"month\""));

        run.Failed.Should().BeFalse();
        Content(run)["series"]!["periods"]!.AsObject().Should().HaveCount(13, "twelve months and the first day of the thirteenth");
    }

    [Fact]
    public async Task Run_CycleTime_GivesTheDurationsInWords_AsThePageRoundsThem()
    {
        await FinishedWork();

        var run = await Run(Asking(FourWeeks, "cycle_time"));

        var content = Content(run);
        content["report"]!.GetValue<string>().Should().Be("cycle_time");
        content["finished_tasks"]!.GetValue<int>().Should().Be(7);
        // 502,457 and 328,114 seconds on average; 5 days 2 hours and 2 days in the middle.
        content["lead_time"]!.ToJsonString().Should().Be("""{"average":"5 zile 19 h","median":"5 zile 2 h"}""");
        content["cycle_time"]!.ToJsonString().Should().Be("""{"average":"3 zile 19 h","median":"2 zile"}""");
        content["per_column"].Should().BeNull("the time in each column comes only with a project");
        content.AsObject().Should().NotContainKey("series");
        run.Filters.Should().Be(new ReportFilters("cycle_time", null, null, new DateOnly(2026, 10, 5), new DateOnly(2026, 11, 1), null));
    }

    [Fact]
    public async Task Run_CycleTime_WithAProject_GivesTheTimeInEachColumn_AsTheReportsEndpointDoes()
    {
        var team = await FinishedWork();
        var page = (await Ask<GetCycleTimeReportQuery, CycleTimeReportDto>(new GetCycleTimeReportQuery(_pageFrom, _pageTo, team.Kan.Id, team.Dan.Id))).Value;

        var content = Content(await Run(Asking(FourWeeks + ",\"project\":\"KAN\",\"person\":\"Dan\"", "cycle_time")));

        content["finished_tasks"]!.GetValue<int>().Should().Be(page.Count);
        content["lead_time"]!["average"]!.GetValue<string>().Should().Be(ToolDurations.Elapsed(page.LeadTime.AverageSeconds));
        content["lead_time"]!["median"]!.GetValue<string>().Should().Be(ToolDurations.Elapsed(page.LeadTime.MedianSeconds));
        content["cycle_time"]!["average"]!.GetValue<string>().Should().Be(ToolDurations.Elapsed(page.CycleTime.AverageSeconds));
        content["cycle_time"]!["median"]!.GetValue<string>().Should().Be(ToolDurations.Elapsed(page.CycleTime.MedianSeconds));
        string.Join(", ", content["per_column"]!.AsArray().Select(row => $"{row!["column"]!.GetValue<string>()} {row["average"]?.GetValue<string>() ?? "-"}/{row["median"]?.GetValue<string>() ?? "-"}"))
            .Should().Be(string.Join(", ", page.PerColumn!.Select(row => $"{row.Name} {ToolDurations.Elapsed(row.AverageSeconds) ?? "-"}/{ToolDurations.Elapsed(row.MedianSeconds) ?? "-"}")));
        page.PerColumn.Should().HaveCount(4).And.Contain(row => row.AverageSeconds != null, "a comparison of empty columns would prove nothing");
    }

    [Fact]
    public async Task Run_Deadlines_GivesTheTasksOverdueNow_ThoseOnTimeAndLate_AndTheirSeries()
    {
        await FinishedWork();

        var run = await Run(Asking(FourWeeks + ByWeek, "deadlines"));

        var content = Content(run);
        content["overdue_now"]!.GetValue<int>().Should().Be(2);
        content["completed_on_time"]!.GetValue<int>().Should().Be(2);
        content["completed_late"]!.GetValue<int>().Should().Be(2);
        content["on_time_rate"]!.GetValue<string>().Should().Be("50 %");
        content["series"]!["by"]!.GetValue<string>().Should().Be("week");
        string.Join(' ', content["series"]!["periods"]!.AsObject().Select(period => $"{period.Key[5..]}:{period.Value!["on_time"]!.GetValue<int>()}/{period.Value["late"]!.GetValue<int>()}"))
            .Should().Be("10-05:1/1 10-12:0/1 10-19:0/0 10-26:1/0");
        run.Filters!.By.Should().Be(ReportGranularity.Week);
    }

    [Fact]
    public async Task Run_Deadlines_GivesTheNumbersTheReportsEndpointGives_OnTheSameFilters()
    {
        var team = await FinishedWork();
        var page = (await Ask<GetDeadlinesReportQuery, DeadlinesReportDto>(new GetDeadlinesReportQuery(_pageFrom, _pageTo, null, team.Dan.Id, ReportGranularity.Month))).Value;

        var content = Content(await Run(Asking(FourWeeks + ",\"person\":\"Dan\",\"by\":\"month\"", "deadlines")));

        content["overdue_now"]!.GetValue<int>().Should().Be(page.Overdue);
        content["completed_on_time"]!.GetValue<int>().Should().Be(page.CompletedOnTime);
        content["completed_late"]!.GetValue<int>().Should().Be(page.CompletedLate);
        content["on_time_rate"]!.GetValue<string>().Should().Be(ToolDurations.Share(page.OnTimeRate));
        content["series"]!["periods"]!.AsObject().Select(period => (period.Value!["on_time"]!.GetValue<int>(), period.Value["late"]!.GetValue<int>()))
            .Should().Equal(page.Series.Select(row => (row.OnTime, row.Late)));
        (page.Overdue, page.CompletedOnTime, page.CompletedLate).Should().Be((1, 1, 2), "Dan has one overdue, one on time and two late");
    }

    [Fact]
    public async Task Run_WorkTime_GivesTheEstimateAgainstTheWork_InTheSchedulesHours_WithTheTasksOverTheirEstimate()
    {
        await WorkDone();

        var run = await Run(Asking(FourWeeks, "work_time"));

        var content = Content(run);
        content["finished_tasks"]!.GetValue<int>().Should().Be(6);
        content["with_estimate_and_work"]!.GetValue<int>().Should().Be(4);
        content["estimated"]!.GetValue<string>().Should().Be("12 h");
        content["worked"]!.GetValue<string>().Should().Be("9 h 30 min");
        content["deviation"]!.GetValue<string>().Should().Be("-21 %");
        content["over_estimate"]!.GetValue<int>().Should().Be(2);
        WorkRows(content, "by_person", "name").Should().Be("Ana Pop 3: 9 h/4 h 30 min -50 %, Dan Ionescu 3: 11 h/7 h -36 %");
        WorkRows(content, "by_project", "project").Should().Be("Timp (WTM) 5: 11 h/8 h 30 min -23 %, Altul (ALT) 1: 1 h/1 h 0 %");
        string.Join(", ", content["over"]!.AsArray().Select(row => $"{row!["key"]!.GetValue<string>()} {row["title"]!.GetValue<string>()} {row["estimated"]!.GetValue<string>()}/{row["worked"]!.GetValue<string>()}"))
            .Should().Be("WTM-1 Peste estimare 2 h/4 h, WTM-5 Peste, peste weekend 1 h/2 h 30 min");
        run.Content.Should().NotContain("id\"", "the model gets names and keys, never ids");
        run.Filters!.By.Should().BeNull();
    }

    // SPEC section 21.6: the tasks over their estimate can become sources of the answer, so the run keeps them.
    [Fact]
    public async Task Run_WorkTime_KeepsTheTasksOverTheirEstimate_WithWhatASourceShows()
    {
        var work = await WorkDone();

        var run = await Run(Asking(FourWeeks, "work_time"));
        var completed = await Run(Asking(FourWeeks));

        run.Tasks.Should().Equal(
            new ToolTask(work.WtmTasks[0].Id, "WTM-1", "Peste estimare", work.Wtm.Id, "WTM", "Timp", false),
            new ToolTask(work.WtmTasks[4].Id, "WTM-5", "Peste, peste weekend", work.Wtm.Id, "WTM", "Timp", false));
        completed.Tasks.Should().BeEmpty("a count names no task");
    }

    [Fact]
    public async Task Run_WorkTime_GivesTheNumbersTheReportsEndpointGives_OnTheSameFilters()
    {
        var work = await WorkDone();
        var page = (await Ask<GetWorkTimeReportQuery, WorkTimeReportDto>(new GetWorkTimeReportQuery(_pageFrom, _pageTo, work.Wtm.Id, work.Dan.Id))).Value;

        var content = Content(await Run(Asking(FourWeeks + ",\"project\":\"WTM\",\"person\":\"Dan\"", "work_time")));

        content["finished_tasks"]!.GetValue<int>().Should().Be(page.Count);
        content["with_estimate_and_work"]!.GetValue<int>().Should().Be(page.EstimatedCount);
        content["estimated"]!.GetValue<string>().Should().Be(ToolDurations.Worked(page.EstimatedSeconds));
        content["worked"]!.GetValue<string>().Should().Be(ToolDurations.Worked(page.WorkedSeconds));
        content["deviation"]!.GetValue<string>().Should().Be(ToolDurations.Deviation(page.EstimatedSeconds, page.WorkedSeconds));
        content["over_estimate"]!.GetValue<int>().Should().Be(page.OverCount);
        content["over"]!.AsArray().Select(row => row!["key"]!.GetValue<string>()).Should().Equal(page.Over.Select(row => row.Key));
        page.EstimatedCount.Should().BePositive("a comparison of two empty reports would prove nothing");
    }

    [Fact]
    public async Task Run_WithoutBy_GivesNoSeries_AndWritesNothingForWhatIsntThere()
    {
        await FinishedWork();

        var completed = await Run(Asking(FourWeeks));
        var deadlines = await Run(Asking(FourWeeks, "deadlines"));

        Content(completed).AsObject().Select(property => property.Key).Should().Equal("report", "period", "total", "by_person", "by_project");
        Content(completed)["period"]!.AsObject().Select(property => property.Key).Should().Equal("from", "to");
        Content(deadlines).AsObject().Should().NotContainKey("series");
        completed.Content.Should().NotContain("null");
        completed.Filters!.By.Should().BeNull();
    }

    [Fact]
    public async Task Run_ByTheWeek_GivesAtMost26Weeks_AndStepsALongerPeriodByMonths_SayingSo()
    {
        var halfAYear = await Run(Asking("\"from\":\"2026-05-04\",\"to\":\"2026-11-01\"" + ByWeek));
        var aDayMore = await Run(Asking("\"from\":\"2026-05-03\",\"to\":\"2026-11-01\"" + ByWeek));

        Content(halfAYear)["series"]!["by"]!.GetValue<string>().Should().Be("week");
        Content(halfAYear)["series"]!["periods"]!.AsObject().Should().HaveCount(ReportTool.MaxWeeks);
        Content(halfAYear)["series"]!.AsObject().Should().NotContainKey("note");
        Content(aDayMore)["series"]!["by"]!.GetValue<string>().Should().Be("month");
        Content(aDayMore)["series"]!["note"]!.GetValue<string>().Should().Contain("26 de săptămâni");
        Content(aDayMore)["series"]!["periods"]!.AsObject().Select(period => period.Key)
            .Should().Equal("2026-05-03", "2026-06-03", "2026-07-03", "2026-08-03", "2026-09-03", "2026-10-03");
        aDayMore.Filters!.By.Should().Be(ReportGranularity.Month, "the filters say the step the series was given by");
    }

    [Fact]
    public async Task Run_ListsAtMost20People_TheOnesWithMost_AndSaysHowManyAreLeftOut()
    {
        var ana = await CreatePerson("Ana Pop", "ana.pop@example.com");
        var project = await CreateProject(builder => builder.WithKey("MUL").WithName("Mulți").OwnedBy(ana));
        var tasks = new List<Kanabol.Domain.Tasks.TaskItem>();
        for (var number = 1; number <= 22; number++)
        {
            var person = await CreatePerson($"Om {number:00}", $"om{number:00}@example.com");
            // Om 22 finishes two tasks, so the first row is theirs.
            for (var task = 0; task < (number == 22 ? 2 : 1); task++)
            {
                tasks.Add(Through(
                    new TaskItemBuilder().InProject(project).CreatedBy(ana).WithTitle($"Task {number}.{task}").AssignedTo(person),
                    October(5),
                    ana,
                    (DoneColumn(project), October(6))));
            }
        }

        await AddTasks(project, [.. tasks]);

        var completed = Content(await Run(Asking(FourWeeks)));
        var workTime = Content(await Run(Asking(FourWeeks, "work_time")));

        completed["total"]!.GetValue<int>().Should().Be(23);
        completed["by_person"]!.AsArray().Should().HaveCount(ReportTool.MaxRows);
        completed["by_person"]![0]!["name"]!.GetValue<string>().Should().Be("Om 22");
        completed["people_not_listed"]!.GetValue<int>().Should().Be(2);
        completed.AsObject().Should().NotContainKey("projects_not_listed", "the one project is listed");
        workTime["by_person"]!.AsArray().Should().HaveCount(ReportTool.MaxRows);
        workTime["people_not_listed"]!.GetValue<int>().Should().Be(2);
    }

    [Theory]
    [InlineData("completed", 700)]
    [InlineData("deadlines", 800)]
    public async Task Run_OverAWholeYear_ByTheWeek_StaysShort(string report, int atMost)
    {
        await FinishedWork();

        var run = await Run(Asking("\"from\":\"2025-11-02\",\"to\":\"2026-11-01\"" + ByWeek, report));

        run.Content.Length.Should().BeLessThan(atMost, "a result is paid again at every later round; by the week it was over 2,000 characters");
    }

    // SPEC section 21.3: chat.use is enough for the figures, without reports.view and without a role in a project.
    [Theory]
    [InlineData("completed", "total", 7)]
    [InlineData("cycle_time", "finished_tasks", 7)]
    [InlineData("deadlines", "completed_on_time", 2)]
    [InlineData("work_time", "finished_tasks", 7)]
    public async Task Run_ForSomeoneWithOnlyChatUse_GivesTheFiguresOfEveryProject_WhichTheReportsEndpointRefusesThem(string report, string figure, int expected)
    {
        var team = await FinishedWork();
        SignIn(await CreatePerson("Carla Chat", "carla@example.com"));
        HoldsInToken(Permissions.ChatUse);
        var fromThePage = await Ask<GetCompletedReportQuery, CompletedReportDto>(new GetCompletedReportQuery(_pageFrom, _pageTo, team.Kan.Id, null, ReportGranularity.Week));

        var ofEveryProject = await Run(Asking(FourWeeks, report));
        var ofOneProject = await Run(Asking(FourWeeks + ",\"project\":\"KAN\"", report));

        fromThePage.IsFailure.Should().BeTrue("the Reports page stays on reports.view, or an owner of the project");
        fromThePage.Error.Code.Should().Be("Project.OwnerRequired");
        ofEveryProject.Failed.Should().BeFalse();
        Content(ofEveryProject)[figure]!.GetValue<int>().Should().Be(expected, "the figures are of every project, as with reports.view");
        ofOneProject.Filters!.Project.Should().Be("Kanabol (KAN)", "a project they aren't in can be named too");
    }

    private static string WorkRows(JsonNode content, string list, string name) =>
        string.Join(", ", content[list]!.AsArray().Select(row =>
            $"{row![name]!.GetValue<string>()} {row["count"]!.GetValue<int>()}: {row["estimated"]!.GetValue<string>()}/{row["worked"]!.GetValue<string>()} {row["deviation"]!.GetValue<string>()}"));
}
