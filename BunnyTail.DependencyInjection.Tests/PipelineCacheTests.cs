namespace BunnyTail.DependencyInjection.Tests;

using SourceGenerateHelper.Testing;

public sealed class PipelineCacheTests
{
    private const string Source =
        """
        using BunnyTail.DependencyInjection;

        namespace Demo;

        [Singleton]
        public sealed class CachedComponent;
        """;

    private const string UnrelatedSource =
        """
        // unrelated edit
        """;

    private const string AddedTargetSource =
        """
        using BunnyTail.DependencyInjection;

        namespace Demo;

        [Transient]
        public sealed class AddedComponent;
        """;

    private static string CreateSource(string declaration) =>
        $$"""
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;

        {{declaration}}

        public interface IService;

        [Singleton]
        public sealed class Component;
        """;

    private static IncrementalRunResult RunIncremental(string addedSource) =>
        GeneratorTestHelper.RunIncremental(Source, addedSource);

    // ------------------------------------------------------------
    // Cache
    // ------------------------------------------------------------

    [Fact]
    public void UnrelatedEditKeepsModelCached()
    {
        // Arrange & Act
        var result = GeneratorTestHelper.RunIncrementalEdit(Source, "\n" + Source + UnrelatedSource);

        // Assert
        Assert.Equal(result.FirstGeneratedText, result.SecondGeneratedText);
        Assert.NotEmpty(result.OutputReasons);
        Assert.DoesNotContain(result.OutputReasons, static x => x.IsChanged());
    }

    [Theory]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.AddTransient<IService, Service>(); } public sealed class Service : IService;")]
    [InlineData("public static partial class Registrations { [ComponentRegistration(Lifetime.Singleton, \"Service$\")] public static partial IServiceCollection AddServices(this IServiceCollection services); } public sealed class FooService;")]
    [InlineData("[Transient(As = typeof(IMade), Key = 1)] [Singleton(WithInterfaces = true)] public sealed class FooService(Made value) : IMade, IOther; public static partial class Registrations { [ComponentRegistration(Lifetime.Singleton, \"Service$\", As = typeof(IMade))] public static partial IServiceCollection AddServices(this IServiceCollection services); }")]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>)); } public interface IRepository<T>; public sealed class Repository<T> : IRepository<T> { [Inject] public Component Component { get; set; } = default!; }")]
    public void EditAboveRegistrationKeepsCodeCached(string declaration)
    {
        // Arrange
        var source = CreateSource(declaration);

        // Act
        var result = GeneratorTestHelper.RunIncrementalEdit(source, "\n" + source);

        // Assert
        Assert.Equal(result.FirstGeneratedText, result.SecondGeneratedText);
        Assert.NotEmpty(result.OutputReasons);
        Assert.DoesNotContain(result.OutputReasons, static x => x.IsChanged());
    }

    [Theory]
    [InlineData("BTDI0007", "[Singleton(As = typeof(IService), WithInterfaces = true)] public sealed class Service : IService;")]
    [InlineData("BTDI0008", "[assembly: GenerateComponentFactory(typeof(IService))]")]
    [InlineData("BTDI0009", "[Singleton] public sealed class Service { private Service() { } }")]
    [InlineData("BTDI0010", "public static class Outer { private interface IHidden; [Singleton(WithInterfaces = true)] public sealed class Service : IHidden; }")]
    [InlineData("BTDI0010", "public static class Outer { private interface IHidden; public sealed class FooService : IHidden; } public static partial class Registrations { [ComponentRegistration(Lifetime.Singleton, \"Service$\", WithInterfaces = true)] public static partial IServiceCollection AddServices(this IServiceCollection services); }")]
    [InlineData("BTDI0102", "public static partial class Registrations { [ComponentRegistration(Lifetime.Singleton, \"Missing$\")] public static partial IServiceCollection AddServices(this IServiceCollection services); }")]
    [InlineData("BTDI0103", "public static partial class Registrations { [ComponentRegistration(Lifetime.Singleton, \"Service$\")] public static partial IServiceCollection AddServices(this IServiceCollection services); } public sealed class FooService { private FooService() { } }")]
    [InlineData("BTDI0201", "[Singleton(PostConstruct = \"Missing\")] public sealed class Service;")]
    [InlineData("BTDI0202", "[Singleton(PostConstruct = \"First\")] [Transient(PostConstruct = \"Second\")] public sealed class Service { public void First() { } public void Second() { } }")]
    [InlineData("BTDI0203", "[Singleton] public sealed class Service { [Inject] public Component Component { get; private set; } = default!; }")]
    [InlineData("BTDI0204", "[Singleton] public sealed class Service { public Service(Component component) { } public Service(System.IServiceProvider provider) { } }")]
    [InlineData("BTDI0301", "[Singleton] public sealed class First(Second second); [Singleton] public sealed class Second(First first);")]
    [InlineData("BTDI0302", "[Singleton] public sealed class Service(IService dependency);")]
    [InlineData("BTDI0303", "[Scoped] public sealed class Dependency; [Singleton] public sealed class Service(Dependency dependency);")]
    [InlineData("BTDI0401", "public static class Setup { public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>)); } public interface IRepository<T>; public sealed class Repository<T>(int retries = 3) : IRepository<T>; public sealed class Consumer(IRepository<int> repository);")]
    [InlineData("BTDI0402", "public static class Setup { public static void Configure(IServiceCollection services) => services.AddTransient<IService, Hidden>(); private sealed class Hidden : IService; }")]
    public void EditAboveDiagnosticKeepsCodeCached(string id, string declaration)
    {
        // Arrange
        var source = CreateSource(declaration);

        // Act
        var result = GeneratorTestHelper.RunIncrementalEdit(source, "\n" + source);

        // Assert
        Assert.Equal(id, Assert.Single(result.SecondResult.Diagnostics).Id);
        Assert.Equal(result.FirstGeneratedText, result.SecondGeneratedText);
        Assert.Single(result.OutputReasons, static x => x.IsChanged());
        Assert.Contains(result.OutputReasons, static x => !x.IsChanged());
    }

    [Fact]
    public void TargetEditRebuildsModel()
    {
        // Arrange & Act
        var result = RunIncremental(AddedTargetSource);

        // Assert
        Assert.Contains(result.OutputReasons, static x => x.IsChanged());
    }

    [Fact]
    public void UnrelatedEditKeepsReferenceScanCached()
    {
        // Arrange & Act
        var result = RunIncremental(UnrelatedSource);

        // Assert
        Assert.NotEmpty(result.StepReasons("ReferencedModules"));
        Assert.DoesNotContain(result.StepReasons("ReferencedModules"), static x => x.IsChanged());
    }

    [Fact]
    public void UnrelatedEditKeepsCandidatesUnchanged()
    {
        // Arrange
        const string source =
            """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunIncremental(source, UnrelatedSource);

        // Assert
        Assert.NotEmpty(result.StepReasons("Candidates"));
        Assert.DoesNotContain(result.StepReasons("Candidates"), static x => x.IsChanged());
        Assert.Equal(result.FirstGeneratedText, result.SecondGeneratedText);
    }
}
