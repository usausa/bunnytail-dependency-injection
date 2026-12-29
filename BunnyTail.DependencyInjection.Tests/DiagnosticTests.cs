namespace BunnyTail.DependencyInjection.Tests;

using System.Reflection;
using System.Text;

using BunnyTail.DependencyInjection.Generator;

using Microsoft.CodeAnalysis;

using SourceGenerateHelper.Testing;

public sealed class DiagnosticTests
{
    // ------------------------------------------------------------
    // Declaration (00xx)
    // ------------------------------------------------------------

    [Fact]
    public void Btdi0001InvalidMethodDefinitionEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static IServiceCollection AddServices(IServiceCollection services) => services;   // neither partial nor an extension method
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0001");
    }

    [Theory]
    [InlineData("public sealed class Outer { [Singleton] private sealed class Hidden; }")]
    [InlineData("public sealed class Outer { [Singleton] private sealed class Hidden { private Hidden() { } } }")]
    [InlineData("[Singleton] file sealed class FileLocal;")]
    [InlineData("public sealed class GenericOuter<T> { [Singleton] public sealed class Inner; }")]
    [InlineData("[Singleton] [System.Obsolete(\"removed\", true)] public sealed class Removed;")]
    [InlineData("[System.Obsolete(\"removed\", true)] public static class RemovedOuter { [Singleton] public sealed class Inner; }")]
    [InlineData("[global::System.ObsoleteAttribute(\"removed\", error: true)] public static class RemovedOuter { public static class Middle { [Singleton] public sealed class Inner; } }")]
    [InlineData("using Old = System; [Old::Obsolete(\"removed\", true)] public static partial class RemovedOuter; public static partial class RemovedOuter { [Singleton] public sealed class Inner; }")]
    [InlineData("public static partial class RemovedOuter { [Singleton] public sealed class Inner; } [System.Reflection.Obfuscation] [System.ComponentModel.Browsable(false), System.Obsolete(\"removed\", true)] public static partial class RemovedOuter;")]
    public void Btdi0002ComponentNotReferableEmitsDiagnostic(string declaration)
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            """ + declaration);

        Assert.Equal(["BTDI0002"], problems);
    }

    [Fact]
    public void Btdi0003UndefinedLifetimeEmitsDiagnostic()
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService;

            public static partial class Registrations
            {
                [ComponentRegistration((Lifetime)7, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """);

        Assert.Equal(["BTDI0003"], problems);
    }

    [Fact]
    public void Btdi0003UndefinedTrackingEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Transient(Tracking = (DisposableTracking)9)]
            public sealed class Tracked;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Equal(["BTDI0003"], result.Problems.Select(static x => x.Id));
        Assert.DoesNotContain("AddTransient<global::Demo.Tracked>", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void Btdi0004ClassNamesDifferingOnlyInCaseEmitDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }

            public static partial class RegistrationS
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddOthers(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems, static x => x.Id == "BTDI0004");
        Assert.Contains("class=[Demo.Registrations], other=[Demo.RegistrationS]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.DoesNotContain(result.Problems, static x => x.Id == "CS8785");
        Assert.Equal("Demo_RegistrationS.g.cs", Assert.Single(result.GeneratedSources.Keys, static x => x.StartsWith("Demo_Registration", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Btdi0005InvalidPatternEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "([")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0005");
    }

    [Fact]
    public void Btdi0006MissingAssemblyEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, ".*", Assembly = "No.Such.Assembly")]
                public static partial IServiceCollection AddExternal(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0006");
    }

    [Fact]
    public void Btdi0007ConflictingInterfaceDelegateEmitsDiagnostic()
    {
        // Arrange
        const string source =
            """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IFoo
            {
            }

            [Singleton(As = typeof(IFoo), WithInterfaces = true)]
            public sealed class Foo : IFoo
            {
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.CreateRunner().GetDiagnosticsAll(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "BTDI0007");
    }

    [Fact]
    public void Btdi0008InvalidGenerateComponentFactoryTargetEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Demo.NotConstructible))]

            namespace Demo;

            public abstract class NotConstructible;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0008");
    }

    [Theory]
    [InlineData("BTDI0008", "GenerateComponentFactory(typeof(Demo.NotConstructible))")]
    [InlineData("BTDI0201", "GenerateComponentFactory(typeof(Demo.Component), PostConstruct = \"Missing\")")]
    public void GenerateComponentFactoryDiagnosticIsReportedAtAttribute(string id, string attribute)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            [assembly: {{attribute}}]

            namespace Demo;

            public abstract class NotConstructible;

            public sealed class Component;
            """;

        // Act
        var diagnostic = Assert.Single(GeneratorTestHelper.CreateRunner().Run(source).Diagnostics(["BTDI"]));

        // Assert
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(attribute, diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan));
    }

    [Theory]
    [InlineData("public Component([FromKeyedServices(Kind.B)] object value) { }")]
    [InlineData("[Inject(Key = Kind.B)] public object Value { get; set; } = default!;")]
    public void Btdi0008TargetWithKeyThatCannotBeWrittenEmitsDiagnostic(string member)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Demo.Component))]

            namespace Demo;

            public sealed class Component
            {
                private enum Kind { A, B }

                {{member}}
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Equal(["BTDI0008"], problems);
    }

    [Fact]
    public void Btdi0008TargetWithMissingTypeEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Library.Component))]
            """;
        var missing = new GeneratorTestRunner().WithAssemblyName("Missing").Run("namespace Missing; public interface IHidden;");
        var library = new GeneratorTestRunner().WithAssemblyName("Library").WithReference(missing.CreateReference()).Run("namespace Library; public sealed class Component(Missing.IHidden value);");

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithReference(library.CreateReference()).Run(source);

        // Assert
        Assert.Equal(["BTDI0008"], result.Problems.Select(static x => x.Id));
        Assert.DoesNotContain("Library.Component", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Singleton] public sealed class Component { private Component() { } }")]
    [InlineData("[Singleton] public sealed class Component { internal Component() { } }")]
    [InlineData("[Scoped] public class Component { protected Component() { } }")]
    [InlineData("[Transient] public sealed record Component { private Component() { } }")]
    [InlineData("[Singleton(As = typeof(IService))] public sealed class Component : IService { private Component(int id) { } }")]
    [InlineData("[Singleton(Key = \"primary\", WithInterfaces = true)] public sealed class Component : IService { private Component() { } }")]
    [InlineData("[Singleton] [Transient] public sealed class Component { private Component() { } }")]
    public void Btdi0009ComponentWithoutPublicConstructorEmitsDiagnostic(string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IService;

            [Singleton]
            public sealed class Other;

            {{declaration}}
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0009", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(declaration, diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan));
        Assert.Contains("type=[Demo.Component]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("AddSingleton<global::Demo.Other>(services)", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Demo.Component", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Singleton] public sealed class Component { static Component() { } }")]
    [InlineData("[Singleton] public record Component { protected Component(Component other) { } }")]
    [InlineData("[Singleton] public sealed class Component(int retries = 3) { public int Retries => retries; }")]
    [InlineData("[Singleton] public sealed class Component { private Component(int id) { } public Component() { } }")]
    [InlineData("[Singleton] public sealed partial class Component { private Component(int id) { } } public sealed partial class Component { public Component() { } }")]
    public void Btdi0009ComponentWithPublicConstructorEmitsNoDiagnostic(string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            {{declaration}}
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Demo.Component>(services)", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public static class Outer { private interface IHidden; [Singleton(WithInterfaces = true)] public sealed class Component : IHidden, IService; }", "Demo.Outer.IHidden")]
    [InlineData("public class Outer { protected interface IHidden; [Singleton(WithInterfaces = true)] [Transient(WithInterfaces = true)] public sealed class Component : IHidden, IService; }", "Demo.Outer.IHidden")]
    [InlineData("public static class Outer { private sealed class Hidden; [Singleton(Key = \"primary\", WithInterfaces = true)] public sealed class Component : IStore<Hidden[]>, IService; }", "Demo.IStore<Demo.Outer.Hidden[]>")]
    [InlineData("file interface IHidden; [Singleton(WithInterfaces = true)] public sealed class Component : IHidden, IService;", "Demo.IHidden")]
    [InlineData("[Obsolete(\"removed\", true)] public interface IHidden; [Obsolete] [Singleton(WithInterfaces = true)] public sealed class Component : IHidden, IService;", "Demo.IHidden")]
    [InlineData("[Obsolete(\"removed\", true)] public sealed class Hidden; [Obsolete] [Singleton(WithInterfaces = true)] public sealed class Component : IStore<Hidden>, IService;", "Demo.IStore<Demo.Hidden>")]
    [InlineData("[Obsolete(\"removed\", true)] public class Removed { public interface IHidden; } [Obsolete] public class Outer : Removed; [Singleton(WithInterfaces = true)] public sealed class Component : Outer.IHidden, IService;", "Demo.Removed.IHidden")]
    [InlineData("[Obsolete(\"removed\", true)] public sealed class Hidden; public class Box<T> { public interface INested; } [Obsolete] public class Outer : Box<Hidden>; [Singleton(WithInterfaces = true)] public sealed class Component : Outer.INested, IService;", "Demo.Box<Demo.Hidden>.INested")]
    [InlineData("[Obsolete(\"removed\", true)] public interface IHidden; [Obsolete] public static class Outer { public static class Middle { [Singleton(WithInterfaces = true)] public sealed class Component : IHidden, IService; } }", "Demo.IHidden")]
    [InlineData("public static class Outer { private struct Hidden; [Singleton(WithInterfaces = true)] public sealed class Component : IStore<Hidden?>, IService; }", "Demo.IStore<Demo.Outer.Hidden?>")]
    [InlineData("[Singleton(WithInterfaces = true)] public sealed unsafe class Component : IStore<int*[]>, IService;", "Demo.IStore<int*[]>")]
    public void Btdi0010InterfaceNotReferableEmitsDiagnostic(string declaration, string interfaceName)
    {
        // Arrange
        var source = $$"""
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IService;

            public interface IStore<T>;

            {{declaration}}
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithAllowUnsafe().Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0010", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.EndsWith("IService;", diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan), StringComparison.Ordinal);
        Assert.Contains($"interface=[{interfaceName}], type=[Demo.", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(global::Demo.IService), ", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void Btdi0010InterfaceOfMatchedClassNotReferableEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IVisible;

            public static class Outer
            {
                private interface IHidden;

                public sealed class FooService : IHidden, IVisible;
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddImplementations(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0010", diagnostic.Id);
        Assert.StartsWith("[ComponentRegistration(Lifetime.Singleton, \"Service$\", WithInterfaces = true)]", diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan), StringComparison.Ordinal);
        Assert.Contains("interface=[Demo.Outer.IHidden], type=[Demo.Outer.FooService]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("AddSingleton<global::Demo.Outer.FooService>(services)", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(global::Demo.IVisible), ", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("IHidden", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("internal interface IHidden; public sealed class FooService : IHidden, Outer.IVisible;", "Library.IHidden")]
    [InlineData("[System.Obsolete(\"removed\", true)] public interface IHidden; [System.Obsolete] public sealed class FooService : Outer.IVisible, IHidden;", "Library.IHidden")]
    [InlineData("[System.Obsolete(\"removed\", true)] public interface IHidden; [System.Obsolete] public static class Old { public sealed class FooService : Outer.IVisible, IHidden; }", "Library.IHidden")]
    [InlineData("public interface IHidden_1; public sealed class FooService : IHidden_1, Outer.IVisible;", "Library.IHidden-1")]
    [InlineData("public sealed class FooService : Outer.IVisible, NotReferenced.IHidden;", "NotReferenced.IHidden")]
    [InlineData("public sealed class FooService : ObsoleteLater.IHidden, Outer.IVisible;", "ObsoleteLater.IHidden")]
    public void Btdi0010InterfaceInReferencedAssemblyNotReferableEmitsDiagnostic(string declaration, string interfaceName)
    {
        // Arrange
        var library = $$"""
            namespace Library;

            [System.Obsolete]
            public static class Outer
            {
                public interface IVisible;
            }

            {{declaration}}
            """;
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", Assembly = "Library", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                [ComponentRegistration(Lifetime.Singleton, "Service$", Assembly = "Library")]
                public static partial IServiceCollection AddImplementations(this IServiceCollection services);
            }
            """;
        var notReferenced = new GeneratorTestRunner().WithAssemblyName("NotReferenced").Run("namespace NotReferenced; public interface IHidden;").CreateReference();
        var beforeObsolete = new GeneratorTestRunner().WithAssemblyName("ObsoleteLater").Run("namespace ObsoleteLater; public interface IHidden;").CreateReference();
        var afterObsolete = new GeneratorTestRunner().WithAssemblyName("ObsoleteLater").Run("namespace ObsoleteLater; [System.Obsolete(\"removed\", true)] public interface IHidden;").CreateReference();
        using var stream = new MemoryStream();
        new GeneratorTestRunner().WithAssemblyName("Library").WithReference(notReferenced).WithReference(beforeObsolete).Run(library).OutputCompilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        var image = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(stream.ToArray()).Replace("IHidden_1", "IHidden-1", StringComparison.Ordinal));

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithReference(afterObsolete).WithReference(MetadataReference.CreateFromImage(image)).Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0010", diagnostic.Id);
        Assert.Contains($"interface=[{interfaceName}], type=[Library.", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(global::Library.Outer.IVisible), ", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("IHidden", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("WithInterfaces = false", "")]
    [InlineData("As = typeof(IService)", "")]
    [InlineData("As = typeof(IService), WithInterfaces = true", "", "BTDI0007", "BTDI0007")]
    [InlineData("WithInterfaces = true", "Demo.Outer.IHidden")]
    public void Btdi0010InterfaceNotForwardedEmitsNoDiagnostic(string options, string ignoreInterface, params string[] expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public sealed class Other;

            public static class Outer
            {
                private interface IHidden;

                [Singleton({{options}})]
                public sealed class FooService : IHidden, IService;
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "^Other$", WithInterfaces = true)]
                [ComponentRegistration(Lifetime.Singleton, "Service$", {{options}})]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var problems = GeneratorTestHelper.CreateRunner(ignoreInterface).WithAssemblyName("Demo").GetProblems(source);

        // Assert
        Assert.Equal(expected, problems.Select(static x => x.Id));
    }

    // ------------------------------------------------------------
    // Convention matching (01xx)
    // ------------------------------------------------------------

    [Fact]
    public void Btdi0101ConventionClassNotReferableEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class Outer
            {
                private sealed class HiddenService;

                public sealed class VisibleService;
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0101", diagnostic.Id);
        Assert.Contains("class=[HiddenService]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("AddSingleton<global::Demo.Outer.VisibleService>(services)", result.GeneratedSource("Demo_Registrations.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Btdi0101ClassNotReferableWithoutPublicConstructorEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class Outer
            {
                private sealed class HiddenService
                {
                    private HiddenService()
                    {
                    }
                }

                public sealed class VisibleService;
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Equal(["BTDI0101"], problems);
    }

    [Fact]
    public void Btdi0102PatternWithNoMatchEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService
            {
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                [ComponentRegistration(Lifetime.Transient, "NothingMatchesThis$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0102");
    }

    [Fact]
    public void Btdi0102NamespaceMismatchEmitsDiagnostic()
    {
        // Arrange: the pattern itself matches but the Namespace filter excludes every candidate
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService
            {
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", Namespace = "Demo.Other")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0102");
    }

    [Fact]
    public void Btdi0102PatternMatchedByAnotherPatternEmitsNoDiagnostic()
    {
        // Arrange: both patterns match the same type, so neither is a no-match
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService
            {
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                [ComponentRegistration(Lifetime.Singleton, "^Foo")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.DoesNotContain(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0102");
    }

    [Theory]
    [InlineData("public sealed class BarService { private BarService() { } }")]
    [InlineData("public sealed class BarService { internal BarService() { } }")]
    [InlineData("public class BarService { protected BarService() { } }")]
    [InlineData("public sealed record BarService { private BarService() { } }")]
    [InlineData("public sealed class BarService : IService { private BarService(int id) { } }")]
    public void Btdi0103ClassWithoutPublicConstructorEmitsDiagnostic(string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public sealed class FooService;

            {{declaration}}

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0103", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.StartsWith("[ComponentRegistration(", diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan), StringComparison.Ordinal);
        Assert.Contains("class=[BarService]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("AddSingleton<global::Demo.FooService>(services)", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("BarService", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public sealed class BarService { static BarService() { } }")]
    [InlineData("public record BarService { protected BarService(BarService other) { } }")]
    [InlineData("public sealed class BarService(int retries = 3) { public int Retries => retries; }")]
    [InlineData("public sealed class BarService { private BarService(int id) { } public BarService() { } }")]
    [InlineData("public sealed partial class BarService { private BarService(int id) { } } public sealed partial class BarService { public BarService() { } }")]
    public void Btdi0103ClassWithPublicConstructorEmitsNoDiagnostic(string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            {{declaration}}

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Demo.BarService>(services)", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void Btdi0103ReferencedClassWithoutPublicConstructorEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "^InternalConstructorLeaf$", Assembly = "BunnyTail.DependencyInjection.Tests")]
                public static partial IServiceCollection AddExternal(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Demo")
            .WithReference(typeof(DiagnosticTests).Assembly)
            .Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Problems);
        Assert.Equal("BTDI0103", diagnostic.Id);
        Assert.Contains("class=[InternalConstructorLeaf]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.DoesNotContain("InternalConstructorLeaf", result.AllGeneratedText, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------
    // Component factory (02xx)
    // ------------------------------------------------------------

    [Fact]
    public void Btdi0201InvalidGenerateComponentFactoryPostConstructEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Demo.Uncontrolled), PostConstruct = "Missing")]

            namespace Demo;

            public sealed class Uncontrolled;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0201");
    }

    [Fact]
    public void Btdi0201InvalidPostConstructEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton(PostConstruct = "Missing")]
            public sealed class Component;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0201");
    }

    [Fact]
    public void Btdi0202ConflictingPostConstructEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton(PostConstruct = nameof(First))]
            [Transient(PostConstruct = nameof(Second))]
            public sealed class Component
            {
                public void First()
                {
                }

                public void Second()
                {
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0202");
    }

    [Fact]
    public void Btdi0203InjectPropertyWithoutPublicSetterEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            [Transient]
            public sealed class ViewModel
            {
                [Inject]
                public INavigator Navigator { get; private set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Equal(["BTDI0203"], result.Problems.Select(static x => x.Id));
        Assert.DoesNotContain("new global::Demo.ViewModel(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public virtual INavigator Navigator { get; protected set; }", "[Inject] public override INavigator Navigator => base.Navigator;")]
    [InlineData("[Inject] public virtual INavigator Navigator { get; protected set; }", "public override INavigator Navigator => base.Navigator;")]
    [InlineData("public INavigator Navigator { get; set; }", "[Inject] public new INavigator Navigator => base.Navigator;")]
    public void Btdi0203InheritedInjectPropertyWithoutPublicSetterEmitsDiagnostic(string baseProperty, string property)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            public abstract class ViewModelBase
            {
                {{baseProperty}} = default!;
            }

            [Transient]
            [Transient(Key = "primary")]
            public sealed class ViewModel : ViewModelBase
            {
                {{property}}
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Equal(["BTDI0203"], problems);
    }

    [Fact]
    public void Btdi0204AmbiguousConstructorEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class DependencyA;

            [Singleton]
            public sealed class DependencyB;

            [Singleton]
            public sealed class Component
            {
                public Component(DependencyA a) { }

                public Component(DependencyB b) { }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0204");
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.DoesNotContain("new global::Demo.Component(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------
    // Dependency graph (03xx)
    // ------------------------------------------------------------

    [Fact]
    public void Btdi0301CircularDependencyEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class First(Second second);

            [Singleton]
            public sealed class Second(First first);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0301");
    }

    [Fact]
    public void Btdi0301ContainsOnlyTypesOfCycle()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class Root(Leaf leaf);

            [Singleton]
            public sealed class Leaf;

            [Singleton]
            public sealed class First(OtherLeaf leaf, Second second);

            [Singleton]
            public sealed class Second(First first);

            [Singleton]
            public sealed class OtherLeaf;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        var diagnostic = Assert.Single(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0301");
        Assert.Contains("chain=[Demo.First -> Demo.Second -> Demo.First]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Btdi0301TransientCycleDoesNotBreakInlineExpansionEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Transient]
            public sealed class First(Second second);

            [Transient]
            public sealed class Second(First first);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0301");

        var generated = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains(".GetValue<global::Demo.First>(scope)", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Singleton(WithInterfaces = true)] public sealed class First(Second second) : IKnown, IMade;")]
    [InlineData("[Singleton(WithInterfaces = true)] public sealed class First(Second second) : IMade, IKnown;")]
    [InlineData("public sealed class FirstService(Second second) : IKnown, IMade;")]
    [InlineData("public sealed class FirstService(Second second) : IMade, IKnown;")]
    public void Btdi0301InterfaceMadeByAnotherGeneratorEmitsDiagnostic(string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IKnown;

            {{declaration}}

            [Singleton]
            public sealed class Second(IMade made);

            public sealed class PlainService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithGeneratedSource("namespace Demo; public interface IMade;").Run(source);

        // Assert
        Assert.Equal("BTDI0301", Assert.Single(result.Problems).Id);
    }

    [Theory]
    [InlineData("services.AddTransient<IFoo, Foo>(); services.AddTransient<IBar, Bar>(); services.TryAddTransient<IFoo, DefaultFoo>();")]
    [InlineData("services.TryAddTransient<IFoo, Foo>(); services.AddTransient<IBar, Bar>(); services.TryAddTransient<IFoo, DefaultFoo>();")]
    [InlineData("services.AddTransient<IFoo, Foo>(); services.AddTransient<IBar, Bar>(); services.TryAdd(ServiceDescriptor.Transient<IFoo, DefaultFoo>());")]
    [InlineData("services.AddTransient<IFoo>(static _ => new Foo()); services.AddTransient<IBar, Bar>(); services.TryAddTransient<IFoo, DefaultFoo>();")]
    [InlineData("services.AddTransient<IBaz, Baz>(); services.AddTransient<IBar, BazBar>(); services.TryAddTransient<IBaz, DefaultBaz>();")]
    [InlineData("services.AddTransient<IBar, Bar>(); services.TryAddKeyedTransient<IFoo, DefaultFoo>(\"key\");")]
    [InlineData("services.AddTransient<IBar, Bar>(); services.AddTransient<DefaultFoo>(); services.TryAddKeyedTransient<IFoo, DefaultFoo>(\"key\");")]
    [InlineData("services.AddTransient<IFoo, DefaultFoo>(); services.AddTransient<IBar, Bar>(); services.Replace(ServiceDescriptor.Transient<IFoo, Foo>());")]
    [InlineData("services.AddTransient<IFoo, DefaultFoo>(); services.AddTransient<IBar, Bar>(); services.Replace(ServiceDescriptor.Transient<IFoo>(static _ => new Foo()));")]
    [InlineData("services.AddTransient<IFoo, DefaultFoo>(); services.AddTransient<IBar, Bar>(); services.Replace(new(typeof(IFoo), typeof(Foo), ServiceLifetime.Transient));")]
    [InlineData("services.AddTransient<IFoo, DefaultFoo>().AddTransient<IBar, Bar>().AddTransient<IFoo, Foo>();")]
    [InlineData("services.AddTransient<IBar, Bar>(); services.AddTransient<IFoo, DefaultFoo>().AddTransient<IFoo, Foo>();")]
    public void Btdi0301RegistrationThatIsNotUsedEmitsNoDiagnostic(string registration)
    {
        // Act
        var problems = GeneratorTestHelper.GetProblemIds(CreateCycleSource(registration));

        // Assert
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("services.AddTransient<IBar, Bar>(); services.TryAddTransient<IFoo, DefaultFoo>();")]
    [InlineData("services.AddTransient<IBar, Bar>(); services.TryAdd(ServiceDescriptor.Transient<IFoo, DefaultFoo>());")]
    [InlineData("services.TryAddTransient<IFoo, DefaultFoo>(); services.TryAddTransient<IFoo, Foo>(); services.AddTransient<IBar, Bar>();")]
    [InlineData("services.AddTransient<IFoo, Foo>(); services.AddTransient<IBar, Bar>(); services.AddTransient<IFoo, DefaultFoo>();")]
    [InlineData("services.AddTransient<IFoo, Foo>(); services.AddTransient<IBar, Bar>(); services.TryAddEnumerable(ServiceDescriptor.Transient<IFoo, DefaultFoo>());")]
    [InlineData("services.AddTransient<IFoo, Foo>().AddTransient<IBar, Bar>().AddTransient<IFoo, DefaultFoo>();")]
    [InlineData("services.AddTransient<IFoo, Foo>().AddTransient<IBar, Bar>(); services.AddTransient<IFoo, DefaultFoo>();")]
    public void Btdi0301RegistrationThatIsUsedEmitsWarning(string registration)
    {
        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(CreateCycleSource(registration));

        // Assert
        var diagnostic = Assert.Single(result.Diagnostics(["BTDI"]));
        Assert.Equal("BTDI0301", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Empty(diagnostic.Descriptor.CustomTags);
    }

    [Theory]
    [InlineData("T : Missing<T>", "CS0246")]
    [InlineData("T : System.Collections.Missing<T>.Inner<T>", "CS0234")]
    [InlineData("T : IKnown<Missing<T>>", "CS0246")]
    [InlineData("T : IKnown<Missing>", "CS0246")]
    [InlineData("T : IKnown<Missing<T>[]>", "CS0246")]
    [InlineData("T : IKnown<(Missing<T>, T)>", "CS0246")]
    public void ConstraintOfMissingTypeDoesNotStopGeneration(string constraint, string expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IKnown<T>;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>
                where {{constraint}};

            [Singleton]
            public sealed class Component(IRepository<string> repository);

            public static class Setup
            {
                public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Contains(result.Problems, x => x.Id == expected);
        Assert.DoesNotContain(result.Problems, static x => x.Id == "CS8785");
        Assert.Contains("new global::Demo.Component(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    private static string CreateCycleSource(string registration) =>
        $$"""
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection.Extensions;

        namespace Demo;

        public interface IFoo;

        public interface IBar;

        public interface IBaz;

        public sealed class Foo : IFoo;

        public sealed class DefaultFoo(IBar bar) : IFoo
        {
            public IBar Bar { get; } = bar;
        }

        public sealed class Bar(IFoo foo) : IBar
        {
            public IFoo Foo { get; } = foo;
        }

        [Transient(As = typeof(IBaz))]
        public sealed class Baz : IBaz;

        public sealed class DefaultBaz(IBar bar) : IBaz
        {
            public IBar Bar { get; } = bar;
        }

        public sealed class BazBar(IBaz baz) : IBar
        {
            public IBaz Baz { get; } = baz;
        }

        public static class Registrations
        {
            public static void Register(IServiceCollection services)
            {
                {{registration}}
            }
        }
        """;

    [Fact]
    public void Btdi0302UnresolvedDependencyEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public sealed class NotRegistered;

            [Singleton]
            public sealed class Component(NotRegistered dependency);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
    }

    [Fact]
    public void Btdi0302ClassWithoutPublicConstructorEmitsDiagnostic()
    {
        // Arrange: a class skipped by the pattern is not registered
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService
            {
                private FooService()
                {
                }
            }

            [Singleton]
            public sealed class Component(FooService service);

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Equal(["BTDI0103", "BTDI0302"], problems.Order());
    }

    [Fact]
    public void Btdi0302KeyedOnlyRegistrationEmitsDiagnostic()
    {
        // Arrange: a keyed registration never satisfies a non-keyed dependency
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IDependency;

            public sealed class Dependency : IDependency;

            [Transient]
            public sealed class Component(IDependency dependency);

            public static class Registrations
            {
                public static void Register(IServiceCollection services)
                {
                    services.AddKeyedSingleton<IDependency, Dependency>("key");
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
    }

    [Fact]
    public void Btdi0302FactoryAndInstanceRegistrationsEmitNoDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IClock;

            public sealed class SystemClock : IClock;

            public interface ITimer;

            public sealed class SystemTimer : ITimer;

            public interface IStore;

            public sealed class MemoryStore : IStore;

            public interface ICache;

            public sealed class MemoryCache : ICache;

            [Singleton]
            public sealed class Component(IClock clock, ITimer timer, IStore store, ICache cache);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddSingleton<IClock>(static _ => new SystemClock());
                    services.Add(ServiceDescriptor.Describe(typeof(ITimer), typeof(SystemTimer), ServiceLifetime.Singleton));
                    services.Add(new ServiceDescriptor(typeof(IStore), new MemoryStore()));
                    services.AddSingleton(typeof(ICache), new MemoryCache());
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.DoesNotContain(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
    }

    [Theory]
    [InlineData("services.Add(new(typeof(IService), typeof(Service), ServiceLifetime.Singleton));")]
    [InlineData("services.TryAdd(new ServiceDescriptor(typeof(IService), typeof(Service), ServiceLifetime.Singleton));")]
    [InlineData("services.TryAddEnumerable(new ServiceDescriptor(typeof(IService), typeof(Service), ServiceLifetime.Singleton));")]
    [InlineData("services.Add(new(typeof(IService), new Service()));")]
    [InlineData("services.Add(new(typeof(IService), static _ => new Service(), ServiceLifetime.Singleton));")]
    public void Btdi0302DescriptorRegistrationEmitsNoDiagnostic(string registration)
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection.Extensions;

            namespace Demo;

            public interface IService;

            public sealed class Service : IService;

            [Singleton]
            public sealed class Component(IService service);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    {{registration}}
                }
            }
            """);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("private sealed class Impl : IService;")]
    [InlineData("public sealed class Impl : IService { public Impl(int value = 0) { _ = value; } }")]
    public void Btdi0302RegistrationWithoutGeneratedFactoryEmitsNoDiagnostic(string declaration)
    {
        // Arrange
        var source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            [Singleton]
            public sealed class Component(IService service);

            public static class Setup
            {
                public static void Configure(IServiceCollection services) => services.AddSingleton<IService, Impl>();

            """ + declaration + """

            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.DoesNotContain(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
    }

    [Fact]
    public void Btdi0302TypeMadeByAnotherGeneratorEmitsNoDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IKnown;

            public sealed class Box<T>;

            [Singleton]
            public sealed class Component(Box<Made> value, Box<IKnown> known)
            {
                [Inject]
                public Box<Made?[]> Value { get; set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithGeneratedSource("namespace Demo; public sealed class Made;").Run(source);

        // Assert
        Assert.Contains("[Demo.Box<global::Demo.IKnown>]", Assert.Single(result.Problems).GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Btdi0302DefaultValueParameterEmitsNoDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IOptionalThing;

            [Singleton]
            public sealed class UsesOptional(IOptionalThing? thing = null)
            {
                public IOptionalThing? Thing { get; } = thing;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.DoesNotContain(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
    }

    [Fact]
    public void Btdi0302TupleElementNamesEmitNoDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IHandler<T>;

            [Singleton(As = typeof(IHandler<(int, string)>))]
            public sealed class TupleHandler : IHandler<(int, string)>;

            [Singleton]
            public sealed class UsesTupleHandler(IHandler<(int Id, string Name)> handler);

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>;

            [Singleton]
            public sealed class UsesTupleRepository(IRepository<(int, string)> repository);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.DoesNotContain(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
        Assert.Contains("typeof(global::Demo.Repository<global::System.ValueTuple<int, string>>)", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IStore<(int Id, string Name)>", "IStore<(int, string)>")]
    [InlineData("IStore<int?>", "IStore<int?>")]
    [InlineData("IStore<string?>", "IStore<string>")]
    [InlineData("IStore<string[]?[]>", "IStore<string[][]>")]
    [InlineData("IStore<string[]?[,]>", "IStore<string[,][]>")]
    [InlineData("IStore<Dictionary<string, int?>?>", "IStore<Dictionary<string, int?>>")]
    [InlineData("Box<string?>.INested", "Box<string>.INested")]
    public void Btdi0302ForwardedInterfaceOfSameTypeEmitsNoDiagnostic(string forwarded, string required)
    {
        // Arrange
        var source = $$"""
            using System.Collections.Generic;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IStore<T>;

            public static class Box<T>
            {
                public interface INested;
            }

            [Singleton(WithInterfaces = true)]
            public sealed class Store : {{forwarded}};

            [Singleton]
            public sealed class UsesStore({{required}} store);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Btdi0302SameDiagnosticIsReportedOnce()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IA;

            public interface IB;

            public sealed class NotRegistered;

            [Singleton(As = typeof(IA))]
            [Singleton(As = typeof(IB))]
            public sealed class Multi(NotRegistered notRegistered) : IA, IB;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Single(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0302");
    }

    [Theory]
    [InlineData("As = typeof(IFirst)", "As = typeof(ISecond)")]
    [InlineData("As = typeof(ISecond)", "As = typeof(IFirst)")]
    [InlineData("WithInterfaces = false", "WithInterfaces = true")]
    [InlineData("WithInterfaces = true", "WithInterfaces = false")]
    public void Btdi0302ServiceOfEachPatternEmitsNoDiagnostic(string first, string second)
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IFirst;

            public interface ISecond;

            public sealed class FooService : IFirst, ISecond;

            [Singleton]
            public sealed class Component(IFirst first, ISecond second);

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", {{first}})]
                [ComponentRegistration(Lifetime.Singleton, "^Foo", {{second}})]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("Singleton", "Scoped", "BTDI0303", "BTDI0303")]
    [InlineData("Scoped", "Singleton")]
    public void Btdi0303LifetimeOfLaterPatternIsUsed(string first, string second, params string[] expected)
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public sealed class FooService : IService;

            [Singleton]
            public sealed class Component(IService service, FooService implementation);

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.{{first}}, "Service$", WithInterfaces = true)]
                [ComponentRegistration(Lifetime.{{second}}, "^Foo")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """);

        Assert.Equal(expected, problems);
    }

    [Fact]
    public void Btdi0303CaptiveDependencyEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Scoped]
            public sealed class ScopedDependency;

            [Singleton]
            public sealed class SingletonComponent(ScopedDependency dependency);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0303");
    }

    [Theory]
    [InlineData("services.AddSingleton<Target>(); services.TryAddScoped<Target>();", false)]
    [InlineData("services.TryAddScoped<Target>(); services.AddSingleton<Target>();", false)]
    [InlineData("services.AddScoped<Target>(); services.TryAddSingleton<Target>();", true)]
    [InlineData("services.TryAddScoped<Target>();", true)]
    [InlineData("services.AddScoped<Target>(); services.Replace(ServiceDescriptor.Singleton<Target, Target>());", false)]
    [InlineData("services.AddSingleton<Target>(); services.Replace(ServiceDescriptor.Scoped<Target, Target>());", true)]
    [InlineData("services.Replace(ServiceDescriptor.Singleton<Target, Target>());", false)]
    public void Btdi0303LifetimeOfUsedRegistrationIsUsed(string registration, bool isReported)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection.Extensions;

            namespace Demo;

            public sealed class Target;

            [Singleton]
            public sealed class Component(Target target)
            {
                public Target Target { get; } = target;
            }

            public static class Registrations
            {
                public static void Register(IServiceCollection services)
                {
                    {{registration}}
                }
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Equal(isReported ? ["BTDI0303"] : [], problems);
    }

    [Theory]
    [InlineData("WithInterfaces = true", "services.AddClock().Replace(ServiceDescriptor.Singleton<IClock, FakeClock>());", false)]
    [InlineData("As = typeof(IClock)", "services.AddClock().Replace(ServiceDescriptor.Singleton<IClock, FakeClock>());", false)]
    [InlineData("As = typeof(IClock)", "services.AddClock(); services.Replace(new(typeof(IClock), typeof(FakeClock), ServiceLifetime.Singleton));", false)]
    [InlineData("WithInterfaces = true", "services.AddClock().Replace(ServiceDescriptor.Scoped<IClock, FakeClock>());", true)]
    [InlineData("As = typeof(IClock)", "services.AddClock().Replace(ServiceDescriptor.Singleton<IOther, Other>());", true)]
    [InlineData("As = typeof(IClock)", "services.AddClock();", true)]
    public void Btdi0303ReplacedConventionRegistrationIsNotUsed(string option, string registration, bool isReported)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection.Extensions;

            namespace Demo;

            public interface IOther;

            public sealed class Other : IOther;

            public interface IClock;

            public sealed class SystemClock : IClock;

            public sealed class FakeClock : IClock;

            [Singleton]
            public sealed class Component(IClock clock);

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Scoped, "^SystemClock$", {{option}})]
                public static partial IServiceCollection AddClock(this IServiceCollection services);

                public static void Register(IServiceCollection services)
                {
                    {{registration}}
                }
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Equal(isReported ? ["BTDI0303"] : [], problems);
    }

    [Fact]
    public void Btdi0303KeyedRegistrationEmitsNoDiagnostic()
    {
        // Arrange: the non-keyed IDependency is a singleton, and the later keyed scoped registration must not override it
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IDependency;

            public sealed class SingletonDependency : IDependency;

            public sealed class ScopedDependency : IDependency;

            [Singleton]
            public sealed class Component(IDependency dependency);

            public static class Registrations
            {
                public static void Register(IServiceCollection services)
                {
                    services.AddSingleton<IDependency, SingletonDependency>();
                    services.AddKeyedScoped<IDependency, ScopedDependency>("key");
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.DoesNotContain(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0303");
    }

    [Fact]
    public void Btdi0303FactoryRegistrationLifetimeEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IContext;

            public sealed class Context : IContext;

            [Singleton]
            public sealed class Component(IContext context);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.Add(ServiceDescriptor.Describe(typeof(IContext), static _ => new Context(), ServiceLifetime.Scoped));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Contains(result.Diagnostics(["BTDI"]), static x => x.Id == "BTDI0303");
    }

    // ------------------------------------------------------------
    // Generation limit (04xx)
    // ------------------------------------------------------------

    [Fact]
    public void Btdi0401ValueTypeRuntimeGenericEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>
            {
                public Repository(int retries = 3)
                {
                    _ = retries;
                }
            }

            public sealed class Consumer(IRepository<int> intRepository, IRepository<string> stringRepository)
            {
                public IRepository<int> IntRepository { get; } = intRepository;

                public IRepository<string> StringRepository { get; } = stringRepository;
            }

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                    services.AddTransient<Consumer>();
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        var diagnostics = result.Diagnostics(["BTDI"]).Where(static x => x.Id == "BTDI0401").ToArray();
        Assert.Single(diagnostics);
        Assert.Contains("Repository<int>", diagnostics[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal("IRepository<int> intRepository", source.Substring(diagnostics[0].Location.SourceSpan.Start, diagnostics[0].Location.SourceSpan.Length));
    }

    [Theory]
    [InlineData("public struct Arg { public required int X { get; set; } }", "new()", true)]
    [InlineData("public struct Arg { public string S; }", "unmanaged", true)]
    [InlineData("public struct Arg : IMark { public required int X { get; set; } }", "IMark, new()", true)]
    [InlineData("public struct Arg { public required int X { get; set; } }", "IMark, new()", false)]
    [InlineData("public struct Arg { public string S; }", "unmanaged, IMark", false)]
    [InlineData("public class Arg { public required int X { get; set; } }", "new()", false)]
    [InlineData("public struct Arg { public int X { get; set; } }", "new()", false)]
    [InlineData("public struct Arg;", "class", false)]
    public void Btdi0401ValueTypeThatOnlyRuntimeAcceptsEmitsDiagnostic(string declaration, string constraint, bool isReported)
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            $$"""
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IMark;

            {{declaration}}

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>
                where T : {{constraint}};

            public sealed class Consumer(IRepository<Arg> repository);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                    services.AddTransient<Consumer>();
                }
            }
            """);

        Assert.Equal(isReported ? ["BTDI0401"] : [], problems);
    }

    [Theory]
    [InlineData("public struct Arg;", "BTDI0401")]
    [InlineData("public class Arg;")]
    public void Btdi0401ConstraintOfUnreferencedAssemblyEmitsDiagnosticForValueType(string declaration, params string[] expected)
    {
        // Arrange
        var missing = new GeneratorTestRunner()
            .WithAssemblyName("Missing")
            .Run("namespace Missing; public interface IMark;");
        var library = new GeneratorTestRunner()
            .WithAssemblyName("Library")
            .WithReference(missing.CreateReference())
            .Run("namespace Library; public interface IRepository<T>; public sealed class Repository<T> : IRepository<T> where T : Missing.IMark;");
        var source = $$"""
            using Library;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            {{declaration}}

            public sealed class Consumer(IRepository<Arg> repository);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                    services.AddTransient<Consumer>();
                }
            }
            """;

        // Act
        var problems = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithReference(library.CreateReference()).GetProblems(source);

        // Assert
        Assert.Equal(expected, problems.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.AddSingleton<IService, Hidden>(); private sealed class Hidden : IService; }")]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.AddKeyedSingleton<IService, Hidden>(\"key\"); private sealed class Hidden : IService; }")]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IService), typeof(Hidden)); private sealed class Hidden : IService; }")]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.Add(ServiceDescriptor.Singleton<IService, Hidden>()); private sealed class Hidden : IService; }")]
    [InlineData("public static class Setup { public static void Create(ITypeActivator activator) => _ = activator.Activate<Hidden>(); private sealed class Hidden; }")]
    [InlineData("public static class Setup { public static void Configure(IServiceCollection services) => services.AddSingleton<IService, FileLocal>(); } file sealed class FileLocal : IService;")]
    [InlineData("public sealed class Outer<T> { public static void Configure(IServiceCollection services) => services.AddSingleton<Inner>(); public sealed class Inner; }")]
    public void Btdi0402ImplementationNotReferableEmitsDiagnostic(string declaration)
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            """ + declaration);

        Assert.Equal(["BTDI0402"], problems);
    }

    [Fact]
    public void Btdi0402InternalImplementationEmitsNoDiagnostic()
    {
        var problems = GeneratorTestHelper.GetProblemIds(
            """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public static class Setup
            {
                public static void Configure(IServiceCollection services) => services.AddSingleton<IService, Hidden>();

                internal sealed class Hidden : IService;
            }
            """);

        Assert.Empty(problems);
    }

    // ------------------------------------------------------------
    // Reporting
    // ------------------------------------------------------------

    [Fact]
    public void DiagnosticIsReportedInSource()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class First(Second second);

            [Singleton]
            public sealed class Second(First first);
            """;

        // Act
        var diagnostics = GeneratorTestHelper.CreateRunner().Run(source).Diagnostics(["BTDI"]);

        // Assert
        var diagnostic = Assert.Single(diagnostics, static x => x.Id == "BTDI0301");
        Assert.True(diagnostic.Location.IsInSource);
    }

    [Fact]
    public void ErrorsCannotBeSuppressed()
    {
        // Arrange
        var descriptors = typeof(DependencyInjectionGenerator).Assembly.GetType("BunnyTail.DependencyInjection.Generator.Diagnostics", throwOnError: true)!
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(static x => x.PropertyType == typeof(DiagnosticDescriptor))
            .Select(static x => (DiagnosticDescriptor)x.GetValue(null)!)
            .ToList();

        // Assert
        Assert.All(
            descriptors.Where(static x => x.DefaultSeverity == DiagnosticSeverity.Error),
            static x => Assert.Equal([WellKnownDiagnosticTags.NotConfigurable, WellKnownDiagnosticTags.Compiler], x.CustomTags));
    }
}
