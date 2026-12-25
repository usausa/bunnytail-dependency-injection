namespace BunnyTail.DependencyInjection.Tests;

using System.Text;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Generator;

using Microsoft.Extensions.DependencyInjection;

using SourceGenerateHelper.Testing;

internal static class GeneratorTestHelper
{
    public static GeneratorTestRunner CreateRunner() =>
        GeneratorTestRunner.For<DependencyInjectionGenerator>()
            .WithAssemblyName("BunnyTail.DependencyInjection.Tests")
            .WithReference(typeof(SingletonAttribute).Assembly)
            .WithReference(typeof(IServiceCollection).Assembly);

    public static GeneratorTestRunner CreateRunner(string ignoreInterface) =>
        CreateRunner().WithGlobalOption("build_property._DependencyInjectionIgnoreInterface", Convert.ToBase64String(Encoding.UTF8.GetBytes(ignoreInterface)));

    // The GeneratedComponents generated for the default assembly name conflicts with that of this test assembly (CS0436)
    public static IReadOnlyList<string> GetProblemIds(string source) =>
        [.. CreateRunner().WithAssemblyName("Demo").GetProblems(source).Select(static x => x.Id)];

    public static GeneratorTestResult RunWithLibrary(string library, string source, bool isProject = false)
    {
        var compiled = new GeneratorTestRunner().WithAssemblyName("Library").Run(library);
        return CreateRunner()
            .WithAssemblyName("Demo")
            .WithReference(isProject ? compiled.OutputCompilation.ToMetadataReference() : compiled.CreateReference())
            .Run(source);
    }

    public static IncrementalRunResult RunIncremental(string source, string addedSource) =>
        CreateRunner().WithTracking().RunIncremental(source, addedSource);

    public static IncrementalRunResult RunIncrementalEdit(string source, string editedSource) =>
        CreateRunner().WithTracking().RunIncrementalEdit(source, editedSource);
}
