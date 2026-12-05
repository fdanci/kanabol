using System.Reflection;
using NetArchTest.Rules;

namespace Kanabol.Api.Tests.Architecture;

/// <summary>The dependency rule from SPEC section 4.1: dependencies only point inward.</summary>
public sealed class ArchitectureTests
{
    private const string EntityFramework = "Microsoft.EntityFrameworkCore";
    private const string Pgvector = "Pgvector";
    private const string Application = "Kanabol.Application";
    private const string Infrastructure = "Kanabol.Infrastructure";
    private const string Api = "Kanabol.Api";

    private static readonly Assembly _domain = typeof(Domain.Common.Entity).Assembly;
    private static readonly Assembly _application = typeof(Application.DependencyInjection).Assembly;
    private static readonly Assembly _infrastructure = typeof(Infrastructure.DependencyInjection).Assembly;

    [Fact]
    public void Domain_WhenInspected_DoesNotDependOnEntityFramework() =>
        ShouldNotDependOn(_domain, EntityFramework);

    // A vector is a plain list of numbers in the domain; only the EF configuration knows pgvector (SPEC section 19.2).
    [Fact]
    public void Domain_WhenInspected_DoesNotDependOnPgvector() =>
        ShouldNotDependOn(_domain, Pgvector);

    [Fact]
    public void Domain_WhenInspected_DoesNotDependOnOuterLayers() =>
        ShouldNotDependOn(_domain, Application, Infrastructure, Api);

    [Fact]
    public void Application_WhenInspected_DoesNotDependOnOuterLayers() =>
        ShouldNotDependOn(_application, Infrastructure, Api);

    // The models are behind IEmbeddingModel: Azure, a local model or a fake one, and Application knows none (SPEC section 19.3).
    [Fact]
    public void Application_WhenInspected_DoesNotDependOnAzureOrOpenAi() =>
        ShouldNotDependOn(_application, "Azure", "OpenAI");

    // The chat model is behind IChatModel: the Claude API or a fake one, and Application knows neither (SPEC section 20.6).
    [Fact]
    public void Application_WhenInspected_DoesNotDependOnAnthropic() =>
        ShouldNotDependOn(_application, "Anthropic");

    // The text of a file comes through IFileText: PdfPig is Infrastructure's, and Application knows it not (SPEC section 26.4).
    [Fact]
    public void Application_WhenInspected_DoesNotDependOnPdfPig() =>
        ShouldNotDependOn(_application, "UglyToad");

    [Fact]
    public void Infrastructure_WhenInspected_DoesNotDependOnApi() =>
        ShouldNotDependOn(_infrastructure, Api);

    private static void ShouldNotDependOn(Assembly assembly, params string[] dependencies)
    {
        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(dependencies).GetResult();

        result.IsSuccessful.Should().BeTrue(
            "these types break the dependency rule: {0}",
            string.Join(", ", result.FailingTypeNames ?? []));
    }
}
