using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Attachments;
using Kanabol.Application.Features.Attachments.Commands.AddAttachment;
using Kanabol.Application.Features.Attachments.Commands.DeleteAttachment;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Search.Commands.SearchTasks;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Search;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.Extensions.DependencyInjection;
using static Kanabol.Application.Tests.Features.Search.TestFiles;

namespace Kanabol.Application.Tests.Features.Search;

/// <summary>
/// SPEC section 26.6: with Embeddings:FilesEnabled, a task is found by a chunk of its file, once, at its nearest
/// text, and the search says which file, never its text. Off, the chunks made while it was on find nothing; a
/// deleted file finds nothing either. On a real PostgreSQL, with the files read by the worker through the real
/// FileText, against the fake model, whose vectors the tests give.
/// </summary>
public sealed class SearchFilesTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Question = "unde sunt copiile";
    private const string Chunk = "Copiile de siguranță sunt la Frankfurt.";

    private static readonly float[] _east = [1f, 0f];
    private static readonly float[] _north = [0f, 1f];

    private readonly FakeEmbeddingModel _model = new();

    /// <summary>Read when the options are first asked for, in the test's first run: a test turns it off before that.</summary>
    private bool _filesEnabled = true;

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.FilesEnabled = _filesEnabled;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        });
        services.AddSingleton<IEmbeddingModel>(_model);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _model.Give(Question, _east).Give(Chunk, _east).Give("Planul de recuperare", _north);
    }

    private async Task<FoundTasksDto> Search()
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<SearchTasksCommand, FoundTasksDto>>()
            .Handle(new SearchTasksCommand(Question, null, null, null, null, false, SearchTasksCommand.DefaultLimit), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task Embed()
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
    }

    /// <summary>A task whose own title is far from the question, with a file whose text is the question's meaning.</summary>
    private async Task<(TaskItemDto Task, AttachmentDto File)> APlanWithItsFile()
    {
        var owner = await CreateUser();
        var project = await CreateProject(builder => builder.OwnedBy(owner));
        SignIn(owner);
        var task = await Create(NewTask(project, "Planul de recuperare"));
        task.IsSuccess.Should().BeTrue(task.IsFailure ? task.Error.ToString() : "");
        await using var content = new MemoryStream(Utf8(Chunk));
        var file = await Handle<AddAttachmentCommand, AttachmentDto>(new AddAttachmentCommand(task.Value.Id, "plan-copii.txt", content.Length, content));
        file.IsSuccess.Should().BeTrue(file.IsFailure ? file.Error.ToString() : "");
        return (task.Value, file.Value);
    }

    [Fact]
    public async Task Handle_FindsATaskByAChunkOfItsFile_SayingWhichFile_WithoutItsText()
    {
        var (task, _) = await APlanWithItsFile();
        await Embed();

        var found = await Search();

        var first = found.Tasks.Should().ContainSingle().Subject;
        first.Id.Should().Be(task.Id);
        first.Distance.Should().BeApproximately(0, 1e-6, "the chunk is the question's meaning");
        first.FoundIn.Should().Be(new FoundInDto(EmbeddingSource.File, null, null, "plan-copii.txt"));
        Logs.Entries.Should().Contain(entry => entry.Message.StartsWith("The search found 1 tasks, 0 of them by a comment and 1 by a file", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Handle_WithTheFilesOff_TheChunksMadeBeforeFindNothing()
    {
        _filesEnabled = false;
        var (task, file) = await APlanWithItsFile();
        await Embed();
        await using (var db = Postgres.CreateContext())
        {
            db.TaskEmbeddings.Add(TaskEmbedding.OfFile(task.Id, file.Id, 0, Chunk, _east, FakeEmbeddingModel.DefaultName, Now));
            db.AttachmentTexts.Add(new AttachmentText(file.Id, AttachmentTextState.Read, 1, false, Now));
            await db.SaveChangesAsync();
        }

        var found = await Search();

        var only = found.Tasks.Should().ContainSingle().Subject;
        only.FoundIn.Should().BeNull("only its own title finds it, far from the question");
        only.Distance.Should().BeApproximately(1, 1e-6);
    }

    [Fact]
    public async Task Handle_ADeletedFile_NoLongerFindsItsTask()
    {
        var (_, file) = await APlanWithItsFile();
        await Embed();
        (await Handle<DeleteAttachmentCommand, Unit>(new DeleteAttachmentCommand(file.Id))).IsSuccess.Should().BeTrue();

        var found = await Search();

        found.Tasks.Should().ContainSingle().Which.FoundIn.Should().BeNull();
    }
}
