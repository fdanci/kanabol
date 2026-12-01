using System.Text.Json;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Tools;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 22: people's names don't go to the chat model. An alias stands in place of every whole display name
/// in a text that leaves, in any case and with or without diacritics, and the names come back in what the model
/// wrote. A first name alone, a nickname or a declined name passes as written. The two known limits are held here
/// too: a name that is also a common word, and a text that already has something written as an alias.
/// </summary>
public sealed class ChatAliasesTests
{
    private const string OtherHyphen = "\u2011";

    private static readonly string[] _oneAssignee = ["Dan Ionescu"];
    private static readonly string[] _namesWithEscapes = ["Dan \"Dănuț\" Ionescu", "Ana\\Maria Pop"];

    private static ChatAliases Of(params string[] names) => new(names);

    [Fact]
    public void Hide_PutsAnAlias_InPlaceOfAWholeName()
    {
        var aliases = Of("Dan Ionescu", "Ioana Marin");

        aliases.Hide("Ce a terminat Dan Ionescu luna asta?").Should().Be("Ce a terminat Om-1 luna asta?");
        aliases.Count.Should().Be(1);
    }

    [Theory]
    [InlineData("stefan padure")]
    [InlineData("ȘTEFAN PĂDURE")]
    [InlineData("Ştefan Pădure")]
    [InlineData("S\u0326tefan Pa\u0306dure")]
    [InlineData("Ștefan\u00A0 \n Pădure")]
    public void Hide_FindsAName_InAnyCase_WithOrWithoutDiacritics_AndOverAnySpace(string written)
    {
        var aliases = Of("Ștefan Pădure");

        aliases.Hide($"task-urile lui {written}, te rog").Should().Be("task-urile lui Om-1, te rog");
    }

    [Fact]
    public void Hide_NumbersTheNames_InTheOrderTheyComeUp_AndKeepsANamesAlias_ToTheEndOfTheRequest()
    {
        var aliases = Of("Ana Popescu", "Dan Ionescu", "Ioana Marin");

        aliases.Hide("Ioana Marin și Dan Ionescu").Should().Be("Om-1 și Om-2");
        aliases.Hide("""{"assignees":["dan ionescu","Ana Popescu","IOANA MARIN"]}""").Should().Be("""{"assignees":["Om-2","Om-3","Om-1"]}""");
        aliases.Count.Should().Be(3);
    }

    [Fact]
    public void Hide_StartsTheNumbersAgain_ForEveryRequest()
    {
        Of("Ana Popescu", "Dan Ionescu").Hide("Dan Ionescu").Should().Be("Om-1");
        Of("Ana Popescu", "Dan Ionescu").Hide("Ana Popescu").Should().Be("Om-1");
    }

    [Theory]
    [InlineData("Ana Popescu a scris")]
    [InlineData("task-urile Anei Pop")]
    [InlineData("lui Ana Popa")]
    [InlineData("Ana Pop-Ionescu a scris")]
    [InlineData("Mariana Pop a scris")]
    [InlineData("Ioana-Ana Pop a scris")]
    [InlineData("Ana a vorbit cu Pop")]
    [InlineData("Ana, Pop")]
    public void Hide_TakesANameOnlyWhole_SoAFirstNameAloneOrALongerNamePassesAsWritten(string text)
    {
        var aliases = Of("Ana Pop");

        aliases.Hide(text).Should().Be(text);
        aliases.Count.Should().Be(0);
    }

    [Fact]
    public void Hide_LooksForTheLongerNameFirst()
    {
        var aliases = Of("Ana Pop", "Ana Pop-Ionescu", "Ana Popescu");

        aliases.Hide("Ana Pop-Ionescu, Ana Popescu și Ana Pop").Should().Be("Om-1, Om-2 și Om-3");
    }

