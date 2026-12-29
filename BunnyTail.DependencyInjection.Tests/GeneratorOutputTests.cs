namespace BunnyTail.DependencyInjection.Tests;

using System.Text.RegularExpressions;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Generator;

using Microsoft.Extensions.DependencyInjection;

using SourceGenerateHelper.Testing;

public sealed class GeneratorOutputTests
{
    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

    private const string LibraryRegistration =
        """
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;

        namespace Demo;

        public static partial class Registrations
        {
            [ComponentRegistration(Lifetime.Singleton, "Service$", Assembly = "Library", WithInterfaces = true)]
            public static partial IServiceCollection AddLibrary(this IServiceCollection services);
        }
        """;

    private const string ImplicitUsings =
        """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;

        """;

    //--------------------------------------------------------------------------------
    // Attribute component
    //--------------------------------------------------------------------------------

    [Fact]
    public void GeneratedSourceMatchesHandWrittenPrototype()
    {
        // Arrange
        var source = ImplicitUsings + File.ReadAllText(Path.Combine("Components", "Components.cs"));
        var expected = File.ReadAllText(Path.Combine("Expected", "ComponentRegistration.expected.txt"));

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var actual = result.GeneratedSource("GeneratedComponents.g.cs");

        File.WriteAllText("actual-generated.txt", actual);

        Assert.Equal(Normalize(expected), Normalize(actual));
    }

    //--------------------------------------------------------------------------------
    // Add*
    //--------------------------------------------------------------------------------

    [Fact]
    public void FactoryIsCollectedFromAddInvocation()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class CollectedComponent;

            public sealed class DependentComponent(CollectedComponent dependency);

