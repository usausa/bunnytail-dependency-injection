namespace BunnyTail.DependencyInjection.Tests;

using System.Text.RegularExpressions;

using SourceGenerateHelper.Testing;

public sealed class GeneratedCodeTests
{
    private static string Compact(string text) => Regex.Replace(text, @"\s+", string.Empty);

    [Fact]
    public void InjectPropertiesOfBaseClassAndInitAndRequiredAreSetInInitializer()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            public abstract class ViewModelBase
            {
                [Inject]
                public INavigator Navigator { get; set; } = default!;
            }

            [Transient]
            public sealed class MainViewModel : ViewModelBase;

            [Transient]
            public sealed class InitViewModel
            {
                [Inject]
                public INavigator Navigator { get; init; } = default!;
            }

            [Transient]
            public sealed class RequiredViewModel
            {
                [Inject]
                public required INavigator Navigator { get; set; }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        var generated = Compact(result.GeneratedSource("GeneratedComponents.g.cs"));
        Assert.Contains("newglobal::Demo.MainViewModel(){Navigator=", generated, StringComparison.Ordinal);
        Assert.Contains("newglobal::Demo.InitViewModel(){Navigator=", generated, StringComparison.Ordinal);
        Assert.Contains("newglobal::Demo.RequiredViewModel(){Navigator=", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public virtual INavigator Navigator { get; set; }", "[Inject] public override INavigator Navigator => base.Navigator;")]
    [InlineData("public virtual INavigator Navigator { get; init; }", "[Inject] public override INavigator Navigator => base.Navigator;")]
    [InlineData("[Inject] public virtual INavigator Navigator { get; set; }", "public override INavigator Navigator => base.Navigator;")]
    [InlineData("[Inject] public virtual INavigator Navigator { get; set; }", "public override INavigator Navigator { get => base.Navigator; set => base.Navigator = value; }")]
    public void OverriddenInjectPropertyIsSetInInitializer(string baseProperty, string property)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            public abstract class ViewModelBase
            {
                {{baseProperty}} = default!;
            }

            [Transient]
            public sealed class ViewModel : ViewModelBase
            {
                {{property}}
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("newglobal::Demo.ViewModel(){Navigator=", Compact(result.GeneratedSource("GeneratedComponents.g.cs")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Inject] public virtual INavigator Navigator { get; set; } = default!;")]
    [InlineData("[System.ComponentModel.Browsable(false)] [BunnyTail.DependencyInjection.Inject] public virtual INavigator Navigator { get; set; } = default!;")]
    [InlineData("[System.ComponentModel.Browsable(false), global::BunnyTail.DependencyInjection.InjectAttribute] public virtual INavigator Navigator { get; set; } = default!;")]
    [InlineData("[Inject] public virtual partial INavigator Navigator { get; set; } public virtual partial INavigator Navigator { get => navigator; set => navigator = value; }")]
    [InlineData("public virtual partial INavigator Navigator { get; set; } [Inject] public virtual partial INavigator Navigator { get => navigator; set => navigator = value; }")]
    public void InjectPropertyOfRootClassIsSetInInitializer(string property)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            public abstract partial class Root
            {
                protected INavigator navigator = default!;

                {{property}}
            }

            public abstract class ViewModelBase : Root
            {
                public override INavigator Navigator { get; set; } = default!;
            }

            [Transient]
            public sealed class ViewModel : ViewModelBase
            {
                public override INavigator Navigator => base.Navigator;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("newglobal::Demo.ViewModel(){Navigator=", Compact(result.GeneratedSource("GeneratedComponents.g.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void InjectAttributeOfOverrideIsUsedBeforeBase()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator), Key = "primary")]
            public sealed class Navigator : INavigator;

            public abstract class ViewModelBase
            {
                [Inject(Key = "secondary")]
                public virtual INavigator Navigator { get; set; } = default!;
            }

            [Transient]
            public sealed class ViewModel : ViewModelBase
            {
                [Inject(Key = "primary")]
                public override INavigator Navigator { get; set; } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("\"primary\"", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("\"secondary\"", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InjectPropertyOfReferencedClassIsSetInInitializer(bool isProject)
    {
        // Arrange
        const string library = """
            namespace Library;

            public interface INavigator;

            public abstract class ViewModelBase
            {
                [BunnyTail.DependencyInjection.Inject]
                public virtual INavigator Navigator { get; set; } = default!;
            }
            """;
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton(As = typeof(Library.INavigator))]
            public sealed class Navigator : Library.INavigator;

            [Transient]
            public sealed class ViewModel : Library.ViewModelBase
            {
                public override Library.INavigator Navigator { get => base.Navigator; set => base.Navigator = value; }
            }
            """;

        // Act
        var result = GeneratorTestHelper.RunWithLibrary(library, source, isProject);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("newglobal::Demo.ViewModel(){Navigator=", Compact(result.GeneratedSource("GeneratedComponents.g.cs")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Other.Inject]")]
    [InlineData("[System.ComponentModel.Description(\"Inject\")]")]
    public void OverrideOfPropertyWithAnotherAttributeIsNotInjected(string attribute)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public static class Other
            {
                public sealed class InjectAttribute : System.Attribute;
            }

            [Singleton]
            public sealed class Navigator;

            public abstract class ViewModelBase
            {
                {{attribute}}
                public virtual Navigator? Navigator { get; set; }
            }

            [Transient]
            public sealed class ViewModel : ViewModelBase
            {
                public override Navigator? Navigator { get; set; }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        var generated = Compact(result.GeneratedSource("GeneratedComponents.g.cs"));
        Assert.Contains("newglobal::Demo.ViewModel()", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Navigator=", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void TypeWithRequiredMemberOtherThanInjectHasNoGeneratedFactory()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Transient]
            public sealed class Holder
            {
                public required string Name { get; set; }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("new global::Demo.Holder(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void RegistrationChainedAfterGeneratedComponentsIsCollected()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IChained;

            public sealed class Chained : IChained;

            public sealed class Other;

            [Singleton]
            public sealed class Component;

            public static class Setup
            {
                public static IServiceCollection Configure(IServiceCollection services) =>
                    services.AddGeneratedComponents().AddSingleton<IChained, Chained>().AddTransient<Other>();
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        var generated = result.GeneratedSource("GeneratedComponents.g.cs");
        Assert.Contains("new global::Demo.Chained()", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Demo.Other()", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void RegistrationMethodRepeatsDeclaration()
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
                public static partial IServiceCollection AddRenamed(this IServiceCollection collection);

                [ComponentRegistration(Lifetime.Singleton, "Service$")]
                internal static partial IServiceCollection AddGeneric<T>(this IServiceCollection services)
                    where T : class;
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void RegistrationClassesWithSimilarNamesDoNotCollide()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace App_Data
            {
                public sealed class FooService;

                public static partial class Registrations
                {
                    [ComponentRegistration(Lifetime.Singleton, "Service$")]
                    public static partial IServiceCollection AddDataServices(this IServiceCollection services);
                }
            }

            namespace App
            {
                public static partial class Data_Registrations
                {
                    [ComponentRegistration(Lifetime.Singleton, "Service$", Namespace = "App_Data")]
                    public static partial IServiceCollection AddAppServices(this IServiceCollection services);
                }
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void AssemblyNameThatIsNotNamespaceIsConverted()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class Component;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("My-App.1st").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("namespace My_App._1st;", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void NullableTypeArgumentsCompileWithoutWarning()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IStore<T>;

            [Singleton(As = typeof(IStore<string?>))]
            public sealed class Store : IStore<string?>;

            [Transient]
            public sealed class UsesStore(IStore<string?> store)
            {
                public IStore<string?> Store { get; } = store;

                [Inject]
                public IStore<string?> Injected { get; set; } = default!;
            }

            [Transient]
            public sealed class UsesStoreTransient(IStore<string?> store)
            {
                public IStore<string?> Store { get; } = store;
            }

            [Transient]
            public sealed class Wrapper(UsesStoreTransient inner, IStore<string?> direct)
            {
                public object Inner { get; } = inner;

                public object Direct { get; } = direct;
            }

            public interface IKeyed<T>;

            [Singleton(WithInterfaces = true)]
            public sealed class KeyedStore : IKeyed<string?>;
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void NullableReferenceDependenciesCompileWithoutWarning()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface ILocalizer;

            [Scoped(As = typeof(ILocalizer))]
            public sealed class Localizer : ILocalizer;

            public interface IStore;

            [Singleton(As = typeof(IStore))]
            public sealed class Store : IStore;

            [Scoped]
            public sealed class UsesNullable(ILocalizer? localizer, IStore? store)
            {
                public ILocalizer? Localizer { get; } = localizer;

                public IStore? Store { get; } = store;

                [Inject]
                public ILocalizer? Injected { get; set; }
            }
            """;

        // Act
        var problems = GeneratorTestHelper.GetProblemIds(source);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void RecordComponentIsRegistered()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IClock;

            [Singleton(As = typeof(IClock))]
            public sealed class SystemClock : IClock;

            [Singleton]
            public sealed record RecordService(IClock Clock);

            public sealed record RecordHandler;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Transient, "Handler$")]
                public static partial IServiceCollection AddHandlers(this IServiceCollection services);
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Demo.RecordService>(services)", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.Contains("AddTransient<global::Demo.RecordHandler>(services)", result.GeneratedSource("Demo_Registrations.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void RegistrationIsNotTakenByUserExtensionMethod()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class FooService;

            public static class UserExtensions
            {
                public static IServiceCollection AddSingleton<T>(this IServiceCollection services)
                    where T : class => services;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<global::Demo.FooService>(services)", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ObsoleteMembersCompileWithoutWarning()
    {
        // Arrange
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            [Obsolete("old")]
            [Singleton]
            public sealed class OldService;

            [Obsolete("old")]
            public static class OldOuter
            {
                [Singleton]
                public sealed class Inner;
            }

            [Singleton]
            public sealed class RemovedConstructor
            {
                [Obsolete("removed", true)]
                public RemovedConstructor()
                {
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("new global::Demo.RemovedConstructor(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public virtual INavigator Navigator { get; [Obsolete(\"removed\", true)] set; }", "[Inject] public override INavigator Navigator => base.Navigator;")]
    [InlineData("public virtual INavigator Navigator { get; [Obsolete(\"removed\", true)] set; }", "[Inject] public override INavigator Navigator { get; set; } = default!;")]
    [InlineData("public INavigator Other { get; set; }", "[Inject] public INavigator Navigator { get; [Obsolete(\"removed\", true)] set; } = default!;")]
    [InlineData("[Obsolete(\"removed\", true)] public virtual INavigator Navigator { get; set; }", "[Obsolete] [Inject] public override INavigator Navigator { get; set; } = default!;")]
    [InlineData("[Obsolete(\"removed\", true)] public virtual INavigator Navigator { get; set; }", "#pragma warning disable CS0672\n[Inject] public override INavigator Navigator { get; set; } = default!;")]
    public void ObsoleteErrorSetterOfInjectPropertyHasNoGeneratedFactory(string baseProperty, string property)
    {
        // Arrange
        var source = $$"""
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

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
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("new global::Demo.ViewModel(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public sealed class ViewModel { [Inject] [Old(\"removed\", true)] public INavigator Navigator { get; set; } = default!; }")]
    [InlineData("public sealed class ViewModel : Middle { [Inject] public override INavigator Navigator { get; set; } = default!; }")]
    [InlineData("public sealed record ViewModel([property: Inject] [property: Obsolete(\"removed\", true)] INavigator Navigator);")]
    [InlineData("public sealed partial class ViewModel { private INavigator navigator = default!; [Inject] public partial INavigator Navigator { get; set; } public partial INavigator Navigator { get => navigator; [Obsolete(\"removed\", true)] set => navigator = value; } }")]
    public void ObsoleteErrorSetterIsFoundOnEveryDeclaration(string declaration)
    {
        // Arrange
        var source = $$"""
            using System;

            using BunnyTail.DependencyInjection;

            using Old = System.ObsoleteAttribute;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            public abstract class Root
            {
                public virtual INavigator Navigator { get; [Obsolete("removed", true)] set; } = default!;
            }

            public abstract class Middle : Root
            {
                public override INavigator Navigator { get; set; } = default!;
            }

            [Transient]
            {{declaration}}
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("new global::Demo.ViewModel(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("get; [Obsolete] set;")]
    [InlineData("get; [Obsolete(\"old\", false)] set;")]
    [InlineData("[Obsolete(\"removed\", true)] get; set;")]
    [InlineData("get; [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] set;")]
    public void SetterWithoutObsoleteErrorIsSetInInitializer(string accessors)
    {
        // Arrange
        var source = $$"""
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            [Transient]
            public sealed class ViewModel
            {
                [Inject]
                public INavigator Navigator { {{accessors}} } = default!;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("newglobal::Demo.ViewModel(){Navigator=", Compact(result.GeneratedSource("GeneratedComponents.g.cs")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Obsolete(\"removed\", true)] public sealed class RemovedService;")]
    [InlineData("[Obsolete(\"removed\", true)] public static class Outer { public sealed class RemovedService; }")]
    public void ObsoleteErrorClassIsNotMatchedByPattern(string declaration)
    {
        // Arrange
        var source = $$"""
            using System;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class FooService;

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
        Assert.Contains("AddSingleton<global::Demo.FooService>(services)", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("RemovedService", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[System.Obsolete(\"removed\", true)] public sealed class RemovedService;")]
    [InlineData("[System.Obsolete(\"removed\", true)] public static class Outer { public sealed class RemovedService; }")]
    public void ObsoleteErrorClassInReferencedAssemblyIsNotMatchedByPattern(string declaration)
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static partial class Registrations
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", Assembly = "Library")]
                public static partial IServiceCollection AddServices(this IServiceCollection services);
            }
            """;
        var library = new GeneratorTestRunner().WithAssemblyName("Library").Run("namespace Library; public sealed class FooService; " + declaration).CreateReference();

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithReference(library).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Library.FooService>(services)", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("RemovedService", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void ClassInOuterClassWithAnotherObsoleteAttributeIsRegistered()
    {
        // Arrange
        const string source = """
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class ObsoleteAttribute(string message, bool error) : Attribute
            {
                public string Message => message;

                public bool Error => error;
            }

            [Obsolete("note", true)]
            public static class Outer
            {
                [Singleton]
                public sealed class Inner;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("AddSingleton<global::Demo.Outer.Inner>(services)", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public sealed record Made;")]
    [InlineData("public readonly record struct Made;")]
    public void NullableTypeMadeByAnotherGeneratorIsInjected(string declaration)
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            [Transient]
            public sealed class Constructed(Made? value)
            {
                public Made? Value { get; } = value;
            }

            [Transient]
            public sealed class Injected
            {
                [Inject]
                public Made? Value { get; set; }
            }

            [Transient]
            public sealed class Holder(Constructed constructed, Injected injected, [FromKeyedServices("a")] Made? keyed)
            {
                public object?[] Values => [constructed.Value, injected.Value, keyed];
            }

            public static class Entry
            {
                public static string Run()
                {
                    var type = typeof(Injected).GetProperty("Value")!.PropertyType;
                    var services = new ServiceCollection().AddGeneratedComponents();
                    services.Add(new ServiceDescriptor(type, new Made()));
                    services.Add(new ServiceDescriptor(type, "a", new Made()));
                    using var provider = services.BuildGeneratedServiceProvider();
                    var statuses = provider.CreateFactoryReport().Where(static x => x.ServiceType.Namespace == "Demo").Select(static x => $"{x.ServiceType.Name}={x.Status}");
                    return String.Join(", ", [.. statuses, .. provider.GetRequiredService<Holder>().Values]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithGeneratedSource(declaration).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("Constructed=Generated, Injected=Generated, Holder=Generated, Made { }, Made { }, Made { }", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("HiddenKind.B")]
    [InlineData("typeof(Hidden)")]
    [InlineData("typeof(List<Hidden[]>)")]
    [InlineData("LocalKind.B")]
    [InlineData("typeof(Made)")]
    [InlineData("MadeKind.B")]
    [InlineData("(object)MadeKind.B")]
    public void KeyThatCannotBeWrittenIsReadFromAttribute(string key)
    {
        // Arrange
        var source = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ILeaf;

            public interface IService;

            file enum LocalKind { A, B }

            public static class Outer
            {
                private enum HiddenKind { A, B }

                private sealed class Hidden;

                [Singleton(As = typeof(ILeaf))]
                public sealed class OtherLeaf : ILeaf;

                [Singleton(As = typeof(ILeaf), Key = {{key}})]
                public sealed class Leaf : ILeaf;

                [Singleton(Key = {{key}}, WithInterfaces = true)]
                public sealed class Service : IService;

                [Transient]
                public sealed class Constructed([FromKeyedServices({{key}})] ILeaf leaf)
                {
                    public ILeaf Leaf { get; } = leaf;
                }

                [Transient]
                public sealed class Injected
                {
                    [Inject(Key = {{key}})]
                    public ILeaf Leaf { get; set; } = default!;
                }

                public static string Run()
                {
                    var services = GeneratedComponents.RegisterComponents(new ServiceCollection());
                    using var provider = services.BuildGeneratedServiceProvider();
                    var keys = services.Where(static x => x.IsKeyedService).Select(static x => $"{x.ServiceType.Name}={Equals(x.ServiceKey, {{key}})}");
                    var statuses = provider.CreateFactoryReport().Where(static x => x.ServiceKey is null).Select(static x => $"{x.ServiceType.Name}={x.Status}");
                    object[] resolved = [provider.GetRequiredService<Constructed>().Leaf, provider.GetRequiredService<Injected>().Leaf];
                    var isShared = ReferenceEquals(provider.GetRequiredKeyedService<IService>({{key}}), provider.GetRequiredKeyedService<Service>({{key}}));
                    return String.Join(", ", [.. keys, .. statuses, .. resolved.Select(static x => x.GetType().Name), isShared]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Demo")
            .WithGeneratedSource("namespace Demo; public sealed class Made; public enum MadeKind { A, B }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            "ILeaf=True, Service=True, IService=True, ILeaf=Generated, Constructed=RuntimeFallback, Injected=RuntimeFallback, Leaf, Leaf, True",
            result.LoadAssembly().GetType("Demo.Outer")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void ArrayKeyIsReadFromAttribute()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public sealed class Leaf(object? key)
            {
                public object? Key { get; } = key;
            }

            [Singleton(Key = new[] { 1, 2 })]
            public sealed class Component;

            [Transient]
            public sealed class Constructed([FromKeyedServices(new[] { 1, 2 })] Leaf leaf)
            {
                public Leaf Leaf { get; } = leaf;
            }

            [Transient]
            public sealed class Injected
            {
                [Inject(Key = new[] { 1, 2 })]
                public Leaf Leaf { get; set; } = default!;
            }

            public static class Entry
            {
                public static string Run()
                {
                    var services = new ServiceCollection().AddGeneratedComponents();
                    services.AddKeyedTransient(KeyedService.AnyKey, static (_, key) => new Leaf(key));
                    using var provider = services.BuildGeneratedServiceProvider();
                    object?[] keys =
                    [
                        services.Single(static x => x.ServiceType == typeof(Component)).ServiceKey,
                        provider.GetRequiredService<Constructed>().Leaf.Key,
                        provider.GetRequiredService<Injected>().Leaf.Key
                    ];
                    return String.Join(", ", keys.Select(static x => String.Join("-", (int[])x!)));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("1-2, 1-2, 1-2", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void KeyMadeByAnotherGeneratorIsNotTakenAsInheritedKey()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface ILeaf;

            [Singleton(As = typeof(ILeaf), Key = "a")]
            public sealed class Inherited : ILeaf;

            [Singleton(As = typeof(ILeaf), Key = MadeKind.B)]
            public sealed class Expected : ILeaf;

            [Transient(Key = "a")]
            public sealed class Constructed([FromKeyedServices(MadeKind.B)] ILeaf leaf)
            {
                public ILeaf Leaf { get; } = leaf;
            }

            [Transient(Key = "a")]
            public sealed class Injected
            {
                [Inject(Key = MadeKind.B)]
                public ILeaf Leaf { get; set; } = default!;
            }

            public static class Entry
            {
                public static string Run()
                {
                    using var provider = new ServiceCollection().AddGeneratedComponents().BuildGeneratedServiceProvider();
                    return provider.GetRequiredKeyedService<Constructed>("a").Leaf.GetType().Name + ", " + provider.GetRequiredKeyedService<Injected>("a").Leaf.GetType().Name;
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithGeneratedSource("namespace Demo; public enum MadeKind { A, B }").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("Expected, Expected", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void KeyOfEachAttributeIsReadFromThatAttribute()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public static class Outer
            {
                private enum Kind { A, B, C, D }

                [Singleton(Key = Kind.A)]
                [Transient(Key = Kind.B)]
                [Singleton(Key = "text")]
                public sealed partial class Component;

                [Transient(Key = Kind.C)]
                [Singleton(Key = Kind.D)]
                public sealed partial class Component;

                public static string Run() =>
                    String.Join(", ", GeneratedComponents.RegisterComponents(new ServiceCollection()).Select(static x => $"{x.Lifetime}={x.ServiceKey}"));
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("Singleton=A, Singleton=text, Transient=B, Singleton=D, Transient=C", result.LoadAssembly().GetType("Demo.Outer")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("T[]")]
    public void RegistrationWithTypeParameterHasNoGeneratedFactory(string argument)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            [Singleton]
            public sealed class FooService;

            public sealed class Repository<T>;

            public static class Setup
            {
                public static void Configure<T>(IServiceCollection services) => services.AddTransient<Repository<{{argument}}>>();
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("Repository", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void InterfaceMadeByAnotherGeneratorIsForwarded()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IService;

            [Singleton(WithInterfaces = true)]
            public sealed class Component : IService, IMade;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithGeneratedSource("namespace Demo; public interface IMade;").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("ForwardingServiceDescriptor(typeof(IMade), ", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }
}
