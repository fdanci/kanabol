using System.IO.Compression;
using System.Text;
using Kanabol.Application.Abstractions;
using Kanabol.Domain.Search;
using Kanabol.Domain.Tasks;
using Kanabol.Infrastructure.Search;
using static Kanabol.Application.Tests.Features.Search.TestFiles;

namespace Kanabol.Application.Tests.Features.Search;

/// <summary>
/// SPEC section 26.4: the text of txt and md as UTF-8, of docx from word/document.xml, of pdf from its pages. Every
/// file is made here: one of each kind, an empty one, a pdf without text, as a scan, broken ones, one too large and
/// one too slow. A file that can't be read is Unreadable, with why in words that hold nothing of the file.
/// </summary>
public sealed class FileTextTests
{
    private readonly FileText _reader = new(FileText.TimeLimit);

    private Task<TextOfFile> Read(byte[] content, string fileName, int maxCharacters = 10_000) =>
        _reader.ReadAsync(new MemoryStream(content), fileName, maxCharacters, CancellationToken.None);

    [Fact]
    public async Task ReadAsync_ATxtFile_GivesItsText_AsUtf8_WithItsLinesTidied()
    {
        var read = await Read(Utf8("Copiile de siguranță sunt la Frankfurt.  \r\n\r\n\r\n\r\nSe verifică\u0007 lunar.\r\n"), "Notă.TXT");

        read.Should().Be(TextOfFile.Read("Copiile de siguranță sunt la Frankfurt.\n\nSe verifică lunar.", isCut: false));
    }

    [Fact]
    public async Task ReadAsync_AnMdFile_WithAByteOrderMark_GivesItsTextWithoutTheMark()
    {
        var read = await Read([.. Encoding.UTF8.GetPreamble(), .. Utf8("# Procedura\n\nTura de sâmbătă: Ana.")], "procedura.md");

        read.Text.Should().Be("# Procedura\n\nTura de sâmbătă: Ana.");
    }

    [Fact]
    public async Task ReadAsync_ADocx_GivesItsParagraphs_WithoutDeletedTextOrFieldCodes()
    {
        var body = """
            <w:p><w:r><w:t>Exportul pentru Saga </w:t></w:r><w:r><w:t xml:space="preserve">se trimite </w:t></w:r><w:r><w:delText>în UTF-8</w:delText><w:t>în 1250.</w:t></w:r></w:p>
            <w:p><w:r><w:instrText>PAGE</w:instrText><w:t>Coloana</w:t><w:tab/><w:t>Valoarea</w:t><w:br/><w:t>Rândul doi</w:t></w:r></w:p>
            <w:p/>
            """;

        var read = await Read(Docx(body), "Contract.DOCX");

        read.State.Should().Be(AttachmentTextState.Read);
        read.Text.Should().Be("Exportul pentru Saga se trimite în 1250.\n\nColoana\tValoarea\nRândul doi");
    }

