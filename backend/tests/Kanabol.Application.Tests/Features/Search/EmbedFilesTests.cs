using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Attachments;
using Kanabol.Application.Features.Attachments.Commands.AddAttachment;
using Kanabol.Application.Features.Attachments.Commands.DeleteAttachment;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Search;
using Kanabol.Infrastructure.Configuration;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Kanabol.Application.Tests.Features.Search.TestFiles;

namespace Kanabol.Application.Tests.Features.Search;

/// <summary>
/// SPEC section 26.4: with Embeddings:FilesEnabled, the vectorization reads each txt, md, pdf and docx file once,
/// through the real FileText and LocalFileStorage, cuts its text into chunks and saves them with the file's row in
/// attachment_texts, or only the row for a file without text or that can't be read. A file longer than
/// Embeddings:MaxFileChunks keeps its start. Chunks another model made are made again from their text. A failed
/// call keeps nothing of its file, which is read again at the next run. Off, no file is read and no chunk made
/// again. A deleted file takes its chunks and its row with it. The logs name files by id only.
/// </summary>
public sealed class EmbedFilesTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const int MaxChunks = 3;

    private readonly FakeEmbeddingModel _model = new();

    /// <summary>Read when the options are first asked for, in the test's first run: a test turns it off before that.</summary>
    private bool _filesEnabled = true;

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.FilesEnabled = _filesEnabled;
            options.MaxFileChunks = MaxChunks;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        });
        services.Configure<StorageOptions>(options => options.AllowedExtensions = "txt,md,pdf,docx,png");
        services.AddSingleton<IEmbeddingModel>(_model);
    }

    /// <summary>As the worker runs it: in a scope of its own, nobody signed in.</summary>
    private async Task<Result<EmbeddedTasks>> Run(int batchSize = 64)
    {
        CurrentUser.IsAuthenticated.Returns(false);
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(batchSize), CancellationToken.None);
    }

    private async Task<EmbeddedTasks> Embed(int batchSize = 64)
    {
        var result = await Run(batchSize);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task<TaskItemDto> ATask()
    {
        var owner = await CreateUser();
        var project = await CreateProject(builder => builder.OwnedBy(owner));
        SignIn(owner);
        var task = await Create(NewTask(project, "Planul de recuperare"));
        task.IsSuccess.Should().BeTrue(task.IsFailure ? task.Error.ToString() : "");
        return task.Value;
    }

    private async Task<AttachmentDto> Attach(TaskItemDto task, string fileName, byte[] content)
    {
        CurrentUser.IsAuthenticated.Returns(true);
        await using var stream = new MemoryStream(content);
        var result = await Handle<AddAttachmentCommand, AttachmentDto>(new AddAttachmentCommand(task.Id, fileName, stream.Length, stream));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task<List<TaskEmbedding>> Chunks()
    {
        await using var db = Postgres.CreateContext();
        return await db.TaskEmbeddings.Where(row => row.Source == EmbeddingSource.File)
            .OrderBy(row => row.AttachmentId).ThenBy(row => row.Chunk).ToListAsync();
    }

    private async Task<List<AttachmentText>> Texts()
    {
        await using var db = Postgres.CreateContext();
        return await db.AttachmentTexts.ToListAsync();
    }

    /// <summary>A long text, more chunks than MaxChunks.</summary>
    private static string Long(string word) =>
        string.Join(' ', Enumerable.Range(1, 80).Select(number => $"Pasul {number} al planului despre {word} se face cu grijă."));

    [Fact]
    public async Task Handle_AFileOfEachKind_IsReadOnce_ItsChunksVectorized_WithItsRow_AndAnImageIsLeftOut()
    {
        var task = await ATask();
        var txt = await Attach(task, "Copii.TXT", Utf8("Copiile de siguranță sunt la Frankfurt."));
        var md = await Attach(task, "tura.md", Utf8("# Tura\n\nSâmbăta lucrează Ana."));
        var docx = await Attach(task, "export.docx", DocxOf("Exportul pentru Saga", "se trimite în 1250."));
        var pdf = await Attach(task, "plan.pdf", Pdf("The backups are kept in Frankfurt."));
        var png = await Attach(task, "poza.png", [137, 80, 78, 71]);

        var done = await Embed();

        var chunks = await Chunks();
        chunks.Should().HaveCount(4).And.AllSatisfy(row =>
        {
            row.TaskId.Should().Be(task.Id);
            row.Chunk.Should().Be(0);
            row.Model.Should().Be(FakeEmbeddingModel.DefaultName);
            row.Embedding.Should().Equal(_model.VectorOf(row.Content));
            row.CommentId.Should().BeNull();
        });
        chunks.ToDictionary(row => row.AttachmentId!.Value, row => row.Content).Should().BeEquivalentTo(new Dictionary<Guid, string>
        {
            [txt.Id] = "Copiile de siguranță sunt la Frankfurt.",
            [md.Id] = "# Tura\n\nSâmbăta lucrează Ana.",
            [docx.Id] = "Exportul pentru Saga\n\nse trimite în 1250.",
            [pdf.Id] = "The backups are kept in Frankfurt.",
        });
        (await Texts()).Should().HaveCount(4).And.AllSatisfy(text =>
        {
            text.State.Should().Be(AttachmentTextState.Read);
            text.Chunks.Should().Be(1);
            text.IsCut.Should().BeFalse();
            text.ReadAt.Should().Be(Now);
        });
        (await Texts()).Should().NotContain(text => text.AttachmentId == png.Id);
        done.Should().BeEquivalentTo(new { Tasks = 1, Chunks = 4, Files = 4, Vectors = 5 });

        var again = await Embed();

        again.Should().Be(EmbeddedTasks.Nothing);
    }

    [Fact]
    public async Task Handle_AFileWithoutText_AndABrokenOne_GetOnlyTheirRow_AndTheLogNamesThemById()
    {
        var task = await ATask();
        var scan = await Attach(task, "scanat-confidential.pdf", Pdf(""));
        var broken = await Attach(task, "stricat-confidential.docx", Utf8("nu e un zip"));

        var done = await Embed();

        (await Chunks()).Should().BeEmpty();
        var texts = await Texts();
        texts.Single(text => text.AttachmentId == scan.Id).State.Should().Be(AttachmentTextState.NoText);
        texts.Single(text => text.AttachmentId == broken.Id).State.Should().Be(AttachmentTextState.Unreadable);
        texts.Should().AllSatisfy(text => text.Chunks.Should().Be(0));
        done.Should().BeEquivalentTo(new { Chunks = 0, Files = 2 });
        Logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Information
            && entry.Message.Contains($"The file {scan.Id} has no text", StringComparison.Ordinal));
        Logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains($"The file {broken.Id} can't be read, it doesn't open as a docx file", StringComparison.Ordinal));
        Logs.Entries.Should().NotContain(entry => entry.Message.Contains("confidential", StringComparison.Ordinal)
            || entry.Message.Contains("nu e un zip", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Handle_AFileLongerThanItsChunks_KeepsItsStart_InBatches_AndTheLogSaysSo()
    {
        var task = await ATask();
        var text = Long("serverele pierdute");
        var file = await Attach(task, "plan-lung.txt", Utf8(text));

        var done = await Embed(batchSize: 2);

        var chunks = await Chunks();
        chunks.Select(row => row.Chunk).Should().Equal(0, 1, 2);
        chunks.Select(row => row.Content).Should().Equal(FileChunks.Split(text).Take(MaxChunks));
        (await Texts()).Should().ContainSingle().Which.Should().BeEquivalentTo(new { State = AttachmentTextState.Read, Chunks = 3, IsCut = true });
        _model.Calls.Select(call => call.Count).Should().Equal(1, 2, 1);
        done.Should().BeEquivalentTo(new { Tasks = 1, Chunks = 3, Files = 1, Batches = 3 });
        Logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains($"The file {file.Id} is longer than 3 chunks", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Handle_WhenTheModelFailsOnAFile_KeepsNothingOfIt_AndTheNextRunReadsItAgain()
    {
        var task = await ATask();
        await Attach(task, "plan.txt", Utf8(Long("copiile de siguranță")));
        _model.Fail(afterCalls: 2);

        var failed = await Run(batchSize: 2);

        failed.IsFailure.Should().BeTrue();
        failed.Error.Should().Be(EmbeddingErrors.ModelFailed);
        (await Chunks()).Should().BeEmpty();
        (await Texts()).Should().BeEmpty();

        _model.Recover();
        var done = await Embed(batchSize: 2);

        (await Chunks()).Should().HaveCount(MaxChunks);
        (await Texts()).Should().ContainSingle();
        done.Should().BeEquivalentTo(new { Tasks = 0, Chunks = 3, Files = 1 });
    }

    [Fact]
    public async Task Handle_ChunksOfAnotherModel_AreMadeAgain_FromTheirText_WithoutReadingTheFile()
    {
        var task = await ATask();
        var file = await Attach(task, "plan.txt", Utf8("Copiile sunt la Frankfurt."));
        await using (var db = Postgres.CreateContext())
        {
            db.TaskEmbeddings.Add(TaskEmbedding.OfFile(task.Id, file.Id, 0, "Textul de atunci al bucății.", [1f, 2f], "old-model", Now.AddDays(-1)));
            db.AttachmentTexts.Add(new AttachmentText(file.Id, AttachmentTextState.Read, 1, false, Now.AddDays(-1)));
            await db.SaveChangesAsync();
        }

        var done = await Embed();

        var row = (await Chunks()).Should().ContainSingle().Subject;
        row.Content.Should().Be("Textul de atunci al bucății.", "the chunk is made again from its row, not from the file");
        row.Model.Should().Be(FakeEmbeddingModel.DefaultName);
        row.Embedding.Should().Equal(_model.VectorOf("Textul de atunci al bucății."));
        done.Should().BeEquivalentTo(new { Chunks = 1, Files = 0 });
    }

    [Fact]
    public async Task Handle_WithTheFilesOff_ReadsNoFile_AndMakesNoChunkAgain()
    {
        _filesEnabled = false;
        var task = await ATask();
        await Attach(task, "nou.txt", Utf8("Un fișier nou."));
        var old = await Attach(task, "vechi.txt", Utf8("Un fișier citit cândva."));
        await using (var db = Postgres.CreateContext())
        {
            db.TaskEmbeddings.Add(TaskEmbedding.OfFile(task.Id, old.Id, 0, "Un fișier citit cândva.", [1f, 2f], "old-model", Now.AddDays(-1)));
            db.AttachmentTexts.Add(new AttachmentText(old.Id, AttachmentTextState.Read, 1, false, Now.AddDays(-1)));
            await db.SaveChangesAsync();
        }

        var done = await Embed();

        done.Should().BeEquivalentTo(new { Tasks = 1, Chunks = 0, Files = 0 });
        _model.Calls.SelectMany(call => call).Should().Equal("Planul de recuperare");
        (await Chunks()).Should().ContainSingle().Which.Model.Should().Be("old-model");
        (await Texts()).Should().ContainSingle();
    }

    [Fact]
    public async Task DeletingAFile_TakesItsChunksAndItsRow()
    {
        var task = await ATask();
        var kept = await Attach(task, "ramane.txt", Utf8("Rămâne în căutare."));
        var deleted = await Attach(task, "pleaca.txt", Utf8("Pleacă din căutare."));
        await Embed();

        CurrentUser.IsAuthenticated.Returns(true);
        var result = await Handle<DeleteAttachmentCommand, Unit>(new DeleteAttachmentCommand(deleted.Id));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        (await Chunks()).Should().ContainSingle().Which.AttachmentId.Should().Be(kept.Id);
        (await Texts()).Should().ContainSingle().Which.AttachmentId.Should().Be(kept.Id);
    }

    [Fact]
    public async Task Handle_AFileGoneFromTheStorage_IsUnreadable()
    {
        var task = await ATask();
        var file = await Attach(task, "disparut.txt", Utf8("Nu mai e pe disc."));
        foreach (var path in Directory.GetFiles(StorageRoot, "*", SearchOption.AllDirectories))
        {
            File.Delete(path);
        }

        await Embed();

        (await Texts()).Should().ContainSingle().Which.State.Should().Be(AttachmentTextState.Unreadable);
        Logs.Entries.Should().Contain(entry => entry.Message.Contains($"The file {file.Id} can't be read, it isn't in the storage", StringComparison.Ordinal));
    }
}
