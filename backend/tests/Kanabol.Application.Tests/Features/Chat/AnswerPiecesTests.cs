using Kanabol.Application.Features.Chat;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 28.6: the pieces of an answer reach the asker with the names, as ChatAliases.Show puts them in the
/// whole text, wherever the model's pieces are cut, an alias cut in two included.
/// </summary>
public sealed class AnswerPiecesTests
{
    // Om-1 is Maria Stan and Om-2 Dan Ionescu; Om-12 was never given, XOm-1 is part of a longer word, and Om‑2 with
    // the other hyphen is what a person wrote, set apart on its way to the model.
    private const string Written = "Om-1 și om-2 lucrează; Om-12 nu e dat, XOm-1 nici, Om‑2 e scris de om. Bravo, Om-2";

    private static ChatAliases Aliases()
    {
        var aliases = new ChatAliases(["Maria Stan", "Dan Ionescu"]);
        aliases.Hide("Maria Stan și Dan Ionescu");
        return aliases;
    }

    [Fact]
    public void Add_InTwoPieces_AddsUpToTheWholeTextShown_WhereverItIsCut()
    {
        var aliases = Aliases();
        var whole = aliases.Show(Written);

        for (var cut = 0; cut <= Written.Length; cut++)
        {
            var pieces = new AnswerPieces(aliases);
            var given = pieces.Add(Written[..cut]) + pieces.Add(Written[cut..]) + pieces.Flush();
            given.Should().Be(whole, $"cut at {cut}");
        }
    }

    [Fact]
    public void Add_OneCharacterAtATime_AddsUpToTheWholeTextShown()
    {
        var aliases = Aliases();
        var pieces = new AnswerPieces(aliases);

        var given = string.Concat(Written.Select(character => pieces.Add(character.ToString()))) + pieces.Flush();

        given.Should().Be(aliases.Show(Written));
        given.Should().Contain("Maria Stan").And.Contain("Dan Ionescu").And.Contain("Om-12").And.Contain("XOm-1");
    }

    [Fact]
    public void Add_AnAliasCutInTwo_WaitsForTheRest_AndComesAsTheName()
    {
        var pieces = new AnswerPieces(Aliases());

        pieces.Add("Da, O").Should().Be("Da, ");
        pieces.Add("m-1 a lucrat").Should().Be("Maria Stan a lucrat");
    }

    [Fact]
    public void Flush_GivesWhatWaited_AtTheEnd()
    {
        var pieces = new AnswerPieces(Aliases());

        pieces.Add("cu Om-").Should().Be("cu ");
        pieces.Add("2").Should().BeEmpty("Om-2 may still be Om-21");
        pieces.Flush().Should().Be("Dan Ionescu");
        pieces.Flush().Should().BeEmpty();
    }

    [Fact]
    public void Clear_StartsAgain_WithoutWhatWaitedOrTheCharacterBefore()
    {
        var pieces = new AnswerPieces(Aliases());
        pieces.Add("Caut X").Should().Be("Caut X");
        pieces.Add("O").Should().BeEmpty();

        pieces.Clear();

        (pieces.Add("Om-1 a lucrat") + pieces.Flush()).Should().Be("Maria Stan a lucrat", "the X before is gone with what was cleared");
    }
}
