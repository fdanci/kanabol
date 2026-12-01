using System.Text.Json.Nodes;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Reports;
using Kanabol.Application.Features.Reports.Queries.GetCompletedReport;
using Kanabol.Application.Tests.Features.Reports;
using Kanabol.Tests.Shared.Database;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 21.1 and 21.2: the chat's report tool takes the arguments the model wrote, as JSON, and runs the
/// reading the Reports page runs, so both give the same numbers on the same filters. The project and the person come
/// by name, and one that isn't found goes back as not found, with nothing counted. The period is whole days in the
/// schedule's zone; without one it is the last 30 days, today included, and the result says so. A period the reports
/// don't take goes back to the model with what is wrong. The content has names, never ids. On the work of
/// ReportsHandlerTest: seven tasks finished between 5 October and 1 November 2026, an eighth on 2 November.
/// </summary>
public sealed class ReportToolTests(PostgresFixture postgres) : ReportsHandlerTest(postgres)
{
    /// <summary>The four weeks from Monday 5 October 2026, as days.</summary>
    private const string FourWeeks = "\"from\":\"2026-10-05\",\"to\":\"2026-11-01\"";

    private async Task<ReportToolRun> Run(string arguments)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ReportTool>().RunAsync(arguments, CancellationToken.None);
    }

    private static string Asking(string more = "") => $$"""{"report":"completed"{{(more.Length == 0 ? "" : "," + more)}}}""";

    private static JsonNode Content(ReportToolRun run) => JsonNode.Parse(run.Content)!;

    private static string Rows(JsonNode content, string list, string name) =>
        string.Join(", ", content[list]!.AsArray().Select(row => $"{row![name]!.GetValue<string>()}:{row["count"]!.GetValue<int>()}"));

    private static string Series(JsonNode content) =>
        string.Join(' ', content["series"]!["periods"]!.AsArray().Select(row => $"{row!["from"]!.GetValue<string>()[5..]}:{row["count"]!.GetValue<int>()}"));

    [Fact]
    public void Definition_DescribesTheToolToTheModel_WithTheReportAsTheOnlyRequiredArgument()
    {
        var schema = JsonNode.Parse(ReportTool.Definition.ParametersSchema)!;

        ReportTool.Definition.Name.Should().Be("get_report");
        ReportTool.Definition.Description.Should().Contain("completed");
        schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("report");
        schema["properties"]!.AsObject().Select(property => property.Key).Should().Equal("report", "project", "person", "from", "to", "by");
        schema["properties"]!["report"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("completed");
    }

    [Fact]
    public async Task Run_GivesTheModelTheReportsFigures_WithNames_ThePeriodAndNoIds()
    {
        await FinishedWork();

        var run = await Run(Asking(FourWeeks));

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

        var content = Content(await Run(Asking(FourWeeks + filters)));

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
    [InlineData("{}", "report e completed")]
    [InlineData("""{"report":"sales"}""", "report e completed")]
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
        Content(run)["series"]!["periods"]!.AsArray().Should().HaveCount(13, "twelve months and the first day of the thirteenth");
    }
}