            public sealed class FactoryComponent;

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<CollectedComponent>();
                    services.AddSingleton<DependentComponent>();
                    services.AddSingleton(static _ => new FactoryComponent());   // factory registrations get no generated factory
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.CollectedComponent)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.DependentComponent),", generated, StringComparison.Ordinal);

        Assert.Contains("new global::Demo.CollectedComponent())", generated, StringComparison.Ordinal);
        Assert.Contains("new global::BunnyTail.DependencyInjection.Internal.InlinedDependency(typeof(global::Demo.CollectedComponent), typeof(global::Demo.CollectedComponent))", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(global::Demo.FactoryComponent)", generated, StringComparison.Ordinal);

        Assert.DoesNotContain("AddGeneratedComponents", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void FactoryRegistrationOfSameServiceIsNotInlined()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class CollectedComponent;

            public sealed class DependentComponent(CollectedComponent dependency);

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<CollectedComponent>();
                    services.AddSingleton<DependentComponent>();
                    services.AddSingleton(static _ => new CollectedComponent());   // the last registration wins
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.DependentComponent),", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("InlinedDependency(typeof(global::Demo.CollectedComponent)", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Activate
    //--------------------------------------------------------------------------------

    [Fact]
    public void FactoryIsCollectedFromActivateInvocation()
    {
        // Arrange
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            public sealed class ActivatedComponent;

            public sealed class TypeofActivatedComponent;

            public sealed class InterfaceActivatedComponent;

            public static class Setup
            {
                public static object[] Run(GeneratedServiceProvider provider, ServiceProviderScope scope, ITypeActivator activator)
                {
                    return
                    [
                        provider.Activate<ActivatedComponent>(),
                        scope.Activate(typeof(TypeofActivatedComponent)),
                        activator.Activate<InterfaceActivatedComponent>(),
                    ];
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert: all three call shapes (generic / typeof literal / interface reference) produce factories
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.ActivatedComponent)", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.ActivatedComponent())", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.TypeofActivatedComponent)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.InterfaceActivatedComponent)", generated, StringComparison.Ordinal);

        // Activation never joins registrations
        Assert.DoesNotContain("ServiceCollectionServiceExtensions.Add", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("AddGeneratedComponents", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Convention
    //--------------------------------------------------------------------------------

    [Fact]
    public void ConventionMethodBodyIsGenerated()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IFooService;

            public sealed class FooService : IFooService;

            public sealed class PlainService;

            public sealed class OtherComponent;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Scoped, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<global::Demo.FooService>(services);", generated, StringComparison.Ordinal);
        Assert.Contains("services.Add(new global::BunnyTail.DependencyInjection.Internal.ForwardingServiceDescriptor(typeof(global::Demo.IFooService), static provider =>", generated, StringComparison.Ordinal);
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<global::Demo.PlainService>(services);", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("OtherComponent", generated, StringComparison.Ordinal);

        var factories = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("typeof(global::Demo.FooService)", factories, StringComparison.Ordinal);
    }

    [Fact]
    public void ConventionRegistersDirectInterfacesOnly()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IInherited;

            public interface IDirect;

            public abstract class BaseService : IInherited;

            public sealed class DerivedService : BaseService, IDirect;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert: only the directly declared interface is registered
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("global::Demo.IDirect", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("IInherited", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IDerived", "IDerived")]
    [InlineData("IDerived, IBase", "IDerived", "IBase")]
    public void OnlyDeclaredInterfaceIsForwarded(string declared, params string[] expected)
    {
        // Arrange
        var source =
            $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IBase;

            public interface IDerived : IBase;

            [Singleton(WithInterfaces = true)]
            public sealed class FooService : {{declared}};

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, SelectForwardings(result.GeneratedSource("GeneratedComponents.g.cs")));
        Assert.Equal(expected, SelectForwardings(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    [Fact]
    public void LifecycleInterfaceIsNotForwarded()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IFirst;

            public interface ISecond;

            [Singleton(WithInterfaces = true)]
            public sealed class FooService : System.IDisposable, IFirst, System.IAsyncDisposable, IInitializable, ISecond
            {
                public void Dispose()
                {
                }

                public System.Threading.Tasks.ValueTask DisposeAsync() => default;

                public void Initialize()
                {
                }
            }

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["IFirst", "ISecond"], SelectForwardings(result.GeneratedSource("GeneratedComponents.g.cs")));
        Assert.Equal(["IFirst", "ISecond"], SelectForwardings(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    [Theory]
    [InlineData("record FooService : IService;", "IService")]
    [InlineData("record FooService : System.IEquatable<FooService>, IService;", "IService")]
    [InlineData("record FooService : IEquatable<FooService>, IService;", "IEquatable<FooService>", "IService")]
    [InlineData("record FooService : IService, System.IEquatable<int> { public bool Equals(int other) => false; }", "IService", "System.IEquatable<int>")]
    [InlineData("class FooService : IService, System.IEquatable<FooService> { public bool Equals(FooService? other) => false; }", "IService", "System.IEquatable<FooService>")]
    public void EquatableImplementedByRecordIsNotForwarded(string declaration, params string[] expected)
    {
        // Arrange
        var library =
            $$"""
            #nullable enable
            namespace Library;

            public interface IBase;

            public interface IService : IBase;

            public interface IEquatable<T>;

            public sealed {{declaration}}
            """;
        var source =
            $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IBase;

            public interface IService : IBase;

            public interface IEquatable<T>;

            [Singleton(WithInterfaces = true)]
            [Singleton(Key = "primary", WithInterfaces = true)]
            public sealed {{declaration}}

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);
        var libraryResult = GeneratorTestHelper.RunWithLibrary(library, LibraryRegistration);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal([.. expected, .. expected], SelectForwardings(result.GeneratedSource("GeneratedComponents.g.cs")));
        Assert.Equal(expected, SelectForwardings(result.GeneratedSource("Demo_Registrations.g.cs")));
        Assert.Empty(libraryResult.Problems);
        Assert.Equal(expected, SelectForwardings(libraryResult.AllGeneratedText));
    }

    [Fact]
    public void ChainedRegistrationsAreReadInOrder()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IItem;

            public sealed class First : IItem;

            public sealed class Second : IItem;

            public sealed class Third : IItem;

            public sealed class Fourth : IItem;

            public interface IStore<T>;

            public sealed class DefaultStore<T> : IStore<T>;

            public sealed class Store<T> : IStore<T>;

            public sealed class Consumer(IEnumerable<IItem> items, IStore<string> store)
            {
                public IEnumerable<IItem> Items { get; } = items;

                public IStore<string> Store { get; } = store;
            }

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<IItem, First>();
                    services.AddTransient<IItem, Second>().AddTransient<IItem, Third>().AddTransient<Consumer>();
                    services.AddTransient<IItem, Fourth>().AddTransient(typeof(IStore<>), typeof(DefaultStore<>)).AddTransient(typeof(IStore<>), typeof(Store<>));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Empty(result.Problems);
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("[typeof(global::Demo.First), typeof(global::Demo.Second), typeof(global::Demo.Third), typeof(global::Demo.Fourth)]", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Store<string>()", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("new global::Demo.DefaultStore<string>()", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("services.AddTransient(typeof(IStore<>), typeof(Store<>)); services.TryAddTransient(typeof(IStore<>), typeof(OtherStore<>));")]
    [InlineData("services.TryAddTransient(typeof(IStore<>), typeof(OtherStore<>)); services.AddTransient(typeof(IStore<>), typeof(Store<>));")]
    [InlineData("services.TryAddTransient(typeof(IStore<>), typeof(Store<>)); services.TryAddTransient(typeof(IStore<>), typeof(OtherStore<>));")]
    [InlineData("services.AddTransient(typeof(IStore<>), typeof(OtherStore<>)); services.TryAddTransient(typeof(IStore<>), typeof(OtherStore<>)); services.AddTransient(typeof(IStore<>), typeof(Store<>));")]
    [InlineData("services.AddTransient(typeof(IStore<>), typeof(OtherStore<>)).AddTransient(typeof(IStore<>), typeof(Store<>)).TryAddTransient(typeof(IStore<>), typeof(OtherStore<>));")]
    public void TryAddOfOpenGenericDoesNotReplaceRegistration(string registrations)
    {
        // Arrange
        var source = $$"""
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection.Extensions;

            namespace Demo;

            public interface IStore<T>;

            public sealed class Store<T> : IStore<T>;

            public sealed class OtherStore<T> : IStore<T>;

            public sealed class Consumer(IStore<string> store)
            {
                public IStore<string> Store { get; } = store;
            }

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    {{registrations}}
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Empty(result.Problems);
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("new global::Demo.Store<string>()", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("new global::Demo.OtherStore<string>()", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void RegistrationsAtSamePositionOfTwoFilesAreReadInFileOrder()
    {
        // Arrange
        const string declarations = """

            public interface IItem;

            public sealed class Item1 : IItem;

            public sealed class Item2 : IItem;

            public interface IStore<T>;

            public sealed class Store1<T> : IStore<T>;

            public sealed class Store2<T> : IStore<T>;

            public sealed class Consumer(IStore<string> store)
            {
                public IStore<string> Store { get; } = store;
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunIncremental(CreateSetupSource("2") + declarations, CreateSetupSource("1"));

        // Assert
        Assert.Contains("[typeof(global::Demo.Item1), typeof(global::Demo.Item2)]", result.SecondGeneratedText, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Store2<string>()", result.SecondGeneratedText, StringComparison.Ordinal);
    }

    private static string CreateSetupSource(string suffix) =>
        $$"""
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;

        namespace Demo;

        public static class Setup{{suffix}}
        {
            public static void Configure(IServiceCollection services)
            {
                services.AddTransient<IItem, Item{{suffix}}>();
                services.AddTransient(typeof(IStore<>), typeof(Store{{suffix}}<>));
            }
        }
        """;

    [Fact]
    public void ReplaceDoesNotChangeGeneratedFactories()
    {
        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(CreateReplaceSource(string.Empty));
        var replaced = GeneratorTestHelper.CreateRunner().Run(CreateReplaceSource("services.Replace(ServiceDescriptor.Transient<IFoo, OtherFoo>());"));

        // Assert
        Assert.Empty(replaced.Problems);
        Assert.Contains("new global::Demo.Foo()", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.AllGeneratedText, replaced.AllGeneratedText);
    }

    private static string CreateReplaceSource(string registration) =>
        $$"""
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection.Extensions;

        namespace Demo;

        public interface IFoo;

        public sealed class Foo : IFoo;

        public sealed class OtherFoo : IFoo;

        public sealed class Consumer(IFoo foo)
        {
            public IFoo Foo { get; } = foo;
        }

        public static class Setup
        {
            public static void Configure(IServiceCollection services)
            {
                services.AddTransient<IFoo, Foo>();
                services.AddTransient<Consumer>();
                {{registration}}
            }
        }
        """;

    private static IEnumerable<string> SelectForwardings(string generated) =>
        generated
            .Split("ForwardingServiceDescriptor(typeof(")
            .Skip(1)
            .Select(static x => x[..x.IndexOf("), ", StringComparison.Ordinal)]
                .Replace("global::Demo.", string.Empty, StringComparison.Ordinal)
                .Replace("global::Library.", string.Empty, StringComparison.Ordinal)
                .Replace("global::", string.Empty, StringComparison.Ordinal));

    [Fact]
    public void ConventionDefaultRegistersImplementationOnly()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IMarkerA;

            public interface IMarkerB;

            public sealed class SingleFaceViewModel : IMarkerA;

            public sealed class MultiFaceViewModel : IMarkerA, IMarkerB;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "ViewModel$")]
                public static partial IServiceCollection AddViewModels(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert: only the implementation types are registered, whatever the interface count
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::Demo.SingleFaceViewModel>(services);", generated, StringComparison.Ordinal);
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::Demo.MultiFaceViewModel>(services);", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("IMarkerA", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("IMarkerB", generated, StringComparison.Ordinal);

        // Factories are still generated
        var factories = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("typeof(global::Demo.MultiFaceViewModel)", factories, StringComparison.Ordinal);
    }

    [Fact]
    public void ConventionAsReplacesServiceType()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IHandler;

            public sealed class FooHandler : IHandler;

            public sealed class BarHandler : IHandler;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "Handler$", As = typeof(IHandler))]
                public static partial IServiceCollection AddHandlers(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert: every matched class is registered under the shared service type
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::Demo.IHandler, global::Demo.FooHandler>(services);", generated, StringComparison.Ordinal);
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::Demo.IHandler, global::Demo.BarHandler>(services);", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::Demo.FooHandler>(services);", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "", "Singleton<BarService>", "Scoped<FooService>")]
    [InlineData("", ", WithInterfaces = true", "Singleton<BarService>", "Scoped<FooService>", "Scoped<IService> -> FooService")]
    [InlineData("", ", As = typeof(IService)", "Singleton<FooService>", "Singleton<BarService>", "Scoped<IService, FooService>")]
    [InlineData(", As = typeof(IService)", "", "Singleton<IService, FooService>", "Singleton<IService, BarService>", "Scoped<FooService>")]
    [InlineData(", As = typeof(IService)", ", As = typeof(IService)", "Singleton<IService, BarService>", "Scoped<IService, FooService>")]
    [InlineData(", As = typeof(IService)", ", WithInterfaces = true", "Singleton<IService, BarService>", "Scoped<FooService>", "Scoped<IService> -> FooService")]
    [InlineData(", WithInterfaces = true", "", "Scoped<IService> -> FooService", "Singleton<BarService>", "Singleton<IService> -> BarService", "Scoped<FooService>")]
    [InlineData(", WithInterfaces = true", ", As = typeof(FooService)", "Scoped<IService> -> FooService", "Singleton<BarService>", "Singleton<IService> -> BarService", "Scoped<FooService, FooService>")]
    [InlineData(", WithInterfaces = true", ", As = typeof(IService)", "Singleton<FooService>", "Singleton<BarService>", "Singleton<IService> -> BarService", "Scoped<IService, FooService>")]
    [InlineData(", WithInterfaces = true", ", WithInterfaces = true", "Singleton<BarService>", "Singleton<IService> -> BarService", "Scoped<FooService>", "Scoped<IService> -> FooService")]
    public void LaterRegistrationOfSameServiceIsKept(string first, string second, params string[] expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public sealed class FooService : IService;

            public sealed class BarService : IService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$"{{first}})]
                [ComponentRegistration(Lifetime.Scoped, "^Foo"{{second}})]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    [Fact]
    public void LaterRegistrationOfServiceWrittenDifferentlyIsKept()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IStore<T>;

            public sealed class FooService : IStore<(int Id, string Name)>;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                [ComponentRegistration(Lifetime.Scoped, "Service$", As = typeof(IStore<(int, string)>))]
                public static partial IServiceCollection AddDirectLast(this IServiceCollection services);

                [ComponentRegistration(Lifetime.Singleton, "Service$", As = typeof(IStore<(int, string)>))]
                [ComponentRegistration(Lifetime.Scoped, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddForwardingLast(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            ["Singleton<FooService>", "Scoped<IStore<(int, string)>, FooService>", "Scoped<FooService>", "Scoped<IStore<(int Id, string Name)>> -> FooService"],
            SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    [Fact]
    public void EachServiceIsKeptFromLastRegistration()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public interface IStore;

            public sealed class FooService : IService, IStore;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                [ComponentRegistration(Lifetime.Scoped, "Service$", As = typeof(IStore))]
                [ComponentRegistration(Lifetime.Transient, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            ["Transient<IService> -> FooService", "Scoped<IStore, FooService>", "Transient<FooService>"],
            SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    [Fact]
    public void SameServiceIsRegisteredInEachMethodAndByAttribute()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            [Transient]
            public sealed class FooService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "^Foo")]
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                [ComponentRegistration(Lifetime.Scoped, "^Foo")]
                [ComponentRegistration(Lifetime.Scoped, "Service$")]
                public static partial IServiceCollection AddScopedServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["Transient<FooService>"], SelectRegistrations(result.GeneratedSource("GeneratedComponents.g.cs")));
        Assert.Equal(["Singleton<FooService>", "Scoped<FooService>"], SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    [Theory]
    [InlineData("Singleton", "Transient", true)]
    [InlineData("Transient", "Singleton", false)]
    public void LifetimeOfLaterRegistrationIsUsedByInlinedDependency(string first, string second, bool expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService;

            [Transient]
            public sealed class Consumer(FooService service);

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.{{first}}, "Service$")]
                [ComponentRegistration(Lifetime.{{second}}, "^Foo")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, result.GeneratedSource("GeneratedComponents.g.cs").Contains("InlinedDependency(typeof(global::Demo.FooService), typeof(global::Demo.FooService))", StringComparison.Ordinal));
    }

    [Fact]
    public void EnumerableFactoryFollowsOrderOfKeptRegistrations()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IHandler;

            public sealed class FooHandler : IHandler;

            public sealed class BarHandler : IHandler;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Handler$", As = typeof(IHandler))]
                [ComponentRegistration(Lifetime.Transient, "Handler$", As = typeof(IHandler))]
                [ComponentRegistration(Lifetime.Transient, "^Foo", As = typeof(IHandler))]
                public static partial IServiceCollection AddHandlers(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["Transient<IHandler, BarHandler>", "Transient<IHandler, FooHandler>"], SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
        Assert.Matches(@"new global::Demo\.IHandler\[\]\s*\{\s*new global::Demo\.BarHandler\(\),\s*new global::Demo\.FooHandler\(\)", result.GeneratedSource("GeneratedComponents.g.cs"));
    }

    [Fact]
    public void EnumerableFactoryIsNotGeneratedForServiceWithForwarding()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IHandler;

            public sealed class FooHandler : IHandler;

            public sealed class BarHandler : IHandler;

            public sealed class BazHandler : IHandler;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "^(Foo|Bar)Handler$", As = typeof(IHandler))]
                [ComponentRegistration(Lifetime.Transient, "^BazHandler$", WithInterfaces = true)]
                public static partial IServiceCollection AddHandlers(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            ["Transient<IHandler, FooHandler>", "Transient<IHandler, BarHandler>", "Transient<BazHandler>", "Transient<IHandler> -> BazHandler"],
            SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
        Assert.DoesNotContain("RegisterEnumerable(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void PartialClassIsRegisteredOnceByPattern()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            public sealed partial class FooService : IService;

            public sealed partial class FooService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["Singleton<FooService>", "Singleton<IService> -> FooService"], SelectRegistrations(result.GeneratedSource("Demo_Registrations.g.cs")));
    }

    private static IEnumerable<string> SelectRegistrations(string generated) =>
        Regex.Matches(
                generated.Replace("global::Demo.", string.Empty, StringComparison.Ordinal),
                @"ServiceCollectionServiceExtensions\.Add(\w+<.+>)\(services\);|ForwardingServiceDescriptor\(typeof\((.+)\), static .+\.Resolve\(provider, typeof\((.+)\)\), .+\.(\w+), typeof\(\3\)\)\);")
            .Select(static x => x.Groups[1].Success ? x.Groups[1].Value : $"{x.Groups[4].Value}<{x.Groups[2].Value}> -> {x.Groups[3].Value}");

    [Fact]
    public void ConventionServicesAreInlinedAndEnumerated()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IHandler;

            public sealed class FooHandler : IHandler;

            public sealed class BarHandler : IHandler;

            public interface IFormatter;

            public sealed class FooFormatter : IFormatter;

            [Transient]
            public sealed class Consumer(IFormatter formatter);

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "Handler$", As = typeof(IHandler))]
                [ComponentRegistration(Lifetime.Transient, "Formatter$", As = typeof(IFormatter))]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        Assert.Empty(result.Diagnostics(["BTDI"]));

        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("InlinedDependency(typeof(global::Demo.IFormatter), typeof(global::Demo.FooFormatter))", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.IHandler[]", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void ConventionMethodsOnSameClassShareOneOutputFile()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService;

            public sealed class BarRepository;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                [ComponentRegistration(Lifetime.Scoped, "Repository$")]
                internal static partial IServiceCollection AddRepositories(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("public static partial global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddServices", generated, StringComparison.Ordinal);
        Assert.Contains("internal static partial global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddRepositories", generated, StringComparison.Ordinal);
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<global::Demo.FooService>(services);", generated, StringComparison.Ordinal);
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<global::Demo.BarRepository>(services);", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void ConventionMethodKeepsDeclaredAccessibility()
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
                private static partial IServiceCollection AddServices(this IServiceCollection services);

                public static IServiceCollection Use(this IServiceCollection services) => services.AddServices();
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("private static partial global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddServices", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Ignore interface
    //--------------------------------------------------------------------------------

    [Fact]
    public void IgnoredInterfaceIsExcludedFromRegistration()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IKept;

            public interface IIgnored;

            [Singleton(WithInterfaces = true)]
            public sealed class AttributeComponent : IKept, IIgnored;

            [Singleton(Key = "primary", WithInterfaces = true)]
            public sealed class KeyedComponent : IKept, IIgnored;

            public sealed class ConventionService : IIgnored;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner("Demo.IIgnored").VerifyCompiles().Run(source);

        // Assert
        var components = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("services.Add(new global::BunnyTail.DependencyInjection.Internal.ForwardingServiceDescriptor(typeof(global::Demo.IKept), static provider =>", components, StringComparison.Ordinal);
        Assert.Contains("services.Add(new global::BunnyTail.DependencyInjection.Internal.ForwardingServiceDescriptor(typeof(global::Demo.IKept), \"primary\", static (provider, key) =>", components, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Demo.IIgnored", components, StringComparison.Ordinal);

        var registrations = result.GeneratedSource("Demo_Registrations.g.cs");
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<global::Demo.ConventionService>(services);", registrations, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Demo.IIgnored", registrations, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Demo.IFirst,Demo.I画面")]
    [InlineData("Demo.IFirst, Demo.I画面")]
    [InlineData("Demo.IFirst;\r\n    Demo.I画面;")]
    public void IgnoredInterfacesAreSeparatedByCommaOrSemicolon(string ignoreInterface)
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IFirst;

            public interface I画面;

            public interface IKept;

            [Singleton(WithInterfaces = true)]
            public sealed class Component : IFirst, I画面, IKept;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner(ignoreInterface).VerifyCompiles().Run(source);

        // Assert
        var components = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("typeof(global::Demo.IKept)", components, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Demo.IFirst", components, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Demo.I画面", components, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IStore<string?>", "Demo.IStore<string>")]
    [InlineData("IStore<string?>", "Demo.IStore<string?>")]
    [InlineData("IStore<delegate*<string?>[]>", "Demo.IStore<delegate*<string>[]>")]
    public void IgnoredInterfaceIsMatchedWithOrWithoutNullableAnnotation(string interfaceName, string ignoreInterface)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IStore<T>;

            public interface IKept;

            [Singleton(WithInterfaces = true)]
            public sealed unsafe class Component : {{interfaceName}}, IKept;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner(ignoreInterface).WithAssemblyName("Demo").WithAllowUnsafe().Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["IKept"], SelectForwardings(result.GeneratedSource("GeneratedComponents.g.cs")));
    }

    [Theory]
    [InlineData("Singleton")]
    [InlineData("Singleton(Key = \"primary\")")]
    [InlineData("Singleton(As = typeof(IFoo), WithInterfaces = true)")]
    [InlineData("Singleton(As = typeof(IFoo), Key = \"primary\", WithInterfaces = true)")]
    public void InterfaceIsNotForwardedByDefaultOrWithAs(string attribute)
    {
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IFoo;

            [{{attribute}}]
            public sealed class Foo : IFoo;
            """;

        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        Assert.DoesNotContain("ForwardingServiceDescriptor", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Diagnostics
    //--------------------------------------------------------------------------------

    [Fact]
    public void KeyedFactoryIsGeneratedWithServiceKeyInjection()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IKeyed;

            [Singleton(As = typeof(IKeyed), Key = "primary")]
            public sealed class KeyedComponent([ServiceKey] string key) : IKeyed;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("RegisterKeyed(", generated, StringComparison.Ordinal);
        Assert.Contains("static (provider, key) =>", generated, StringComparison.Ordinal);
        Assert.Contains("(string)key!", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AddTransient<Component>()", 0)]
    [InlineData("AddKeyedTransient<Component>(1)", 1)]
    public void FactoryWithServiceKeyIsGeneratedForKeyedRegistration(string registration, int expected)
    {
        // Arrange
        var source = $$"""
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class Component([ServiceKey] object key)
            {
                public object Key => key;
            }

            public static class Registrations
            {
                public static void Configure(IServiceCollection services) => services.{{registration}};
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, Regex.Count(result.AllGeneratedText, "GeneratedFactoryRegistry.Register"));
    }

    [Fact]
    public void LiteralKeyedInjectPropertyKeepsTheUnkeyedFactory()
    {
        // Arrange: a literal key needs no resolving key, so the unkeyed factory can carry it
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ILeaf;

            [Singleton(As = typeof(ILeaf), Key = "right")]
            public sealed class Leaf : ILeaf;

            [Transient]
            public sealed class Consumer
            {
                [Inject(Key = "right")]
                public ILeaf Right { get; set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("GeneratedFactoryRegistry.Register(", generated, StringComparison.Ordinal);
        Assert.Contains("Right = scope.ResolveKeyedService<global::Demo.ILeaf>(\"right\"),", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyedFactoryCarriesTheInjectKeyOfItsProperty()
    {
        // Arrange: [Inject(Key)] names its own key, independent of the key the component is registered under
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ILeaf;

            [Singleton(As = typeof(ILeaf), Key = "right")]
            public sealed class Leaf : ILeaf;

            public interface IConsumer;

            [Transient(As = typeof(IConsumer), Key = "left")]
            public sealed class Consumer : IConsumer
            {
                [Inject(Key = "right")]
                public ILeaf Leaf { get; set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("RegisterKeyed(", generated, StringComparison.Ordinal);
        Assert.Contains("Leaf = scope.ResolveKeyedService<global::Demo.ILeaf>(\"right\"),", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"primary\"", "\"primary\"")]
    [InlineData("1L", "1L")]
    [InlineData("Kind.B", "global::Demo.Kind.B")]
    [InlineData("(Kind)5", "(global::Demo.Kind)(5)")]
    [InlineData("typeof(ILeaf)", "typeof(global::Demo.ILeaf)")]
    [InlineData("typeof(IStore<>)", "typeof(global::Demo.IStore<>)")]
    public void KeyThatCanBeWrittenIsWritten(string key, string expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ILeaf;

            internal enum Kind { A, B }

            internal interface IStore<T>;

            [Singleton(Key = {{key}}, WithInterfaces = true)]
            public sealed class Leaf : ILeaf;

            [Transient]
            public sealed class Consumer([FromKeyedServices({{key}})] ILeaf leaf)
            {
                public ILeaf Constructed { get; } = leaf;

                [Inject(Key = {{key}})]
                public ILeaf Injected { get; set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Empty(result.Problems);
        Assert.Contains($"AddKeyedSingleton<global::Demo.Leaf>(services, {expected});", generated, StringComparison.Ordinal);
        Assert.Contains($"ForwardingServiceDescriptor(typeof(global::Demo.ILeaf), {expected}, ", generated, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(generated, Regex.Escape($"scope.ResolveKeyedService<global::Demo.ILeaf>({expected})")));
        Assert.DoesNotContain("GetCustomAttributes", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void NullKeyIsTreatedAsNoKey()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ILeaf;

            [Singleton(As = typeof(ILeaf), Key = null)]
            public sealed class Leaf : ILeaf;

            [Transient]
            public sealed class Consumer([FromKeyedServices(null)] ILeaf leaf)
            {
                public ILeaf Constructed { get; } = leaf;

                [Inject(Key = null)]
                public ILeaf Injected { get; set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Demo.ILeaf, global::Demo.Leaf>(services);", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.Consumer),", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Keyed", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyReadFromAttributeIsSharedWithForwarding()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IFoo;

            public interface IBar;

            [Transient]
            [Transient(Key = Kind.B, WithInterfaces = true, Tracking = DisposableTracking.Disabled)]
            public sealed class Component : IFoo, IBar
            {
                private enum Kind { A, B }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Empty(result.Problems);
        Assert.Contains(
            "var serviceKey = ((global::BunnyTail.DependencyInjection.TransientAttribute)typeof(global::Demo.Component).GetCustomAttributes(typeof(global::BunnyTail.DependencyInjection.TransientAttribute), false)[1]).Key;",
            generated,
            StringComparison.Ordinal);
        Assert.Contains("AddKeyedTransient<global::Demo.Component>(services, serviceKey, global::BunnyTail.DependencyInjection.DisposableTracking.Disabled);", generated, StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(global::Demo.IFoo), serviceKey, ", generated, StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(global::Demo.IBar), serviceKey, ", generated, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(generated, "GetCustomAttributes"));
    }

    //--------------------------------------------------------------------------------
    // Transient inline expansion
    //--------------------------------------------------------------------------------

    [Fact]
    public void TransientDependenciesAreInlined()
    {
        // Arrange
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Transient]
            public sealed class Leaf;

            [Transient]
            public sealed class Branch(Leaf leaf);

            [Transient]
            public sealed class Root(Branch a, Branch b);

            [Singleton]
            public sealed class Shared;

            [Transient]
            public sealed class DisposableLeaf : IDisposable
            {
                public void Dispose()
                {
                }
            }

            [Transient]
            public sealed class Mixed(Shared shared, Leaf leaf, DisposableLeaf disposable);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("new global::Demo.Branch(new global::Demo.Leaf()),", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Branch(new global::Demo.Leaf()));", generated, StringComparison.Ordinal);

        Assert.Contains("[new global::BunnyTail.DependencyInjection.Internal.InlinedDependency(typeof(global::Demo.Branch), typeof(global::Demo.Branch))],", generated, StringComparison.Ordinal);

        Assert.Contains("global::System.Runtime.CompilerServices.Unsafe.As<global::Demo.Shared>(dependencies[0])!", generated, StringComparison.Ordinal);
        Assert.Contains("[new global::BunnyTail.DependencyInjection.Internal.DependencyPlan(typeof(global::Demo.Shared), typeof(global::Demo.Shared)), new global::BunnyTail.DependencyInjection.Internal.DependencyPlan(typeof(global::Demo.DisposableLeaf))],", generated, StringComparison.Ordinal);
        Assert.Contains("static (provider, dependencies) =>", generated, StringComparison.Ordinal);
        Assert.Contains("global::System.Runtime.CompilerServices.Unsafe.As<global::BunnyTail.DependencyInjection.Internal.DependencyAccessor>(dependencies[1])!.GetValue<global::Demo.DisposableLeaf>(scope)", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Mixed(", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Expanded Add*
    //--------------------------------------------------------------------------------

    [Fact]
    public void ExpandedAddShapesGenerateFactories()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection.Extensions;

            namespace Demo;

            public interface IThing;

            public sealed class ThingA : IThing;

            public sealed class ThingB : IThing;

            public sealed class ThingC : IThing;

            public sealed class ThingD : IThing;

            public sealed class SelfThing;

            public static class Registrations
            {
                public static void Register(IServiceCollection services)
                {
                    services.AddTransient(typeof(IThing), typeof(ThingA));
                    services.TryAddEnumerable(ServiceDescriptor.Transient<IThing, ThingB>());
                    services.AddKeyedSingleton<IThing, ThingC>("key");
                    services.Add(ServiceDescriptor.Singleton<IThing, ThingD>());
                    services.AddSingleton(typeof(SelfThing));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.ThingA)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.ThingB)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.ThingD)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.SelfThing)", generated, StringComparison.Ordinal);
        var keyedIndex = generated.IndexOf("RegisterKeyed(", StringComparison.Ordinal);
        Assert.True((keyedIndex >= 0) && (generated.IndexOf("typeof(global::Demo.ThingC)", keyedIndex, StringComparison.Ordinal) > keyedIndex));

        Assert.DoesNotContain("RegisterEnumerable(", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void TrackingOverloadsGenerateFactories()
    {
        // Arrange: the DisposableTracking overloads register through TrackingServiceDescriptor, so the container still constructs the type
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ITracked;

            public sealed class TrackedA : ITracked, IDisposable
            {
                public void Dispose()
                {
                }
            }

            public sealed class TrackedB : ITracked;

            public sealed class TrackedC : ITracked;

            public sealed class TrackedD : ITracked;

            public sealed class TrackedE : ITracked;

            public sealed class SelfTracked;

            public static class Registrations
            {
                public static void Register(IServiceCollection services)
                {
                    services.AddTransient<TrackedA>(DisposableTracking.Disabled);
                    services.AddTransient<ITracked, TrackedB>(DisposableTracking.Enabled);
                    services.AddTransient(typeof(ITracked), typeof(TrackedC), DisposableTracking.Disabled);
                    services.AddKeyedTransient<ITracked, TrackedD>("key", DisposableTracking.Disabled);
                    services.AddTransient(typeof(SelfTracked), DisposableTracking.Disabled);
                    services.AddTransient<ITracked>(static _ => new TrackedE(), DisposableTracking.Disabled);   // factory registrations are not collected
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.TrackedA)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.TrackedB)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.TrackedC)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.SelfTracked)", generated, StringComparison.Ordinal);
        var keyedIndex = generated.IndexOf("RegisterKeyed(", StringComparison.Ordinal);
        Assert.True((keyedIndex >= 0) && (generated.IndexOf("typeof(global::Demo.TrackedD)", keyedIndex, StringComparison.Ordinal) > keyedIndex));

        Assert.DoesNotContain("typeof(global::Demo.TrackedE)", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Factory generation
    //--------------------------------------------------------------------------------

    [Fact]
    public void GenerateComponentFactoryEmitsFactoryWithoutRegistration()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Demo.Uncontrolled))]

            namespace Demo;

            public sealed class Dependency;

            public sealed class Uncontrolled
            {
                public Uncontrolled(Dependency dependency)
                {
                    Dependency = dependency;
                }

                public Dependency Dependency { get; }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.Uncontrolled)", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Uncontrolled(", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("ServiceCollectionServiceExtensions.Add", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void PostConstructOfAnotherAttributeIsIgnored()
    {
        // Arrange
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class OtherAttribute : Attribute
            {
                public string? PostConstruct { get; set; }
            }

            [Other(PostConstruct = nameof(Reset))]
            [Transient(PostConstruct = nameof(Setup))]
            public sealed class Component
            {
                public void Setup()
                {
                }

                public void Reset()
                {
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains(".Setup();", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain(".Reset();", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateComponentFactoryEmitsPostConstruct()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Demo.Uncontrolled), PostConstruct = "Prepare")]

            namespace Demo;

            public sealed class Uncontrolled
            {
                public bool Prepared { get; private set; }

                public void Prepare() => Prepared = true;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("instance.Prepare();", generated, StringComparison.Ordinal);
        Assert.Contains("RegisterInitializer(typeof(global::Demo.Uncontrolled), \"Prepare\")", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Assembly scoped
    //--------------------------------------------------------------------------------

    [Fact]
    public void AssemblyScopedConventionRegistersExternalTypes()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "^MultiLeafA$", Assembly = "BunnyTail.DependencyInjection.Tests")]
                public static partial IServiceCollection AddExternal(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestRunner.For<DependencyInjectionGenerator>()
            .WithAssemblyName("Demo")
            .WithReference(typeof(SingletonAttribute).Assembly)
            .WithReference(typeof(IServiceCollection).Assembly)
            .WithReference(typeof(GeneratorOutputTests).Assembly)
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("Demo_Registrations.g.cs");

        Assert.Contains("global::BunnyTail.DependencyInjection.Tests.Components.MultiLeafA", generated, StringComparison.Ordinal);
        var components = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("typeof(global::BunnyTail.DependencyInjection.Tests.Components.MultiLeafA)", components, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IDerived", "IDerived")]
    [InlineData("IBase, IDerived", "IBase", "IDerived")]
    [InlineData("IBase, IDerived, IOther", "IBase", "IDerived", "IOther")]
    [InlineData("IOther, IDerived", "IOther", "IDerived")]
    [InlineData("IDerived, IOther, IRoot", "IDerived", "IOther")]
    [InlineData("IItems", "IItems")]
    [InlineData("IItems, IStore<int>", "IItems", "IStore<int>")]
    public void InheritedInterfaceInReferencedAssemblyIsNotForwarded(string declared, params string[] expected)
    {
        // Arrange
        var library =
            $$"""
            #nullable enable
            namespace Library;

            public interface IRoot;

            public interface IBase : IRoot;

            public interface IDerived : IBase;

            public interface IOther;

            public interface IStore<T>;

            public interface IItems : IStore<(int Id, string? Name)>;

            public sealed class FooService : {{declared}};
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, LibraryRegistration);
        var projectResult = GeneratorTestHelper.RunWithLibrary(library, LibraryRegistration, isProject: true);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, SelectForwardings(result.AllGeneratedText));
        Assert.Empty(projectResult.Problems);
        Assert.Equal(result.AllGeneratedText, projectResult.AllGeneratedText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileLocalClassInReferencedAssemblyIsNotRegistered(bool isProject)
    {
        // Arrange
        const string library =
            """
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Demo")]

            namespace Library;

            internal sealed class FooService;

            file sealed class LocalService;
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, LibraryRegistration, isProject);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Library.FooService>(services);", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalService", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void AsInheritedInterfaceInReferencedAssemblyIsRegistered()
    {
        // Arrange
        const string library =
            """
            namespace Library;

            public interface IBase;

            public interface IDerived : IBase;

            public sealed class FooService : IDerived;
            """;
        const string source =
            """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", Assembly = "Library", As = typeof(Library.IBase))]
                public static partial IServiceCollection AddLibrary(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Library.IBase, global::Library.FooService>(services);", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void NamespaceOfKeywordInReferencedAssemblyIsMatched()
    {
        // Arrange
        const string library =
            """
            namespace Library.@event;

            public sealed class FooService;
            """;
        const string source =
            """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", Assembly = "Library", Namespace = "Library.event")]
                public static partial IServiceCollection AddLibrary(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Library.@event.FooService>(services);", result.AllGeneratedText, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Module aggregation
    //--------------------------------------------------------------------------------

    [Fact]
    public void ModuleMarkerIsEmittedForAttributeComponents()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class AppComponent;
            """;

        // Act
        var result = GeneratorTestRunner.For<DependencyInjectionGenerator>()
            .WithAssemblyName("Demo")
            .WithReference(typeof(SingletonAttribute).Assembly)
            .WithReference(typeof(IServiceCollection).Assembly)
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("[assembly: global::BunnyTail.DependencyInjection.ComponentModule(typeof(global::Demo.GeneratedComponents))]", generated, StringComparison.Ordinal);
        Assert.Contains("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddGeneratedComponents(", generated, StringComparison.Ordinal);
        Assert.Contains("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection RegisterComponents(", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void ReferencedModulesAreAggregatedIntoAddGeneratedComponents()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class AppComponent;
            """;

        // Act
        var result = GeneratorTestRunner.For<DependencyInjectionGenerator>()
            .WithAssemblyName("Demo")
            .WithReference(typeof(SingletonAttribute).Assembly)
            .WithReference(typeof(IServiceCollection).Assembly)
            .WithReference(typeof(GeneratorOutputTests).Assembly)
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("global::BunnyTail.DependencyInjection.Tests.GeneratedComponents.RegisterComponents(services);", generated, StringComparison.Ordinal);
        var moduleCall = generated.IndexOf("global::BunnyTail.DependencyInjection.Tests.GeneratedComponents.RegisterComponents(services);", StringComparison.Ordinal);
        var selfCall = generated.IndexOf("        RegisterComponents(services);", StringComparison.Ordinal);
        Assert.True((moduleCall >= 0) && (selfCall > moduleCall));

        // The per-module unit is not an extension method, so it never appears in IServiceCollection completion
        Assert.DoesNotContain("RegisterComponents(this global::", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Enumerable
    //--------------------------------------------------------------------------------

    [Fact]
    public void EnumerableFactoryIsGeneratedForAllTransientElements()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IMulti;

            public sealed class Multi1 : IMulti;

            public sealed class Multi2 : IMulti;

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<IMulti, Multi1>();
                    services.AddTransient<IMulti, Multi2>();
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("RegisterEnumerable(", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.IMulti),", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.IMulti[]", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Multi1(),", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Open generic
    //--------------------------------------------------------------------------------

    [Fact]
    public void ClosedGenericFactoriesAreDiscoveredFromConstructorDependencies()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>;

            public sealed class Consumer(IRepository<int> repository)
            {
                public IRepository<int> Repository { get; } = repository;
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
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.Repository<int>)", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Repository<int>())", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosedGenericFactoriesAreGeneratedFromOpenGenericRegistrations()
    {
        // Arrange
        const string source = """
            using System;

            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>
            {
            }

            public sealed class Repository<T> : IRepository<T>
            {
            }

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                }

                public static void Use(IServiceProvider provider)
                {
                    _ = provider.GetService(typeof(IRepository<string>));
                    _ = provider.GetService(typeof(IRepository<int>));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("typeof(global::Demo.Repository<string>)", generated, StringComparison.Ordinal);
        Assert.Contains("typeof(global::Demo.Repository<int>)", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Repository<string>())", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void NamesOfKeywordAreSupported()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo.@event;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>;

            [Transient(PostConstruct = "base")]
            public sealed class Component(IRepository<int> repository)
            {
                public IRepository<int> Repository { get; } = repository;

                public void @base()
                {
                }
            }

            public sealed class FooService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", Namespace = "Demo.event")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("instance.@base();", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.Contains("new global::Demo.@event.Repository<int>())", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ClosedGenericFactoriesAreGeneratedFromUsagesOfEachFile()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>;

            public static class Setup
            {
                public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
            }

            public sealed class First(IRepository<int> repository)
            {
                public IRepository<int> Repository { get; } = repository;
            }
            """;

        const string addedSource = """
            namespace Demo;

            public sealed class Second(IRepository<string> repository)
            {
                public IRepository<string> Repository { get; } = repository;
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunIncremental(source, addedSource);

        // Assert
        Assert.Contains("new global::Demo.Repository<int>())", result.SecondGeneratedText, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Repository<string>())", result.SecondGeneratedText, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Initialization
    //--------------------------------------------------------------------------------

    [Fact]
    public void InitializationCallbacksAreEmitted()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton(PostConstruct = nameof(Setup))]
            public sealed class WithMethod
            {
                public void Setup()
                {
                }
            }

            [Transient]
            public sealed class WithInterface : IInitializable
            {
                public void Initialize()
                {
                }
            }

            [Transient]
            public sealed class Parent(WithInterface dependency);
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("instance.Setup();", generated, StringComparison.Ordinal);
        Assert.Contains("((global::BunnyTail.DependencyInjection.IInitializable)instance).Initialize();", generated, StringComparison.Ordinal);

        Assert.DoesNotContain("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::BunnyTail.DependencyInjection.IInitializable>", generated, StringComparison.Ordinal);

        Assert.Contains(".GetValue<global::Demo.WithInterface>(scope)", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void InstanceRegistrationIsNotTreatedAsSelfRegistration()
    {
        // Arrange: Value is registered by instance, so the container never constructs it
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class Value
            {
                public Value(int a, int b)
                {
                    _ = a;
                    _ = b;
                }
            }

            public sealed class Consumer
            {
                public Consumer(Value value)
                {
                    Value = value;
                }

                public Value Value { get; }
            }

            public static class Registrations
            {
                public static void Register(IServiceCollection services)
                {
                    services.AddSingleton(new Value(1, 2));
                    services.AddTransient<Consumer>();
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert: the consumer resolves the instance through the accessor, not through a generated factory
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        Assert.Contains("DependencyPlan(typeof(global::Demo.Value))", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("DependencyPlan(typeof(global::Demo.Value), typeof(global::Demo.Value))", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("new global::Demo.Value(", generated, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Type made by another generator
    //--------------------------------------------------------------------------------

    [Fact]
    public void ClassUsingTypeMadeByAnotherGeneratorIsWrittenToOwnFile()
    {
        // Arrange
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            using Alias = System.Collections.Generic.List<int>;

            namespace Demo
            {
                using Other;

                [Singleton]
                public sealed class Plain;

                [Transient(As = typeof(IMade))]
                public sealed class Component(Made value, Plain plain) : IMade;

                [Scoped(WithInterfaces = true)]
                public sealed class Leading : IMade;
            }

            namespace Other
            {
                public sealed class Known;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace Demo { public interface IMade; public sealed class Made; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            """
            // <auto-generated />
            #nullable enable
            #pragma warning disable CS0612, CS0618, CS8631, CS8634, CS8714

            using global::System;
            using global::BunnyTail.DependencyInjection;

            namespace Demo;

            using global::Other;

            internal static class Component__Generated
            {
                [global::System.Runtime.CompilerServices.ModuleInitializer]
                internal static void InitializeGeneratedFactories()
                {
                    global::BunnyTail.DependencyInjection.Internal.GeneratedFactoryRegistry.Register(
                        typeof(global::Demo.Component),
                        [typeof(Made), typeof(global::Demo.Plain)],
                        [],
                        [new global::BunnyTail.DependencyInjection.Internal.DependencyPlan(typeof(Made)), new global::BunnyTail.DependencyInjection.Internal.DependencyPlan(typeof(global::Demo.Plain), typeof(global::Demo.Plain))],
                        static (provider, dependencies) =>
                        {
                            var scope = (global::BunnyTail.DependencyInjection.ServiceProviderScope)provider;
                            var instance = new global::Demo.Component(
                                global::System.Runtime.CompilerServices.Unsafe.As<global::BunnyTail.DependencyInjection.Internal.DependencyAccessor>(dependencies[0])!.GetValue<Made>(scope),
                                global::System.Runtime.CompilerServices.Unsafe.As<global::Demo.Plain>(dependencies[1])!);
                            return instance;
                        });
                }

                internal static void RegisterComponent0(global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
                {
                    global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<IMade, global::Demo.Component>(services);
                }
            }

            """,
            result.GeneratedSource("Demo_Component_Generated.g.cs"),
            ignoreLineEndingDifferences: true);
        Assert.Contains("global::Demo.Component__Generated.RegisterComponent0(services);", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("Made", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ServiceOfPatternMadeByAnotherGeneratorIsWrittenWithUsingsOfMethod()
    {
        // Arrange
        const string source = """
            namespace Demo
            {
                using BunnyTail.DependencyInjection;
                using Microsoft.Extensions.DependencyInjection;
                using Other;

                public static partial class Registrations
                {
                    [ComponentRegistration(Lifetime.Transient, "Service$", As = typeof(IMade))]
                    public static partial IServiceCollection AddServices(this IServiceCollection services);
                }
            }

            namespace Demo.Services
            {
                public sealed class FooService : Other.IMade;

                public sealed class BarService : Other.IMade;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource("namespace Other; public interface IMade;").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains(".AddTransient<IMade, global::Demo.Services.FooService>(services);", result.GeneratedSource("Demo_Registrations_Generated.g.cs"), StringComparison.Ordinal);
        Assert.Contains(".AddTransient<IMade, global::Demo.Services.BarService>(services);", result.GeneratedSource("Demo_Registrations_Generated.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Transient] public sealed class Component(Demo.Made value);")]
    [InlineData("[Transient(As = typeof(Demo.IMade))] public sealed class Component : Demo.IMade;")]
    [InlineData("[Transient(WithInterfaces = true)] public sealed class Component : IKnown, Demo.IMade;")]
    public void ClassUsingTypeMadeByAnotherGeneratorWithNamespaceIsWrittenToSharedFile(string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IKnown;

            {{declaration}}
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace Demo { public interface IMade; public sealed class Made; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["GeneratedComponents.g.cs"], result.GeneratedSources.Keys);
    }

    [Fact]
    public void FileNamesOfTypesMadeByAnotherGeneratorDoNotCollide()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo
            {
                using Other;

                [Transient(As = typeof(IMade))]
                public sealed partial class Component : IMade;
            }

            namespace Demo
            {
                public sealed partial class Component(Made value);

                [Transient]
                public sealed class component(Made value);
            }

            namespace Other
            {
                public sealed class Known;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace Demo { public interface IMade; public sealed class Made; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("internal static class Component__Generated\n", result.GeneratedSource("Demo_Component_Generated.g.cs").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("internal static class component__Generated2\n", result.GeneratedSource("Demo_component_Generated2.g.cs").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("internal static class Component__Generated3\n", result.GeneratedSource("Demo_Component_Generated3.g.cs").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("global::Demo.Component__Generated3.RegisterComponent0(services);", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ReferencedClassWithMissingTypeHasNoFactory()
    {
        // Arrange
        const string librarySource = """
            using System.Collections.Generic;

            using BunnyTail.DependencyInjection;

            namespace Library;

            public sealed class ByParameter(Third.IHidden? value = null)
            {
                public ByParameter(Third.IHidden first, object second)
                    : this(first)
                {
                }
            }

            public sealed class BySequence(IEnumerable<Third.IHidden> value);

            public sealed class ByProperty
            {
                [Inject]
                public Third.IHidden Value { get; set; } = default!;
            }

            public sealed class PlainParameter(object value);
            """;
        const string source = """
            using BunnyTail.DependencyInjection;
            using Library;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static class Registrations
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<ByParameter>();
                    services.AddTransient<BySequence>();
                    services.AddTransient<ByProperty>();
                    services.AddTransient<PlainParameter>();
                }
            }
            """;
        var third = new GeneratorTestRunner().WithAssemblyName("Third").Run("namespace Third; public interface IHidden;");
        var library = GeneratorTestHelper.CreateRunner().WithAssemblyName("Library").WithReference(third.CreateReference()).Run(librarySource);

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithReference(library.CreateReference()).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("typeof(global::Library.PlainParameter)", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Library.By", result.AllGeneratedText, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Trimming
    //--------------------------------------------------------------------------------

    [Theory]
    [InlineData("", "[Transient]", "")]
    [InlineData("", "[Transient(Key = 1)]", "")]
    [InlineData("", "", "public static void Configure(IServiceCollection services) => services.AddTransient<IComponent, Component>();")]
    [InlineData("", "", "public static void Configure(IServiceCollection services) => services.TryAddKeyedTransient(typeof(Component), 1);")]
    [InlineData("", "", "public static void Configure(IServiceCollection services) => services.TryAddEnumerable(ServiceDescriptor.Transient<IComponent, Component>());")]
    [InlineData("", "", "public static object Create(ITypeActivator activator) => activator.Activate<Component>();")]
    [InlineData("", "", "[ComponentRegistration(Lifetime.Transient, \"Component$\")] public static partial IServiceCollection AddComponents(this IServiceCollection services);")]
    [InlineData("[assembly: GenerateComponentFactory(typeof(Demo.Component))]", "", "")]
    public void InjectPropertyIsPreserved(string target, string attribute, string member)
    {
        // Arrange
        var source = CreateInjectSource(target, attribute, string.Empty, member);

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("GeneratedFactoryRegistry.Register", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.Equal(["Leaf, Demo.Component, Demo"], GetPreservedMembers(result));
    }

    [Theory]
    [InlineData("[Transient]", "")]
    [InlineData("[Transient(Key = 1)]", "")]
    [InlineData("", "public static void Configure(IServiceCollection services) => services.AddTransient<IComponent, Component>();")]
    [InlineData("", "public static void Configure(IServiceCollection services) => services.TryAddKeyedTransient(typeof(Component), 1);")]
    [InlineData("", "public static void Configure(IServiceCollection services) => services.TryAddEnumerable(ServiceDescriptor.Transient<IComponent, Component>());")]
    [InlineData("", "public static object Create(ITypeActivator activator) => activator.Activate<Component>();")]
    [InlineData("", "[ComponentRegistration(Lifetime.Transient, \"Component$\")] public static partial IServiceCollection AddComponents(this IServiceCollection services);")]
    public void InjectPropertyIsPreservedWithoutGeneratedFactory(string attribute, string member)
    {
        // Arrange
        var source = CreateInjectSource(string.Empty, attribute, "(int count = 0)", member);

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("GeneratedFactoryRegistry.Register", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.Equal(["Leaf, Demo.Component, Demo"], GetPreservedMembers(result));
    }

    private static string CreateInjectSource(string target, string attribute, string parameters, string member) =>
        $$"""
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection.Extensions;

        {{target}}

        namespace Demo;

        public interface IComponent;

        {{attribute}}
        public sealed class Component{{parameters}} : IComponent
        {
            [Inject]
            public IServiceScopeFactory Leaf { get; set; } = default!;
        }

        public static partial class Setup
        {
            {{member}}
        }
        """;

    private static string[] GetPreservedMembers(GeneratorTestResult result) =>
        [.. Regex.Matches(result.GeneratedSource("GeneratedComponents.g.cs"), """DynamicDependency\("(.+)"\)""").Select(static x => x.Groups[1].Value.Replace("\"", string.Empty, StringComparison.Ordinal))];

    [Theory]
    [InlineData("[Singleton] public sealed class Component : Base; public class Base { [Inject] public Leaf Leaf { get; set; } = default!; }", "Leaf, Demo.Base, Demo")]
    [InlineData("[Singleton] public sealed class Component : Middle { public override Leaf Leaf => base.Leaf; } public class Middle : Base { [Inject] public override Leaf Leaf => base.Leaf; } public class Base { public virtual Leaf Leaf { get; set; } = default!; }", "Leaf, Demo.Component, Demo", "Leaf, Demo.Middle, Demo", "Leaf, Demo.Base, Demo")]
    [InlineData("[Singleton] public sealed class Component : Base<Leaf>; public class Base<T> { [Inject] public T Leaf { get; set; } = default!; }", "Leaf, Demo.Base`1, Demo")]
    [InlineData("[Singleton] public sealed class First : Base; [Singleton] public sealed class Second : Base; public class Base { [Inject] public Leaf Leaf { get; set; } = default!; }", "Leaf, Demo.Base, Demo")]
    [InlineData("[Singleton(PostConstruct = \"Setup\")] public sealed class Component { [Inject] public Leaf Leaf { get; set; } = default!; public void Setup() { } }", "Leaf, Demo.Component, Demo", "Setup(), Demo.Component, Demo")]
    [InlineData("[Scoped(PostConstruct = \"Setup\")] public sealed class Component : Base; public class Base { public void Setup() { } }", "Setup(), Demo.Base, Demo")]
    [InlineData("[Singleton(PostConstruct = \"Setup\")] public sealed class Component : Base { public void Setup() { } } public class Base { [Inject] public Leaf Leaf { get; set; } = default!; }", "Leaf, Demo.Base, Demo", "Setup(), Demo.Component, Demo")]
    [InlineData("[Singleton(PostConstruct = \"Setup\")] public sealed class Component : Base { [Inject] public Leaf First { get; set; } = default!; } public class Base { [Inject] public Leaf Second { get; set; } = default!; public void Setup() { } }", "Second, Demo.Base, Demo", "Setup(), Demo.Base, Demo", "First, Demo.Component, Demo")]
    [InlineData("[Singleton] public sealed class Component : Base { private new Leaf Leaf { get; set; } = default!; } public class Base { [Inject] public Leaf Leaf { get; set; } = default!; }", "Leaf, Demo.Base, Demo")]
    [InlineData("[Singleton] public sealed class Component : Base { public new void Leaf() { } } public class Base { [Inject] public Leaf Leaf { get; set; } = default!; }")]
    [InlineData("[Singleton, Marker(PostConstruct = \"Setup\")] public sealed class Component { public void Setup() { } } public sealed class MarkerAttribute : System.Attribute { public string? PostConstruct { get; set; } }")]
    [InlineData("[Singleton] public sealed partial class Component { public readonly int Size; [Inject] public Leaf Leaf { get; set; } = default!; }", "Leaf, Demo.Component, Demo")]
    [InlineData("public sealed class Component { [Inject] public Leaf Leaf { get; } = default!; } public static class Factory { public static object Create(ITypeActivator activator) => activator.Activate<Component>(); }", "Leaf, Demo.Component, Demo")]
    [InlineData("[Singleton(PostConstruct = \"Setup\")] public sealed class Component<T>(int count = 0) { public int Count => count; public void Setup() { } } public static class Factory { public static object Create(ITypeActivator activator) => activator.Activate<Component<int>>(); }", "Setup(), Demo.Component`1, Demo")]
    [InlineData("[Singleton] public sealed class Component { [Inject] public static Leaf First { get; set; } = default!; [Inject] internal Leaf Second { get; set; } = default!; [Inject] public Leaf this[int index] { get => default!; set { } } public Leaf Third { get; set; } = default!; }")]
    public void PreservedMemberIsNamedByDeclaration(string declaration, params string[] expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class Leaf;

            {{declaration}}
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, GetPreservedMembers(result));
    }

    [Theory]
    [InlineData("sealed class Component", "Leaf, Demo.Component, Demo", "Setup(), Demo.Component, Demo")]
    [InlineData("sealed class Component : Base; public class Base", "Leaf, Demo.Base, Demo", "Setup(), Demo.Base, Demo")]
    public void PostConstructOfGenerateComponentFactoryIsPreserved(string declaration, params string[] expected)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Demo.Component), PostConstruct = "Setup")]

            namespace Demo;

            public {{declaration}}
            {
                [Inject]
                public IServiceScopeFactory Leaf { get; set; } = default!;

                public void Setup()
                {
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, GetPreservedMembers(result));
    }

    [Fact]
    public void PreservedMemberUsesAssemblyNameWithoutConversion()
    {
        // Arrange
        var source = CreateInjectSource(string.Empty, "[Transient]", string.Empty, string.Empty);

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("My-App.1st").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("namespace My_App._1st;", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.Equal(["Leaf, Demo.Component, My-App.1st"], GetPreservedMembers(result));
    }

    [Fact]
    public void MembersOfClassUsingTypeMadeByAnotherGeneratorArePreserved()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;
            using Other;

            [assembly: GenerateComponentFactory(typeof(Demo.Component), PostConstruct = "Setup")]

            namespace Demo;

            public sealed class Component(Made value)
            {
                public Made Value => value;

                [Inject]
                public IServiceScopeFactory Leaf { get; set; } = default!;

                public void Setup()
                {
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithGeneratedSource("namespace Other; public sealed class Made;").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("GeneratedFactoryRegistry.Register(", result.GeneratedSource("Demo_Component_Generated.g.cs"), StringComparison.Ordinal);
        Assert.Equal(["Leaf, Demo.Component, Demo", "Setup(), Demo.Component, Demo"], GetPreservedMembers(result));
    }

    [Fact]
    public void MemberDeclaredInAnotherAssemblyIsPreserved()
    {
        // Arrange
        const string library = "namespace Library; public class Base { public virtual object Leaf { get; set; } = default!; public void Setup() { } }";
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton(PostConstruct = "Setup")]
            public sealed class Component : Library.Base
            {
                [Inject]
                public override object Leaf => base.Leaf;
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, source);

        // Assert
        Assert.Equal(["Leaf, Demo.Component, Demo", "Leaf, Library.Base, Library", "Setup(), Library.Base, Library"], GetPreservedMembers(result));
    }

    [Fact]
    public void MemberOfImplementationInAnotherAssemblyIsPreserved()
    {
        // Arrange
        const string library = "using BunnyTail.DependencyInjection; namespace Library; public class Component { [Inject] public object Leaf { get; set; } = default!; public void Setup() { } }";
        const string source = """
            using BunnyTail.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Library.Component), PostConstruct = "Setup")]

            namespace Demo;

            public static class Factory
            {
                public static object Create(ITypeActivator activator) => activator.Activate<Library.Component>();
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, source);

        // Assert
        Assert.Equal(["Leaf, Library.Component, Library", "Setup(), Library.Component, Library"], GetPreservedMembers(result));
    }

    [Theory]
    [InlineData("services.AddTransient(typeof(IRepository<>), typeof(Repository<>));")]
    [InlineData("services.AddKeyedTransient(typeof(IRepository<>), 1, typeof(Repository<>));")]
    [InlineData("services.AddTransient<IRepository<T>, Repository<T>>();")]
    [InlineData("services.AddTransient<IRepository<T[]>, Repository<T[]>>();")]
    [InlineData("services.AddTransient(typeof(IRepository<>), typeof(Repository<>)); _ = typeof(IRepository<string>); services.AddTransient<Repository<object>>();")]
    public void MembersOfOpenGenericImplementationArePreserved(string registration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            [Transient(PostConstruct = "Setup")]
            public sealed class Repository<T> : IRepository<T>
            {
                [Inject]
                public IServiceScopeFactory Leaf { get; set; } = default!;

                public void Setup()
                {
                }
            }

            public static class Registrations
            {
                public static void Configure<T>(IServiceCollection services)
                {
                    {{registration}}
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().VerifyCompiles().Run(source);

        // Assert
        Assert.Equal(["Leaf, Demo.Repository`1, BunnyTail.DependencyInjection.Tests", "Setup(), Demo.Repository`1, BunnyTail.DependencyInjection.Tests"], GetPreservedMembers(result));
    }

    [Theory]
    [InlineData("sealed class Repository<T> : Base, IRepository<T>; public class Base { [Inject] public object Leaf { get; set; } = default!; }", "Leaf, Demo.Base, Demo")]
    [InlineData("sealed class Repository<T> : Base, IRepository<T> { public override object Leaf => base.Leaf; } public class Base { [Inject] public virtual object Leaf { get; set; } = default!; }", "Leaf, Demo.Repository`1, Demo", "Leaf, Demo.Base, Demo")]
    [InlineData("sealed class Repository<T> : Library.Base<T>, IRepository<T>;", "Leaf, Library.Base`1, Library")]
    [InlineData("sealed record Repository<T>([property: Inject] object Leaf) : IRepository<T>;", "Leaf, Demo.Repository`1, Demo")]
    [InlineData("sealed partial class Repository<T> : IRepository<T>; public sealed partial class Repository<T> { [Inject] public object Leaf { get; set; } = default!; }", "Leaf, Demo.Repository`1, Demo")]
    [InlineData("sealed class Repository<T> : IRepository<T> { [BunnyTail.DependencyInjection.InjectAttribute] public object Leaf { get; set; } = default!; }", "Leaf, Demo.Repository`1, Demo")]
    [InlineData("sealed partial class Repository<T> : IRepository<T> { public void Setup() { } } [Transient(PostConstruct = \"Setup\")] public sealed partial class Repository<T>;", "Setup(), Demo.Repository`1, Demo")]
    [InlineData("sealed class Repository<T> : IRepository<T> { [Inject] public static object Leaf { get; set; } = default!; }")]
    public void MemberOfOpenGenericImplementationIsNamedByDeclaration(string declaration, params string[] expected)
    {
        // Arrange
        const string library = "using BunnyTail.DependencyInjection; namespace Library; public class Base<T> { [Inject] public T Leaf { get; set; } = default!; }";
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public {{declaration}}

            public static class Registrations
            {
                public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, GetPreservedMembers(result));
    }

    [Fact]
    public void OpenGenericImplementationWithoutReflectedMemberGeneratesNothing()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>;

            public static class Registrations
            {
                public static void Configure(IServiceCollection services) => services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Empty(result.AllGeneratedText);
    }

    //--------------------------------------------------------------------------------
    // Order
    //--------------------------------------------------------------------------------

    [Theory]
    [InlineData("<global::Demo.", "Component>(services)")]
    [InlineData("<global::Demo.", "Service>(services)")]
    [InlineData("new global::Demo.", "Item()")]
    public void OutputOrderFollowsFilePathAndPosition(string prefix, string suffix)
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            [Scoped]
            public sealed class ThirdComponent;

            [Singleton]
            public sealed class FourthComponent;

            public sealed class ThirdService;

            public sealed class FourthService;

            public sealed class ThirdItem;

            public sealed class FourthItem;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<ThirdItem>();
                    services.AddTransient<FourthItem>();
                }
            }
            """;

        const string addedSource = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            [Transient]
            public sealed class FirstComponent;

            [Singleton]
            public sealed class SecondComponent;

            public sealed class FirstService;

            public sealed class SecondService;

            public sealed class FirstItem;

            public sealed class SecondItem;

            public static class Setup
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddTransient<FirstItem>();
                    services.AddTransient<SecondItem>();
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunIncremental(source, addedSource);

        // Assert
        string[] names = ["First", "Second", "Third", "Fourth"];
        var positions = names.Select(x => result.SecondGeneratedText.IndexOf($"{prefix}{x}{suffix}", StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void ConventionOrderFollowsPositionAcrossNamespaces()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            public sealed class FirstService;

            namespace Demo
            {
                public sealed class SecondService;
            }

            public sealed class ThirdService;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("Registrations.g.cs");

        string[] names = ["FirstService", "Demo.SecondService", "ThirdService"];
        var positions = names.Select(x => generated.IndexOf($".AddSingleton<global::{x}>(services)", StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void LifetimesOnSameClassAreRegisteredInOrder()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Transient]
            [Scoped]
            [Singleton]
            public sealed class Component;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .VerifyCompiles()
            .Run(source);

        // Assert
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");

        string[] lifetimes = ["Singleton", "Scoped", "Transient"];
        var positions = lifetimes.Select(x => generated.IndexOf($".Add{x}<global::Demo.Component>(services)", StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }
}