    [Theory]
    [InlineData("(Dan Ionescu)", "(Om-1)")]
    [InlineData("„Dan Ionescu”", "„Om-1”")]
    [InlineData("Dan Ionescu.", "Om-1.")]
    [InlineData("**Dan Ionescu**:", "**Om-1**:")]
    [InlineData("Dan Ionescu - backup", "Om-1 - backup")]
    [InlineData("🎉 Dan Ionescu 🎉", "🎉 Om-1 🎉")]
    public void Hide_FindsAName_NextToPunctuationAndSigns(string text, string hidden)
    {
        Of("Dan Ionescu").Hide(text).Should().Be(hidden);
    }

    [Fact]
    public void Hide_GivesOneAlias_ToTwoUsersWithTheSameName_AndToNamesThatDifferOnlyByCaseOrDiacritics()
    {
        var aliases = Of("Ștefan Pop", "Ștefan Pop", "Stefan POP");

        aliases.Hide("Ștefan Pop, stefan pop").Should().Be("Om-1, Om-1");
        aliases.Show("Om-1").Should().Be("Ștefan Pop");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("A")]
    public void ANameTooShortToBeOne_GetsNoAlias(string name)
    {
        var aliases = Of(name);

        aliases.Hide("A venit și a plecat.").Should().Be("A venit și a plecat.");
    }

    [Fact]
    public void Hide_WithoutAnyUser_LeavesTheTextAsWritten()
    {
        Of().Hide("Ce a terminat Dan Ionescu?").Should().Be("Ce a terminat Dan Ionescu?");
    }

    [Theory]
    [InlineData("Om-1 a terminat 9 task-uri.", "Dan Ionescu a terminat 9 task-uri.")]
    [InlineData("task-urile lui om-1", "task-urile lui Dan Ionescu")]
    [InlineData("**Om-1**: 9, **Om-2**: 5", "**Dan Ionescu**: 9, **Ioana Marin**: 5")]
    [InlineData("(OM-2)", "(Ioana Marin)")]
    public void Show_PutsTheNameBack_AsTheUserHasIt_HoweverTheModelWroteTheAlias(string written, string shown)
    {
        var aliases = Of("Dan Ionescu", "Ioana Marin");
        aliases.Hide("dan ionescu, IOANA MARIN");

        aliases.Show(written).Should().Be(shown);
    }

    [Theory]
    [InlineData("Om-3 n-a făcut nimic")]
    [InlineData("Om-0")]
    [InlineData("Om-12")]
    [InlineData("Om-01")]
    [InlineData("Atom-1")]
    [InlineData("pom-1")]
    [InlineData("X-Om-1")]
    [InlineData("Om 1")]
    [InlineData("Om-")]
    public void Show_LeavesAsWritten_AnAliasThatWasNotGivenInThisRequest(string written)
    {
        var aliases = Of("Dan Ionescu", "Ioana Marin");
        aliases.Hide("Dan Ionescu, Ioana Marin");

        aliases.Show(written).Should().Be(written);
    }

    [Fact]
    public void WhatComesBack_HasTheNames_AsTheUsersHaveThem()
    {
        var aliases = Of("Dan Ionescu", "Ioana Marin");

        aliases.Show(aliases.Hide("dan  ionescu a preluat de la IOANA MARIN")).Should().Be("Dan Ionescu a preluat de la Ioana Marin");
    }

    [Fact]
    public void KnownLimit_ANameThatIsAlsoACommonWord_IsHiddenAsAWordToo_AndComesBackAsTheName()
    {
        var aliases = Of("Administrator");

        var hidden = aliases.Hide("Cere unui administrator acces la server.");

        hidden.Should().Be("Cere unui Om-1 acces la server.");
        aliases.Show(hidden).Should().Be("Cere unui Administrator acces la server.");
    }

    [Fact]
    public void KnownLimit_WhatAPersonWroteAsAnAlias_LeavesWithAnotherHyphen_SoItIsNobodysAlias_AndComesBackAsWritten()
    {
        var aliases = Of("Dan Ionescu");

        var hidden = aliases.Hide("Robotul Om-1 e la Dan Ionescu, iar om-7 e stricat.");

        hidden.Should().Be($"Robotul Om{OtherHyphen}1 e la Om-1, iar om{OtherHyphen}7 e stricat.");
        aliases.Show(hidden).Should().Be("Robotul Om-1 e la Dan Ionescu, iar om-7 e stricat.");
    }

