using System.Text;
using Kanabol.Application.Features.Search;

namespace Kanabol.Application.Tests.Features.Search;

/// <summary>
/// SPEC section 26.4: a file's text in chunks of at most 500 characters, each ending where a paragraph does, else a
/// sentence, else a word, in the second half of its room, and the next one starting about 100 characters before,
/// at a word, so a sentence at the edge is whole in one of them.
/// </summary>
public sealed class FileChunksTests
{
    /// <summary>Sentences of short words, numbered, so each one is told apart from the others.</summary>
    private static string Sentences(int count, string separator = " ") =>
        string.Join(separator, Enumerable.Range(1, count).Select(number => $"Propoziția numărul {number} are câteva cuvinte scurte."));

    /// <summary>How many characters the end of one chunk has in common with the start of the next.</summary>
    private static int Shared(string first, string next)
    {
        for (var length = Math.Min(first.Length, next.Length); length > 0; length--)
        {
            if (first.EndsWith(next[..length], StringComparison.Ordinal))
            {
                return length;
            }
        }

        return 0;
    }

    [Fact]
    public void Split_AShortText_IsOneChunk_WithoutTheWhiteSpaceAround() =>
        FileChunks.Split("  \n Copiile sunt la Frankfurt.  \n").Should().Equal("Copiile sunt la Frankfurt.");

    [Theory]
    [InlineData("")]
    [InlineData(" \n\n\t ")]
    public void Split_NoText_GivesNoChunk(string text) => FileChunks.Split(text).Should().BeEmpty();

    [Fact]
    public void Split_ALongText_HasChunksOfAt500Characters_ThatHoldEverySentence()
    {
        var text = Sentences(60);

        var chunks = FileChunks.Split(text);

        chunks.Should().HaveCountGreaterThan(5).And.AllSatisfy(chunk => chunk.Length.Should().BeInRange(1, FileChunks.Size));
        for (var number = 1; number <= 60; number++)
        {
            var sentence = $"Propoziția numărul {number} are câteva cuvinte scurte.";
            chunks.Should().Contain(chunk => chunk.Contains(sentence, StringComparison.Ordinal), "sentence {0} is whole in a chunk", number);
        }
    }

    [Fact]
    public void Split_ChunksOfSentences_EndWithASentence_AndShareAbout100CharactersWithTheNext()
    {
        var text = Sentences(40);

        var chunks = FileChunks.Split(text);

        chunks.SkipLast(1).Should().AllSatisfy(chunk => chunk.Should().EndWith("scurte."));
        for (var i = 0; i + 1 < chunks.Count; i++)
        {
            Shared(chunks[i], chunks[i + 1]).Should().BeInRange(80, FileChunks.Overlap, "chunks {0} and {1} overlap", i, i + 1);
            text.Should().Contain(" " + chunks[i + 1], "chunk {0} starts at a word", i + 1);
        }
    }

    [Fact]
    public void Split_AParagraphInTheSecondHalf_EndsTheChunk()
    {
        var first = Sentences(6);
        var second = Sentences(8);
        first.Length.Should().BeInRange(FileChunks.Size / 2, FileChunks.Size - 2);

        var chunks = FileChunks.Split(first + "\n\n" + second);

        chunks[0].Should().Be(first);
    }

    [Fact]
    public void Split_AParagraphInTheFirstHalf_DoesntEndTheChunk()
    {
        var text = "Un titlu scurt\n\n" + Sentences(20);

        var chunks = FileChunks.Split(text);

        chunks[0].Should().StartWith("Un titlu scurt\n\nPropoziția numărul 1 ");
        chunks[0].Length.Should().BeGreaterThan(FileChunks.Size / 2);
    }

    [Fact]
    public void Split_WordsWithoutSentences_EndBetweenTwoWords()
    {
        var words = Enumerable.Range(1, 200).Select(number => $"cuvânt{number}").ToList();

        var chunks = FileChunks.Split(string.Join(' ', words));

        chunks.Should().HaveCountGreaterThan(1);
        chunks.SelectMany(chunk => chunk.Split(' ')).Should().OnlyContain(word => words.Contains(word), "no word is cut");
        chunks[^1].Should().EndWith("cuvânt200");
    }

    [Fact]
    public void Split_AWordLongerThanAChunk_IsCutAtTheChunksEnd()
    {
        var word = new string('a', 1200);

        var chunks = FileChunks.Split(word);

        chunks.Select(chunk => chunk.Length).Should().Equal(500, 500, 200);
        string.Concat(chunks).Should().Be(word);
    }

    [Fact]
    public void Split_ParagraphsShorterThanAChunk_EndEveryChunk()
    {
        var text = new StringBuilder();
        for (var paragraph = 0; paragraph < 50; paragraph++)
        {
            text.Append(Sentences(4)).Append("\n\n");
        }

        var whole = text.ToString();

        var chunks = FileChunks.Split(whole);

        chunks.SkipLast(1).Should().AllSatisfy(chunk => whole.Should().Contain(chunk + "\n\n", "a chunk ends with a paragraph"));
        chunks[^1].Should().EndWith(Sentences(4));
    }
}
