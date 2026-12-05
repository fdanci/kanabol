using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Settings;
using Kanabol.Domain.Tasks;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Tests.Features.Reports;

/// <summary>
/// Work finished in October 2026 across three projects, for the reports (SPEC section 5.1.1): each task
/// is built where it was created, then moved through the columns at its own moments, as the history has
/// it, so completed_at and the ColumnId entries agree.
/// </summary>
public abstract class ReportsHandlerTest(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    /// <summary>Four weeks from Monday 5 October 2026, up to Monday 2 November, in UTC.</summary>
    protected static readonly DateTimeOffset From = new(2026, 10, 5, 0, 0, 0, TimeSpan.Zero);

    protected static readonly DateTimeOffset To = new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);

    protected sealed record Team(User Ana, User Dan, User Eva, Project Kan, Project Web, Project Old);

    protected static DateTimeOffset October(int day, int hour = 10) => new(2026, 10, day, hour, 0, 0, TimeSpan.Zero);

    /// <summary>The default schedule in UTC, for the moves out of În lucru, which stop the worked time's counter.</summary>
    protected static readonly WorkingHours Hours = new(WorkSchedule.Default(), TimeZoneInfo.Utc);

    /// <summary>A task created at the moment given, then moved into each column given at its moment, by Ana.</summary>
    protected static TaskItem Through(TaskItemBuilder builder, DateTimeOffset createdAt, User by, params (BoardColumn Column, DateTimeOffset At)[] moves)
    {
        var task = builder.Build();
        task.CreatedAt = createdAt;
        foreach (var (column, at) in moves)
        {
            task.MoveTo(column, 0, by.Id, at, hours: Hours);
        }

        return task;
    }

    /// <summary>
    /// KAN (Ana owns it, Dan is a member), columns Backlog, În lucru, În pauză, Gata:
    /// KAN-1 Dan's and Ana's, created 1 Oct 09:00, În lucru 6 Oct, Gata 8 Oct, due 10 Oct (on time);
    /// KAN-2 Dan's, created straight in În lucru 2 Oct 09:00, Gata 14 Oct 09:00, due 13 Oct (late);
    /// KAN-3 Dan's and Ana's, created 15 Oct, În lucru 18 Oct 12:00, Gata 20 Oct 12:00, archived 21 Oct, no deadline;
    /// KAN-4 Ana's, open, archived 9 Oct, due 10 Oct; KAN-5 Dan's, open, due 20 Oct (overdue now);
    /// KAN-6 Dan's, Gata 30 Sep (before the interval); KAN-7 Dan's, created 1 Oct, În lucru 3 Oct,
    /// Gata at From exactly, due 4 Oct (late); KAN-8 Dan's, Gata at To exactly (after the interval).
    /// WEB (Ana owns it, Dan and Eva are members): WEB-1 Eva's, created 20 Oct, În lucru 22 Oct, Gata 27 Oct,
    /// due 30 Oct (on time); WEB-2 nobody's, created 27 Oct, Gata 28 Oct; WEB-3 Eva's, open, due 1 Nov (overdue now).
    /// OLD (Ana owns it, Dan is a member), archived: OLD-1 Dan's, created 10 Oct, În lucru 12 Oct, Gata 15 Oct;
    /// OLD-2 Dan's, open, due 1 Oct.
    /// Signed in as someone with reports.view in their token.
    /// </summary>
    protected async Task<Team> FinishedWork()
    {
        var ana = await CreatePerson("Ana Pop", "ana.pop@example.com");
        var dan = await CreatePerson("Dan Ionescu", "dan@example.com");
        var eva = await CreatePerson("Eva Marin", "eva@example.com");
        var kan = await CreateProject(builder => builder.WithKey("KAN").WithName("Kanabol").OwnedBy(ana).WithMember(dan));
        var web = await CreateProject(builder => builder.WithKey("WEB").WithName("Site").OwnedBy(ana).WithMember(dan).WithMember(eva));
        var old = await CreateProject(builder => builder.WithKey("OLD").WithName("Vechi").OwnedBy(ana).WithMember(dan));

        TaskItemBuilder In(Project project) => new TaskItemBuilder().InProject(project).CreatedBy(ana);
        var kanTodo = ColumnAt(kan, 0);
        var kanDoing = ColumnAt(kan, 1);
        var kanDone = DoneColumn(kan);

        TaskItem[] kanTasks =
        [
            Through(In(kan).WithTitle("Login SSO").AssignedTo(dan, ana).DueAt(October(10)), October(1, 9), ana, (kanDoing, October(6)), (kanDone, October(8))),
            Through(In(kan).InColumn(kanDoing).WithTitle("Pagina de start").AssignedTo(dan).DueAt(October(13, 12)), October(2, 9), ana, (kanDone, October(14, 9))),
            Through(In(kan).WithTitle("Logo nou").AssignedTo(dan, ana), October(15), ana, (kanDoing, October(18, 12)), (kanDone, October(20, 12))),
            Through(In(kan).WithTitle("Arhivat deschis").AssignedTo(ana).DueAt(October(10)), October(3), ana),
            Through(In(kan).WithTitle("Întârziat").AssignedTo(dan).DueAt(October(20)), October(1), ana),
            Through(In(kan).WithTitle("Din septembrie").AssignedTo(dan), new DateTimeOffset(2026, 9, 20, 10, 0, 0, TimeSpan.Zero), ana, (kanDone, new DateTimeOffset(2026, 9, 30, 10, 0, 0, TimeSpan.Zero))),
            Through(In(kan).WithTitle("La început").AssignedTo(dan).DueAt(October(4)), October(1), ana, (kanDoing, October(3)), (kanDone, From)),
            Through(In(kan).WithTitle("La capăt").AssignedTo(dan), October(26), ana, (kanDone, To)),
        ];
        kanTasks[2].Archive(ana.Id, October(21), Hours);
        kanTasks[3].Archive(ana.Id, October(9), Hours);
        await AddTasks(kan, kanTasks);

        TaskItem[] webTasks =
        [
            Through(In(web).WithTitle("Formular de contact").AssignedTo(eva).DueAt(October(30)), October(20), ana, (ColumnAt(web, 1), October(22)), (DoneColumn(web), October(27))),
            Through(In(web).WithTitle("Fără nimeni"), October(27), ana, (DoneColumn(web), October(28))),
            Through(In(web).WithTitle("Al Evei, întârziat").AssignedTo(eva).DueAt(new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero)), October(25), ana),
        ];
        await AddTasks(web, webTasks);

        TaskItem[] oldTasks =
        [
            Through(In(old).WithTitle("Din arhivă").AssignedTo(dan), October(10), ana, (ColumnAt(old, 1), October(12)), (DoneColumn(old), October(15))),
            Through(In(old).WithTitle("Uitat în arhivă").AssignedTo(dan).DueAt(October(1)), October(1), ana),
        ];
        await AddTasks(old, oldTasks);
        await Archive(old, ana);

        await SignInWithReports();
        return new Team(ana, dan, eva, kan, web, old);
    }

    protected sealed record Work(User Ana, User Dan, Project Wtm, Project Alt, TaskItem[] WtmTasks, TaskItem[] AltTasks);

    protected static BoardColumn Kind(Project project, ColumnKind kind) => project.Columns.Single(column => column.Kind == kind);

    /// <summary>
    /// Work with estimates, for the worked time. Every task is created on 20 September. WTM, Ana's, with Dan: WTM-1
    /// Dan's, 2 h estimated, 4 h worked on Monday 5 October; WTM-2 Dan's and Ana's, 8 h estimated, 2 h worked on the
    /// 6th, archived after; WTM-3 Ana's, no estimate, 1 h on the 7th; WTM-4 nobody's, 1 h estimated, finished from
    /// Backlog on the 8th without work; WTM-5 Ana's, 1 h estimated, Friday 9 October 15:00 to Monday 12 at 09:30,
    /// 2 h 30 of the schedule; WTM-6 Dan's, open in În lucru; WTM-7 Dan's, finished in September. ALT, Ana's, with
    /// Dan: ALT-1 Dan's, 1 h estimated, 1 h worked on the 13th. Signed in as someone with reports.view.
    /// </summary>
    protected async Task<Work> WorkDone()
    {
        var ana = await CreatePerson("Ana Pop", "ana.pop@example.com");
        var dan = await CreatePerson("Dan Ionescu", "dan@example.com");
        var wtm = await CreateProject(builder => builder.WithKey("WTM").WithName("Timp").OwnedBy(ana).WithMember(dan));
        var alt = await CreateProject(builder => builder.WithKey("ALT").WithName("Altul").OwnedBy(ana).WithMember(dan));

        TaskItem Made(Project project, string title, int? estimate, User[] people, params (ColumnKind Kind, DateTimeOffset At)[] moves) =>
            Moved(new TaskItemBuilder().InProject(project).CreatedBy(ana).WithTitle(title).AssignedTo(people), project, ana, estimate, moves);

        TaskItem[] wtmTasks =
        [
            Made(wtm, "Peste estimare", 120, [dan], (ColumnKind.InProgress, October(5, 9)), (ColumnKind.Done, October(5, 13))),
            Made(wtm, "Sub estimare", 480, [dan, ana], (ColumnKind.InProgress, October(6, 9)), (ColumnKind.Done, October(6, 11))),
            Made(wtm, "Fără estimare", null, [ana], (ColumnKind.InProgress, October(7, 9)), (ColumnKind.Done, October(7, 10))),
            Made(wtm, "Estimat, nelucrat", 60, [], (ColumnKind.Done, October(8))),
            Made(wtm, "Peste, peste weekend", 60, [ana], (ColumnKind.InProgress, October(9, 15)), (ColumnKind.Done, new DateTimeOffset(2026, 10, 12, 9, 30, 0, TimeSpan.Zero))),
            Made(wtm, "Deschis", 30, [dan], (ColumnKind.InProgress, October(14))),
            Made(wtm, "Din septembrie", 30, [dan], (ColumnKind.InProgress, new DateTimeOffset(2026, 9, 28, 9, 0, 0, TimeSpan.Zero)), (ColumnKind.Done, new DateTimeOffset(2026, 9, 28, 12, 0, 0, TimeSpan.Zero))),
        ];
        wtmTasks[1].Archive(ana.Id, October(20), Hours);
        await AddTasks(wtm, wtmTasks);

        TaskItem[] altTasks = [Made(alt, "La fix", 60, [dan], (ColumnKind.InProgress, October(13, 10)), (ColumnKind.Done, October(13, 11)))];
        await AddTasks(alt, altTasks);

        await SignInWithReports();
        return new Work(ana, dan, wtm, alt, wtmTasks, altTasks);
    }

    protected static TaskItem Moved(TaskItemBuilder builder, Project project, User by, int? estimate, (ColumnKind Kind, DateTimeOffset At)[] moves)
    {
        var task = builder.Build();
        task.CreatedAt = new DateTimeOffset(2026, 9, 20, 10, 0, 0, TimeSpan.Zero);
        if (estimate is { } minutes)
        {
            task.SetEstimate(minutes, by.Id, task.CreatedAt);
        }

        foreach (var (kind, at) in moves)
        {
            task.MoveTo(Kind(project, kind), 0, by.Id, at, hours: Hours);
        }

        return task;
    }

    /// <summary>
    /// Someone of a role without permissions, named, and without a password: the handlers take the caller from
    /// CurrentUser and nobody signs in, so no test pays for PBKDF2, which made these tests most of their time.
    /// </summary>
    protected async Task<User> CreatePerson(string displayName, string email)
    {
        await using var db = Postgres.CreateContext();
        var role = new Role($"Role of {email}", isSystem: false);
        var user = new User(email, displayName, "no password: nobody signs in here", role.Id);
        db.Roles.Add(role);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return await db.Users.AsNoTracking().SingleAsync(found => found.Id == user.Id);
    }

    /// <summary>Someone in no project, with reports.view in the token, as the reports read it (SPEC section 5.1.1).</summary>
    protected async Task<User> SignInWithReports()
    {
        var viewer = await CreatePerson("Radu Rapoarte", "radu@example.com");
        SignIn(viewer);
        HoldsInToken(Permissions.ReportsView);
        return viewer;
    }
}