    [Fact]
    public void HideJson_HidesTheNames_InEveryTextAndEveryFieldName_AndKeepsTheRestAsWritten()
    {
        var aliases = Of("Dan Ionescu", "Ioana Marin");
        var result = ToolJson.Write(new
        {
            person = "Dan Ionescu",
            total = 9,
            share = 0.75,
            late = false,
            by = (string?)null,
            byPerson = new[] { new { name = "Ioana Marin", count = 5 }, new { name = "Dan Ionescu", count = 4 } },
            tasks = new[] { new { key = "SUP-3", title = "Răspunsuri predefinite, cerute de Ioana Marin", assignees = _oneAssignee } },
        });

        var hidden = aliases.HideJson("""{"Dan Ionescu":1,""" + result[1..]);

        hidden.Should().Be(
            """{"Om-1":1,"person":"Om-1","total":9,"share":0.75,"late":false,"by":null,"by_person":[{"name":"Om-2","count":5},{"name":"Om-1","count":4}],"""
            + """ "tasks":[{"key":"SUP-3","title":"Răspunsuri predefinite, cerute de Om-2","assignees":["Om-1"]}]}"""[1..]);
    }

    [Fact]
    public void HideJson_WithNoNameInIt_GivesBackWhatTheToolWrote()
    {
        var result = ToolJson.Write(new { report = "completed", total = 49, note = "Perioada a pus-o aplicația: „ultimele 30 de zile”.", periods = new Dictionary<string, int> { ["2026-11-02"] = 10 } });

        Of("Dan Ionescu").HideJson(result).Should().Be(result);
    }

    [Fact]
    public void HideJson_FindsAName_ThatJsonWritesWithEscapes()
    {
        var aliases = Of(_namesWithEscapes);
        var result = ToolJson.Write(new { assignees = _namesWithEscapes });

        aliases.HideJson(result).Should().Be("""{"assignees":["Om-1","Om-2"]}""");
    }

    [Fact]
    public void ShowJson_PutsTheNamesBack_InTheArgumentsOfAToolCall()
    {
        var aliases = Of("Dan Ionescu", "Ioana Marin");
        aliases.Hide("Dan Ionescu, Ioana Marin");

        aliases.ShowJson("""{"report": "completed", "person": "Om-2", "from": "2026-11-17", "limit": 5}""")
            .Should().Be("""{"report":"completed","person":"Ioana Marin","from":"2026-11-17","limit":5}""");
    }

    [Fact]
    public void ShowJson_WithANameThatNeedsEscapes_StillGivesJson()
    {
        var aliases = Of("Dan \"Dănuț\" Ionescu");
        aliases.Hide("Dan \"Dănuț\" Ionescu");

        var shown = aliases.ShowJson("""{"person":"Om-1"}""");

        JsonSerializer.Deserialize<JsonElement>(shown).GetProperty("person").GetString().Should().Be("Dan \"Dănuț\" Ionescu");
    }

    [Fact]
    public void TheInstructions_ShowTheCodeAsTheModelGetsIt_AndTheirExampleComesBackAsAName()
    {
        var aliases = Of("Dan Ionescu");
        var alias = aliases.Hide("Dan Ionescu");

        ChatInstructions.For(new DateOnly(2026, 12, 1)).Should().Contain($"de exemplu {alias}.")
            .And.Contain($"„lui {alias}”", "an example in another form would teach the model a code it never gets");
        aliases.Show($"Task-ul e dat lui {alias}.").Should().Be("Task-ul e dat lui Dan Ionescu.");
    }

    [Fact]
    public void WhatIsNotJson_IsTakenAsAText()
    {
        var aliases = Of("Dan Ionescu");

        aliases.HideJson("{person: Dan Ionescu").Should().Be("{person: Om-1");
        aliases.ShowJson("{person: Om-1").Should().Be("{person: Dan Ionescu");
    }
}