    [Fact]
    public async Task ReadAsync_APdf_GivesTheTextOfEveryPage_InOrder()
    {
        var read = await Read(Pdf("The backups are kept in Frankfurt.", "They are tested every quarter."), "plan.pdf");

        read.State.Should().Be(AttachmentTextState.Read);
        read.Text.Should().Contain("The backups are kept in Frankfurt.").And.Contain("They are tested every quarter.");
        read.Text.IndexOf("Frankfurt", StringComparison.Ordinal).Should().BeLessThan(read.Text.IndexOf("quarter", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadAsync_APdfWithoutText_AsAScan_IsNoText() =>
        (await Read(Pdf("", ""), "scanat.pdf")).Should().Be(TextOfFile.NoText);

    [Theory]
    [InlineData("gol.txt", "")]
    [InlineData("spatii.md", " \r\n\t\r\n ")]
    public async Task ReadAsync_AFileWithOnlyWhiteSpace_IsNoText(string fileName, string content) =>
        (await Read(Utf8(content), fileName)).Should().Be(TextOfFile.NoText);

    [Fact]
    public async Task ReadAsync_ADocxWithEmptyParagraphs_IsNoText() =>
        (await Read(Docx("<w:p/><w:p><w:r><w:t></w:t></w:r></w:p>"), "gol.docx")).Should().Be(TextOfFile.NoText);

    [Theory]
    [InlineData("stricat.pdf", "pdf")]
    [InlineData("stricat.docx", "docx")]
    public async Task ReadAsync_ABrokenFile_IsUnreadable_SayingWhyWithoutItsContent(string fileName, string kind)
    {
        const string Content = "%PDF-1.7 nu e de fapt nimic aici, secretul clientului";

        var read = await Read(Utf8(Content), fileName);

        read.State.Should().Be(AttachmentTextState.Unreadable);
        read.Text.Should().BeEmpty();
        read.Problem.Should().Contain($"doesn't open as a {kind} file").And.NotContain("secretul");
    }

    [Fact]
    public async Task ReadAsync_ADocxWithoutItsDocument_IsUnreadable() =>
        (await Read(Docx("<w:p><w:r><w:t>Altundeva</w:t></w:r></w:p>", entry: "word/other.xml"), "fara.docx"))
            .Should().Be(TextOfFile.Unreadable("it has no word/document.xml"));

    [Fact]
    public async Task ReadAsync_ADocxWithBrokenXml_IsUnreadable() =>
        (await Read(Docx("<w:p><w:r><w:t>Neînchis</w:r></w:p>"), "rupt.docx")).State.Should().Be(AttachmentTextState.Unreadable);

    // A docx is a zip: a few kilobytes can unzip into hundreds of megabytes.
    [Fact]
    public async Task ReadAsync_ADocxWhoseDocumentUnzipsOver50Mb_IsUnreadable()
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using var entry = zip.CreateEntry("word/document.xml", CompressionLevel.Fastest).Open();
            var spaces = new byte[1024 * 1024];
            Array.Fill(spaces, (byte)' ');
            for (var megabyte = 0; megabyte <= 50; megabyte++)
            {
                await entry.WriteAsync(spaces);
            }
        }

        file.Length.Should().BeLessThan(1024 * 1024, "the zip itself is small");

        var read = await Read(file.ToArray(), "bomba.docx");

        read.Should().Be(TextOfFile.Unreadable("its word/document.xml is over 50 MB unzipped"));
    }

    [Fact]
    public async Task ReadAsync_AFileOverTheLargestUpload_IsUnreadable()
    {
        var read = await Read(new byte[Attachment.MaxSize + 1], "mare.txt");

        read.Should().Be(TextOfFile.Unreadable("it is over 25 MB"));
    }

    [Fact]
    public async Task ReadAsync_PastTheCharactersAsked_KeepsTheStart_AndSaysItIsCut()
    {
        var text = string.Concat(Enumerable.Repeat("Un rând de text. ", 100));

        var read = await Read(Utf8(text), "lung.txt", maxCharacters: 300);

        read.State.Should().Be(AttachmentTextState.Read);
        read.IsCut.Should().BeTrue();
        text.Should().StartWith(read.Text);
        read.Text.Length.Should().BeLessThanOrEqualTo(300);
    }

    [Fact]
    public async Task ReadAsync_AReadingOverTheTimeLimit_IsUnreadable()
    {
        var reader = new FileText(TimeSpan.FromMilliseconds(200));

        var read = await reader.ReadAsync(new NeverEndingStream(), "lent.txt", 1000, CancellationToken.None);

        read.State.Should().Be(AttachmentTextState.Unreadable);
        read.Problem.Should().StartWith("its reading took over");
    }

    [Fact]
    public async Task ReadAsync_WhenTheCallerStops_Throws()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var reading = () => _reader.ReadAsync(new NeverEndingStream(), "lent.txt", 1000, stop.Token);

        await reading.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData("poza.png")]
    [InlineData("tabel.xlsx")]
    [InlineData("fara-extensie")]
    public async Task ReadAsync_AKindWhoseTextIsntRead_IsRefused(string fileName)
    {
        var reading = () => Read(Utf8("text"), fileName);

        await reading.Should().ThrowAsync<ArgumentException>();
    }

    /// <summary>A file whose bytes never come, as a disk that hangs: each read waits until it's stopped.</summary>
    private sealed class NeverEndingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
