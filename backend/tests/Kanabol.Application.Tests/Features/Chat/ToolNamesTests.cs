using System.Text.Json.Nodes;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 20.3 and 21.2: every tool of the chat looks up the project and the person its arguments name in the
/// same place. A name that isn't found goes back as the content for the model, ending with what the tool didn't do,
/// and then neither of the two is given, so the tool has nothing to run with. How a name is matched (key, whole
/// name, one word, without diacritics) is held by SearchTasksToolTests, through the tool that uses it.
/// </summary>
public sealed class ToolNamesTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string NothingRan = "Nu s-a calculat nimic.";

    private User? _owner;

    private async Task<ToolNamesFound> Find(string? project = null, string? person = null, bool includeArchived = false)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ToolNames>().FindAsync(project, person, includeArchived, NothingRan, CancellationToken.None);
    }

    private async Task<Project> AProject(string key, string name)
    {
        _owner ??= await CreateUser("owner@example.com");
        return await CreateProject(builder => builder.WithKey(key).WithName(name).OwnedBy(_owner));
    }

    [Fact]
    public async Task Find_WithNothingNamed_GivesNeither_AndNothingToSendBack()
    {
        await AProject("SUP", "Suport clienți");

        var found = await Find();

        found.Should().Be(new ToolNamesFound(null, null, null));
    }

    [Fact]
    public async Task Find_WithBothNamed_GivesTheProjectWithItsKey_AndThePerson()
    {
        var project = await AProject("SUP", "Suport clienți");
        var stefan = await CreateUserNamed("Ștefan Popa", "stefan@example.com");

        var found = await Find(project: "sup", person: "stefan");

        found.NotFound.Should().BeNull();
        found.Project.Should().Be(new ToolName(project.Id, "Suport clienți", "SUP"));
        found.Project!.Label.Should().Be("Suport clienți (SUP)");
        found.Person.Should().Be(new ToolName(stefan.Id, "Ștefan Popa", null));
        found.Person!.Label.Should().Be("Ștefan Popa");
    }

    [Fact]
    public async Task Find_WithAProjectThatIsntThere_GivesTheContentForTheModel_EndingWithWhatTheToolDidntDo()
    {
        await AProject("SUP", "Suport clienți");
        await AProject("MAG", "Magazin");

        var found = await Find(project: "Contabilitate");

        found.Project.Should().BeNull();
        var content = JsonNode.Parse(found.NotFound!)!;
        content["error"]!.GetValue<string>().Should().Be("project_not_found");
        content["asked"]!.GetValue<string>().Should().Be("Contabilitate");
        content["projects"]!.AsArray().Select(one => $"{one!["name"]} ({one["key"]})").Should().Equal("Magazin (MAG)", "Suport clienți (SUP)");
        content["alike"]!.GetValue<bool>().Should().BeFalse();
        content["message"]!.GetValue<string>().Should()
            .Contain("Proiectele de mai jos sunt primele din listă: niciunul nu are vreun cuvânt din numele cerut.")
            .And.EndWith(NothingRan);
    }

    [Fact]
    public async Task Find_WhenTheProjectIsThereButThePersonIsnt_GivesNeither()
    {
        await AProject("SUP", "Suport clienți");
        await CreateUserNamed("Ioana Rus", "ioana@example.com");

        var found = await Find(project: "SUP", person: "Zoltan");

        found.Project.Should().BeNull("a tool that got the project would run without the person asked for");
        found.Person.Should().BeNull();
        var content = JsonNode.Parse(found.NotFound!)!;
        content["error"]!.GetValue<string>().Should().Be("person_not_found");
        content["message"]!.GetValue<string>().Should().EndWith(NothingRan);
    }

    [Fact]
    public async Task Find_AnArchivedProject_OnlyWhenTheArchivedOnesWereAskedFor()
    {
        var old = await AProject("VECHI", "Site-ul vechi");
        await AProject("SUP", "Suport clienți");
        await Archive(old, _owner!);

        var without = await Find(project: "VECHI");
        var with = await Find(project: "VECHI", includeArchived: true);

        without.Project.Should().BeNull();
        JsonNode.Parse(without.NotFound!)!["projects"]!.AsArray().Select(one => one!["key"]!.GetValue<string>())
            .Should().Equal(["SUP"], "an archived project isn't offered either");
        with.Project!.Label.Should().Be("Site-ul vechi (VECHI)");
    }

    [Fact]
    public async Task Find_WithANameNobodyHas_OffersTheFirstNames_AndNeverMoreThanTen()
    {
        for (var i = 1; i <= 12; i++)
        {
            await CreateUserNamed($"Om {i:00}", $"om{i:00}@example.com");
        }

        var found = await Find(person: "Zoltan");

        var content = JsonNode.Parse(found.NotFound!)!;
        var people = content["people"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
        people.Should().HaveCount(ToolNames.MaxOffered);
        people.Should().StartWith("Om 01").And.BeInAscendingOrder();
        content["alike"]!.GetValue<bool>().Should().BeFalse();
        content["message"]!.GetValue<string>().Should().Contain("sunt primii din listă: niciunul nu are vreun cuvânt din numele cerut");
    }

    // SPEC section 26.8: the model gets the people as aliases, so the tool says what it can't see, that the names
    // offered look like the one asked for.
    [Fact]
    public async Task Find_WithANameMisspelled_OffersTheNamesThatShareAWord_SayingTheyLookAlike()
    {
        await CreateUserNamed("Dan Ionescu", "dan@example.com");
        await CreateUserNamed("Ioana Rus", "ioana@example.com");
        await AProject("SUP", "Suport clienți");

        var person = JsonNode.Parse((await Find(person: "Dan Ionesc")).NotFound!)!;
        var project = JsonNode.Parse((await Find(project: "Suport client")).NotFound!)!;

        person["people"]!.AsArray().Select(name => name!.GetValue<string>()).Should().Equal("Dan Ionescu");
        person["alike"]!.GetValue<bool>().Should().BeTrue();
        person["message"]!.GetValue<string>().Should()
            .Contain("Oamenii de mai jos au un cuvânt din numele cerut: poate fi unul dintre ei, scris altfel, dar nu e sigur.")
            .And.EndWith(NothingRan);
        project["alike"]!.GetValue<bool>().Should().BeTrue();
        project["message"]!.GetValue<string>().Should()
            .Contain("Proiectele de mai jos au un cuvânt din numele cerut: poate fi unul dintre ele, scris altfel, dar nu e sigur.");
    }
}
