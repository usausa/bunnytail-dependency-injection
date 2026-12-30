namespace BunnyTail.DependencyInjection.Tests;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;

using SourceGenerateHelper.Testing;

public sealed class GeneratedCodeTests
{
    private const string MadeTypes = """
        namespace Demo
        {
            public interface IMade;

            public interface IMade<T>;

            public sealed class MadeOf<T> : IMade<T>;

            public sealed class Made
            {
                public sealed class Inner;
            }
        }

        namespace Other
        {
            public interface IOther;

            public sealed class OtherMade;
        }
        """;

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
    [InlineData("", "private new object Navigator => new();", true)]
    [InlineData("", "public new object Navigator => new();", false)]
    [InlineData("public new object Navigator => new();", "", false)]
    public void HiddenInjectPropertyIsNotSetInInitializer(string baseProperty, string property, bool isSet)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface INavigator;

            [Singleton(As = typeof(INavigator))]
            public sealed class Navigator : INavigator;

            public abstract class RootViewModel
            {
                [Inject]
                public INavigator Navigator { get; set; } = default!;
            }

            public abstract class ViewModelBase : RootViewModel
            {
                {{baseProperty}}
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
        Assert.Equal(isSet, Compact(result.GeneratedSource("GeneratedComponents.g.cs")).Contains("newglobal::Demo.ViewModel(){Navigator=", StringComparison.Ordinal));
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

    [Theory]
    [InlineData("public required string Name { get; set; }", "")]
    [InlineData("public required string Name;", "")]
    [InlineData("", "public required string Name { get; set; }")]
    [InlineData("[Inject] public required ITypeActivator Activator { get; set; } public required string Name { get; set; }", "")]
    public void TypeWithRequiredMemberOtherThanInjectHasNoGeneratedFactory(string member, string baseMember)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public abstract class Base
            {
                {{baseMember}}
            }

            [Transient]
            public sealed class Holder : Base
            {
                {{member}}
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

    [Theory]
    [InlineData("string?", "class")]
    [InlineData("string?", "IComparable<T>")]
    [InlineData("string?", "notnull")]
    [InlineData("int?", "notnull")]
    public void NullableArgumentOfConstrainedOpenGenericCompilesWithoutWarning(string argument, string constraint)
    {
        // Arrange
        var source = $$"""
            #nullable enable
            using System;
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>
                where T : {{constraint}};

            [Scoped]
            public sealed class Component(IRepository<{{argument}}> repository)
            {
                public object Repository { get; } = repository;
            }

            public static class Setup
            {
                public static void Configure(IServiceCollection services) => services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains($"new global::Demo.Repository<{argument}>(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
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
    [InlineData("public sealed class ViewModel { [Obsolete(\"removed\", true)] public void Setup() { } }")]
    [InlineData("public sealed class ViewModel { [Old(\"removed\", true)] public void Setup() { } }")]
    [InlineData("public sealed class ViewModel : Root;")]
    [InlineData("public sealed class ViewModel : Root { public override void Setup() { } }")]
    [InlineData("public sealed class ViewModel : Middle { public override void Setup() { } }")]
    [InlineData("public sealed class ViewModel : PartialRoot { public override void Setup() { } }")]
    [InlineData("public sealed class ViewModel : Library.Root { public override void Setup() { } }")]
    public void ObsoleteErrorPostConstructHasNoGeneratedFactory(string declaration)
    {
        // Arrange
        var source = $$"""
            #pragma warning disable CS0672
            using System;

            using BunnyTail.DependencyInjection;

            using Old = System.ObsoleteAttribute;

            namespace Demo;

            public abstract class Root
            {
                [Obsolete("removed", true)]
                public virtual void Setup() { }
            }

            public abstract class Middle : Root
            {
                public override void Setup() { }
            }

            public abstract partial class PartialRoot
            {
                public virtual partial void Setup();
            }

            public abstract partial class PartialRoot
            {
                [Obsolete("removed", true)]
                public virtual partial void Setup() { }
            }

            [Transient(PostConstruct = "Setup")]
            [Transient(PostConstruct = "Setup", Key = "primary")]
            {{declaration}}
            """;
        var library = new GeneratorTestRunner().WithAssemblyName("Library").Run("namespace Library; public abstract class Root { [System.Obsolete(\"removed\", true)] public virtual void Setup() { } }").CreateReference();

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").WithReference(library).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("new global::Demo.ViewModel(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public virtual void Setup() { }", "public override void Setup() { }")]
    [InlineData("[Obsolete] public virtual void Setup() { }", "[Obsolete] public override void Setup() { }")]
    [InlineData("[Obsolete(\"old\", false)] public virtual void Setup() { }", "[Obsolete] public override void Setup() { }")]
    [InlineData("[System.ComponentModel.Description(\"Note\")] public virtual void Setup() { }", "public override void Setup() { }")]
    [InlineData("[Obsolete(\"removed\", true)] public virtual void Setup() { }", "public new void Setup() { }")]
    public void PostConstructWithoutObsoleteErrorIsCalledByGeneratedFactory(string baseMethod, string method)
    {
        // Arrange
        var source = $$"""
            using System;

            using BunnyTail.DependencyInjection;

            namespace Demo;

            public abstract class ViewModelBase
            {
                {{baseMethod}}
            }

            [Transient(PostConstruct = "Setup")]
            public sealed class ViewModel : ViewModelBase
            {
                {{method}}
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("new global::Demo.ViewModel(", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
        Assert.Contains(".Setup();", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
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

    // ------------------------------------------------------------
    // Type made by another generator
    // ------------------------------------------------------------

    [Fact]
    public void PreservedMemberNamesMatchMetadata()
    {
        // Arrange
        const string source = """
            #pragma warning disable BTDI0401
            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            [Singleton(PostConstruct = "Setup")]
            public sealed class Leaf
            {
                public void Setup()
                {
                }
            }

            namespace Demo.@struct
            {
                [Singleton]
                public sealed class @class
                {
                    [Inject]
                    public Leaf @event { get; set; } = default!;
                }

                file sealed class Local
                {
                    [Inject]
                    public Leaf Leaf { get; set; } = default!;
                }

                public static class Outer<T>
                {
                    private sealed class Closed
                    {
                        [Inject]
                        public Leaf Leaf { get; set; } = default!;
                    }

                    private sealed class Repository<TItem>
                    {
                        [Inject]
                        public Leaf Leaf { get; set; } = default!;
                    }

                    public static void Configure(IServiceCollection services) => services.AddTransient<Repository<T>>();

                    public static void ConfigureClosed(IServiceCollection services) => services.AddTransient<Outer<int>.Closed>();
                }

                public static class Registrations
                {
                    public static void Configure(IServiceCollection services) => services.AddTransient<Local>();
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("Demo").Run(source);

        // Assert
        var assembly = result.LoadAssembly();
        var types = assembly.GetTypes().ToDictionary(static x => x.FullName!.Replace('+', '.'));
        var members = assembly.GetType("Demo.GeneratedComponents")!
            .GetMethod("InitializeGeneratedFactories", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetCustomAttributes<DynamicDependencyAttribute>()
            .Select(x => Assert.Single(types[x.TypeName!].GetMember(x.MemberSignature!.TrimEnd('(', ')'))))
            .Select(static x => $"{x.DeclaringType!.Name.Split("__")[^1]}.{x.Name}");

        Assert.Equal(["Leaf.Setup", "class.event", "Repository`1.Leaf", "Closed.Leaf", "Local.Leaf"], members);
    }

    [Fact]
    public void TypesMadeByAnotherGeneratorAreInjected()
    {
        // Arrange
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;
            using Other;

            using Alias = Other.OtherMade;

            namespace Demo;

            public abstract class Component(object? value)
            {
                public object? Value { get; protected set; } = value;
            }

            [Transient]
            public sealed class Simple(Made value) : Component(value);

            [Transient]
            public sealed class Nested(Made.Inner value) : Component(value);

            [Transient]
            public sealed class Optional(Made? value) : Component(value);

            [Transient]
            public sealed class Generic(IMade<int> value) : Component(value);

            [Transient]
            public sealed class Sequence(IEnumerable<Made> value) : Component(value.Single());

            [Transient]
            public sealed class Imported(OtherMade value) : Component(value);

            [Transient]
            public sealed class Aliased(Alias value) : Component(value);

            [Transient]
            public sealed class Qualified(Other.OtherMade value) : Component(value);

            [Transient]
            public sealed class Keyed([FromKeyedServices("a")] Made value) : Component(value);

            [Transient]
            public sealed class Property() : Component(null)
            {
                [Inject]
                public Made Made { get => (Made)Value!; set => Value = value; }
            }

            public static class Entry
            {
                public static string Run()
                {
                    var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection());
                    Type[] types = [.. services.Select(static x => x.ServiceType)];
                    services.AddSingleton<Made>().AddKeyedSingleton<Made>("a").AddSingleton<Made.Inner>().AddSingleton<OtherMade>().AddSingleton<IMade<int>, MadeOf<int>>();
                    using var provider = services.BuildGeneratedServiceProvider();
                    return String.Join(", ", provider.CreateFactoryReport().Where(x => types.Contains(x.ServiceType)).Select(x => $"{x.ServiceType.Name}={x.Status}:{((Component)provider.GetRequiredService(x.ServiceType)).Value!.GetType().Name}"));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            "Simple=Generated:Made, Nested=Generated:Inner, Optional=Generated:Made, Generic=Generated:MadeOf`1, Sequence=Generated:Made, Imported=Generated:OtherMade, Aliased=Generated:OtherMade, Qualified=Generated:OtherMade, Keyed=Generated:Made, Property=Generated:Made",
            result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void EveryCollectedClassTakesTypeMadeByAnotherGenerator()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Demo;
            using Microsoft.Extensions.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Target), PostConstruct = "Setup")]

            [Transient]
            public sealed class Root(Made value) : Component(value);

            namespace Demo
            {
                public abstract class Component(Made value)
                {
                    public Made Value { get; } = value;
                }

                public abstract class ComponentBase
                {
                    [Inject]
                    public Made Value { get; set; } = default!;
                }

                [Transient]
                public sealed class Derived : ComponentBase;

                [Transient]
                public sealed class Parent(Derived derived, IRepository<int> repository)
                {
                    public object?[] Values => [derived.Value, repository.Value];
                }

                [Transient(Key = "a")]
                public sealed class Keyed([ServiceKey] string key, Made value) : Component(value)
                {
                    public string Key { get; } = key;
                }

                public static class Outer
                {
                    public static class Middle
                    {
                        [Transient]
                        public sealed class Nested(Made value) : Component(value);
                    }
                }

                public interface IRepository<T>
                {
                    Made Value { get; }
                }

                public sealed class Repository<T>(Made value) : Component(value), IRepository<T>;

                public sealed class Added(Made value) : Component(value);

                public sealed class AddedKeyed(Made value) : Component(value);

                public sealed class Activated(Made value) : Component(value);

                public sealed class FooService(Made value) : Component(value);

                public sealed class Target(Made value) : Component(value)
                {
                    public bool IsReady { get; private set; }

                    public void Setup() => IsReady = true;
                }

                public static partial class Entry
                {
                    [ComponentRegistration(Lifetime.Transient, "Service$")]
                    public static partial IServiceCollection AddServices(this IServiceCollection services);

                    public static string Run()
                    {
                        var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddServices();
                        services.AddTransient<Added>();
                        services.AddKeyedTransient<AddedKeyed>("a");
                        services.AddTransient(typeof(Target).Assembly.GetType("Demo.Target")!);
                        services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                        services.AddSingleton<Made>();
                        using var provider = services.BuildGeneratedServiceProvider();
                        object?[] values =
                        [
                            provider.GetRequiredService<Root>().Value,
                            provider.GetRequiredService<Derived>().Value,
                            .. provider.GetRequiredService<Parent>().Values,
                            provider.GetRequiredKeyedService<Keyed>("a").Value,
                            provider.GetRequiredService<Outer.Middle.Nested>().Value,
                            provider.GetRequiredService<Added>().Value,
                            provider.GetRequiredKeyedService<AddedKeyed>("a").Value,
                            provider.Activate<Activated>().Value,
                            provider.GetRequiredService<FooService>().Value,
                            provider.GetRequiredService<Target>().Value
                        ];
                        var made = provider.GetRequiredService<Made>();
                        var statuses = provider.CreateFactoryReport().Where(static x => x.ImplementationType is { IsGenericType: false }).Select(static x => $"{x.ImplementationType!.Name}={x.Status}");
                        return String.Join(", ", [.. statuses, values.All(x => ReferenceEquals(x, made)), provider.GetRequiredService<Target>().IsReady]);
                    }
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            "Root=Generated, Derived=Generated, Parent=Generated, Keyed=Generated, Nested=Generated, FooService=Generated, Added=Generated, AddedKeyed=Generated, Target=Generated, Made=RuntimeFallback, Activated=Generated, True, True",
            result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
        string[] names = ["Root", "Demo_Derived", "Demo_Keyed", "Demo_Outer-Middle-Nested", "Demo_Added", "Demo_AddedKeyed", "Demo_FooService", "Demo_Repository", "Demo_Target", "Demo_Activated"];
        Assert.Equal(["Demo_Entry.g.cs", "GeneratedComponents.g.cs", .. names.Select(static x => $"{x}_Generated.g.cs")], result.GeneratedSources.Keys.Order(StringComparer.Ordinal).OrderBy(static x => x.EndsWith("_Generated.g.cs", StringComparison.Ordinal)).ThenBy(x => Array.IndexOf(names, x.Replace("_Generated.g.cs", string.Empty, StringComparison.Ordinal))));
    }

    [Fact]
    public void PostConstructOfGenerateComponentFactoryIsCalledInEveryRegistration()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Demo;
            using Microsoft.Extensions.DependencyInjection;

            [assembly: GenerateComponentFactory(typeof(Attributed), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(AttributedKeyed), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(AttributedReset), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(Added), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(AddedKeyed), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(Parameter), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(FirstElement), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(SecondElement), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(Activated), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(FooService), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(Repository<int>), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(Twice))]
            [assembly: GenerateComponentFactory(typeof(Twice), PostConstruct = "Reset")]
            [assembly: GenerateComponentFactory(typeof(Twice), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(TwiceReversed), PostConstruct = "Setup")]
            [assembly: GenerateComponentFactory(typeof(TwiceReversed))]

            namespace Demo
            {
                public abstract class Component
                {
                    public string Log { get; private set; } = String.Empty;

                    public void Setup() => Log += nameof(Setup);

                    public void Reset() => Log += nameof(Reset);
                }

                public interface IElement;

                public interface IRepository<T>;

                [Transient]
                public sealed class Attributed : Component;

                [Transient(Key = "a")]
                public sealed class AttributedKeyed : Component;

                [Transient(PostConstruct = nameof(Reset))]
                public sealed class AttributedReset : Component;

                public sealed class Added : Component;

                public sealed class AddedKeyed : Component;

                public sealed class Parameter : Component;

                public sealed class FirstElement : Component, IElement;

                public sealed class SecondElement : Component, IElement;

                public sealed class Activated : Component;

                public sealed class FooService : Component;

                public sealed class Repository<T> : Component, IRepository<T>;

                public sealed class Twice : Component;

                public sealed class TwiceReversed : Component;

                [Transient]
                public sealed class Consumer(Parameter parameter, IRepository<int> repository)
                {
                    public object[] Values => [parameter, repository];
                }

                public static partial class Entry
                {
                    [ComponentRegistration(Lifetime.Transient, "Service$")]
                    public static partial IServiceCollection AddServices(this IServiceCollection services);

                    public static string Run()
                    {
                        var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddServices();
                        services.AddTransient<Added>();
                        services.AddKeyedTransient<AddedKeyed>("a");
                        services.AddTransient<Parameter>();
                        services.AddTransient<IElement, FirstElement>();
                        services.AddTransient<IElement, SecondElement>();
                        services.AddTransient(typeof(IRepository<>), typeof(Repository<>));
                        services.AddTransient(typeof(Twice).Assembly.GetType("Demo.Twice")!);
                        services.AddTransient(typeof(Twice).Assembly.GetType("Demo.TwiceReversed")!);
                        using var provider = services.BuildGeneratedServiceProvider();
                        object[] values =
                        [
                            provider.GetRequiredService<Attributed>(),
                            provider.GetRequiredKeyedService<AttributedKeyed>("a"),
                            provider.GetRequiredService<AttributedReset>(),
                            provider.GetRequiredService<Added>(),
                            provider.GetRequiredKeyedService<AddedKeyed>("a"),
                            .. provider.GetRequiredService<Consumer>().Values,
                            .. provider.GetServices<IElement>(),
                            provider.Activate<Activated>(),
                            provider.GetRequiredService<FooService>(),
                            provider.GetRequiredService<Twice>(),
                            provider.GetRequiredService<TwiceReversed>()
                        ];
                        return String.Join(", ", values.Cast<Component>().Where(static x => x.Log != nameof(Component.Setup)).Select(static x => $"{x.GetType().Name}={x.Log}"));
                    }
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(string.Empty, result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void ServicesMadeByAnotherGeneratorAreRegistered()
    {
        // Arrange
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;
            using Other;

            namespace Demo;

            public interface IKnown;

            public abstract class KnownBase;

            [Transient(As = typeof(IMade))]
            [Singleton(As = typeof(IOther), Key = "a")]
            public sealed class First : IMade, IOther;

            [Transient(As = typeof(IMade))]
            public sealed class Second : IMade;

            [Singleton(WithInterfaces = true)]
            public sealed class Third : IKnown, IMade, IOther;

            [Scoped(WithInterfaces = true)]
            public sealed class Fourth : KnownBase, IMade<int>;

            public sealed class FooService : IOther;

            public sealed class BarModel : KnownBase, IOther;

            [Transient]
            public sealed class Consumer(IMade single, IEnumerable<IMade> all, [FromKeyedServices("a")] IOther keyed)
            {
                public string Names => String.Join(", ", new object[] { single, keyed }.Concat(all).Select(static x => x.GetType().Name));
            }

            public static partial class Entry
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", As = typeof(IOther))]
                [ComponentRegistration(Lifetime.Scoped, "Model$", WithInterfaces = true)]
                public static partial IServiceCollection AddOthers(this IServiceCollection services);

                public static string Run()
                {
                    var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddOthers();
                    using var provider = services.BuildGeneratedServiceProvider();
                    using var scope = provider.CreateScope();
                    bool[] shared =
                    [
                        ReferenceEquals(provider.GetRequiredService<IKnown>(), provider.GetRequiredService<Third>()),
                        ReferenceEquals(scope.ServiceProvider.GetRequiredService<IMade<int>>(), scope.ServiceProvider.GetRequiredService<Fourth>()),
                        ReferenceEquals(scope.ServiceProvider.GetRequiredService<IOther>(), scope.ServiceProvider.GetRequiredService<BarModel>())
                    ];
                    return String.Join(", ", [.. services.Select(static x => $"{x.ServiceType.Name}:{x.Lifetime}:{x.ServiceKey}"), provider.GetRequiredService<Consumer>().Names, .. shared]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            "IOther:Singleton:a, IMade:Transient:, IMade:Transient:, Third:Singleton:, IKnown:Singleton:, IMade:Singleton:, IOther:Singleton:, Fourth:Scoped:, IMade`1:Scoped:, Consumer:Transient:, IOther:Singleton:, BarModel:Scoped:, IOther:Scoped:, Third, First, First, Second, Third, True, True, True",
            result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void ClassUsingTypeMadeByAnotherGeneratorIsNotCreatedByOtherFactories()
    {
        // Arrange
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;
            using Other;

            namespace Demo;

            public interface IPart;

            [Transient]
            [Transient(As = typeof(IPart))]
            public sealed class First(OtherMade value) : IPart
            {
                public OtherMade Value => value;
            }

            [Transient(As = typeof(IPart))]
            public sealed class Second : IPart;

            [Transient]
            public sealed class Parent(First first, IEnumerable<IPart> parts)
            {
                public string Names => String.Join(", ", parts.Prepend(first).Select(static x => x.GetType().Name));
            }

            public static class Entry
            {
                public static string Run()
                {
                    var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddSingleton<OtherMade>();
                    using var provider = services.BuildGeneratedServiceProvider();
                    return provider.GetRequiredService<Parent>().Names;
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("First, First, Second", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void InterfacesMadeByAnotherGeneratorInTwoDeclarationsAreForwarded()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo
            {
                using First;

                public interface IKnown;

                [Transient(WithInterfaces = true)]
                public sealed partial class Component : IKnown, IFirst;
            }

            namespace Demo
            {
                using Second;

                public sealed partial class Component : IKnown, ISecond;
            }

            namespace Demo
            {
                using Third;

                public sealed partial class Component;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace First { public interface IFirst; } namespace Second { public interface ISecond; } namespace Third { public interface IFirst; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("ForwardingServiceDescriptor(typeof(IFirst), ", result.GeneratedSource("Demo_Component_Generated.g.cs"), StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(ISecond), ", result.GeneratedSource("Demo_Component_Generated.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(".IsInterface", result.GeneratedSource("Demo_Component_Generated.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void UsingsOfDeclarationWithoutTypeMadeByAnotherGeneratorAreNotCopied()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Second
            {
                public interface IMade;

                public interface IOther;
            }

            namespace Demo
            {
                using First;

                [Transient(WithInterfaces = true)]
                public sealed partial class Component : IMade;
            }

            namespace Demo
            {
                using Second;

                public sealed partial class Component : IOther;
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace First { public interface IMade; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Contains("ForwardingServiceDescriptor(typeof(IMade), ", result.GeneratedSource("Demo_Component_Generated.g.cs"), StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(global::Second.IOther), ", result.GeneratedSource("Demo_Component_Generated.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void UnfinishedBaseListDoesNotStopGeneration()
    {
        // Arrange
        const string source = """
            using BunnyTail.DependencyInjection;

            namespace Demo;

            public interface IKnown;

            [Transient(WithInterfaces = true)]
            public sealed partial class Component : IMade;

            public sealed partial class Component : IKnown,
            {
            }

            [Singleton]
            public sealed class Other;
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace Demo; public interface IMade;")
            .Run(source);

        // Assert
        Assert.Empty(result.GeneratorExceptions);
        Assert.Contains("AddSingleton<global::Demo.Other>(services);", result.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("interface", "Component, ILeading, IKnown, FooService, ILeading, IKnown, True")]
    [InlineData("class", "Component, IKnown, FooService, IKnown, True")]
    public void LeadingTypeMadeByAnotherGeneratorIsForwardedOnlyWhenInterface(string kind, string expected)
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IKnown;

            [Singleton(Key = "a", WithInterfaces = true)]
            public sealed class Component : ILeading, IKnown;

            public sealed class FooService : ILeading, IKnown;

            public static partial class Entry
            {
                [ComponentRegistration(Lifetime.Singleton, "Service$", WithInterfaces = true)]
                public static partial IServiceCollection AddServices(this IServiceCollection services);

                public static string Run()
                {
                    var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddServices();
                    using var provider = services.BuildGeneratedServiceProvider();
                    var shared = services.Where(static x => x.IsKeyedService).All(x => ReferenceEquals(provider.GetRequiredKeyedService(x.ServiceType, "a"), provider.GetRequiredKeyedService<Component>("a")));
                    return String.Join(", ", [.. services.Select(static x => x.ServiceType.Name), shared]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource($"namespace Demo; public {kind} ILeading;").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("Generated", "namespace Demo { public sealed partial class Component(Made value); }")]
    [InlineData("Generated", "namespace Demo { using System; using Other; public sealed partial class Component(OtherMade value); } namespace Demo { using Other; using System; public sealed partial class Component { [Inject] public Made Value { get; set; } = default!; } }")]
    [InlineData("RuntimeFallback", "namespace Demo { using System; using Other; public sealed partial class Component(OtherMade value); } namespace Demo { public sealed partial class Component { [Inject] public Made Value { get; set; } = default!; } }")]
    [InlineData("RuntimeFallback", "namespace Demo { public sealed partial class Component : Other.ComponentBase; } namespace Other { public abstract class ComponentBase { [Inject] public OtherMade Value { get; set; } = default!; } }")]
    [InlineData("RuntimeFallback", "namespace Demo { public sealed partial class Component : ComponentBase<Made>; public abstract class ComponentBase<T> { [Inject] public T Value { get; set; } = default!; } }")]
    [InlineData("Generated", "namespace Demo { public sealed partial class Component : ComponentBase<int>; public abstract class ComponentBase<T> { [Inject] public Made Value { get; set; } = default!; } }")]
    [InlineData("Generated", "namespace Demo { public sealed partial class Component : Other.ComponentBase; } namespace Other { public abstract class ComponentBase { [Inject] public Demo.Made Value { get; set; } = default!; } }")]
    public void FactoryIsGeneratedOnlyWhenNamesCanBeWrittenInOneFile(string expected, string declaration)
    {
        // Arrange
        var source = $$"""
            using BunnyTail.DependencyInjection;

            {{declaration}}

            namespace Demo
            {
                using System.Linq;

                using BunnyTail.DependencyInjection.Diagnostics;
                using Microsoft.Extensions.DependencyInjection;

                [Transient]
                [Transient(Key = 1)]
                public sealed partial class Component;

                public static class Entry
                {
                    public static string Run()
                    {
                        var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddSingleton<Made>().AddSingleton<Other.OtherMade>();
                        using var provider = services.BuildGeneratedServiceProvider();
                        return $"{provider.CreateFactoryReport().First().Status}, {provider.GetRequiredService<Component>().GetType().Name}, {provider.GetRequiredKeyedService<Component>(1).GetType().Name}";
                    }
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal($"{expected}, Component, Component", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("public sealed partial class Component { private readonly IDependency dependency; }", "partial class Component { public Component(IDependency dependency) { this.dependency = dependency; } }")]
    [InlineData("public sealed partial class Component { public IDependency Dependency { get; } }", "partial class Component { public Component(IDependency dependency) { Dependency = dependency; } }")]
    [InlineData("public sealed partial record Component { public IDependency Dependency { get; } }", "partial record Component { public Component(IDependency dependency) { Dependency = dependency; } }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase(IDependency dependency) { public IDependency Dependency => dependency; }", "partial class Component { public Component(IDependency dependency) : base(dependency) { } }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase { private ComponentBase() { } protected ComponentBase(IDependency dependency) { } }", "partial class Component { public Component(IDependency dependency) : base(dependency) { } }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract partial class ComponentBase { protected readonly IDependency dependency; }", "partial class ComponentBase { protected ComponentBase(IDependency dependency) { this.dependency = dependency; } } partial class Component { public Component(IDependency dependency) : base(dependency) { } }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase(string? name) { public string? Name => name; }", "partial class Component { public Component() : base(null) { } public Component(string name) : base(name) { } }")]
    public void ClassWhoseConstructorIsAddedByAnotherGeneratorIsCreatedAtRuntime(string declaration, string added)
    {
        // Act
        var result = RunWithAddedMembers(declaration, added);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("RuntimeFallback, Component", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("public sealed partial class Component { private readonly object value = new(); public object Value => value; }")]
    [InlineData("public sealed partial class Component { public object Value { get; } = new(); }")]
    [InlineData("public sealed partial class Component { public object? Value { get; set; } }")]
    [InlineData("public sealed partial class Component { private object? value; public object Value => value ??= new object(); }")]
    [InlineData("public sealed partial class Component { public object? Value { get; init; } }")]
    [InlineData("public sealed partial class Component { public int Value { get { return 1; } } public int Other { get => 1; } }")]
    [InlineData("public sealed partial class Component { public const int Value = 1; public static readonly object? Shared; public static object? Other { get; } }")]
    [InlineData("public sealed partial class Component { public partial string Value { get; } }", "partial class Component { public partial string Value => string.Empty; }")]
    [InlineData("public sealed partial class Component { private readonly IDependency dependency; public Component(IDependency dependency) { this.dependency = dependency; } public IDependency Dependency => dependency; }")]
    [InlineData("public sealed partial class Component(IDependency dependency) { public IDependency Dependency { get; } = dependency; }")]
    [InlineData("public sealed class Component { public object? Value { get; } }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase(IDependency? dependency = null) { public IDependency? Dependency => dependency; }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase(params object[] values) { public object[] Values => values; }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase { protected ComponentBase() { } protected ComponentBase(IDependency dependency) { } }")]
    [InlineData("public sealed partial class Component : ComponentBase; public abstract class ComponentBase { public object? Value { get; } }")]
    [InlineData("public sealed partial class Component : ComponentBase { public override object Value => this; } public abstract partial class ComponentBase { public abstract object Value { get; } }")]
    [InlineData("public sealed partial class Component : IAdded;", "public interface IAdded;")]
    public void ClassWithUsableConstructorIsCreatedByGeneratedFactory(string declaration, string added = "")
    {
        // Act
        var result = RunWithAddedMembers(declaration, added);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("Generated, Component", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    private static GeneratorTestResult RunWithAddedMembers(string declaration, string added)
    {
        var source = $$"""
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IDependency;

            [Singleton(As = typeof(IDependency))]
            public sealed class Dependency : IDependency;

            {{declaration}}

            public static class Entry
            {
                public static string Run()
                {
                    using var provider = App.GeneratedComponents.AddGeneratedComponents(new ServiceCollection()).AddTransient<Component>().BuildGeneratedServiceProvider();
                    return $"{provider.CreateFactoryReport().Single(static x => x.ServiceType == typeof(Component)).Status}, {provider.GetRequiredService<Component>().GetType().Name}";
                }
            }
            """;
        return GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource($"namespace Demo; {added}").Run(source);
    }

    [Theory]
    [InlineData("static", "static", "Generated, Component:Transient, IMade:Transient, Other:Transient, Made:Singleton")]
    [InlineData("static", "static partial", "RuntimeFallback, Component:Transient, Other:Transient, Made:Singleton")]
    [InlineData("static partial", "static", "RuntimeFallback, Component:Transient, Other:Transient, Made:Singleton")]
    public void TypeMadeByAnotherGeneratorIsUsedInNestedClass(string outermostModifiers, string outerModifiers, string expected)
    {
        // Arrange
        var source = $$"""
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public {{outermostModifiers}} class Outermost
            {
                public {{outerModifiers}} class Outer
                {
                    [Transient(WithInterfaces = true)]
                    public sealed class Component(Made value) : IMade
                    {
                        public Made Value { get; } = value;
                    }
                }
            }

            [Transient]
            public sealed class Other;

            public static class Entry
            {
                public static string Run()
                {
                    var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddSingleton<Made>();
                    using var provider = services.BuildGeneratedServiceProvider();
                    return String.Join(", ", [provider.CreateFactoryReport().First().Status, .. services.Select(static x => $"{x.ServiceType.Name}:{x.Lifetime}")]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource("namespace Demo; public interface IMade; public sealed class Made;").Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(expected, result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void TypesOfSameNameMadeInTwoNamespacesAreNotMixed()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace First
            {
                [Transient(As = typeof(IMade))]
                public sealed class Implementation : IMade;

                [Transient]
                public sealed class Consumer(IMade value)
                {
                    public IMade Value { get; } = value;
                }
            }

            namespace Second
            {
                public sealed class Implementation : IMade;

                [Transient]
                public sealed class Consumer(IMade value)
                {
                    public IMade Value { get; } = value;
                }
            }

            namespace Demo
            {
                public static class Entry
                {
                    public static string Run()
                    {
                        var services = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).AddTransient<Second.IMade, Second.Implementation>();
                        using var provider = services.BuildGeneratedServiceProvider();
                        return String.Join(", ", [
                            .. provider.CreateFactoryReport().Select(static x => $"{x.ImplementationType}={x.Status}"),
                            provider.GetRequiredService<First.Consumer>().Value,
                            provider.GetRequiredService<Second.Consumer>().Value]);
                    }
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace First { public interface IMade; } namespace Second { public interface IMade; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            "First.Implementation=Generated, First.Consumer=Generated, Second.Consumer=RuntimeFallback, Second.Implementation=RuntimeFallback, First.Implementation, Second.Implementation",
            result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void ClassWithTypeArgumentMadeByAnotherGeneratorIsCreatedAtRuntime()
    {
        // Arrange
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IRepository<T>;

            public sealed class Repository<T> : IRepository<T>;

            public interface ISource<T>;

            public sealed class Source<T> : ISource<T>;

            public sealed class Consumer(ISource<List<Made>> source, ISource<Demo.Made[]> qualified, ISource<string> known)
            {
                public object[] Values => [source, qualified, known];
            }

            public static class Entry
            {
                public static string Run()
                {
                    var services = new ServiceCollection().AddTransient<IRepository<Made>, Repository<Made>>().AddTransient(typeof(ISource<>), typeof(Source<>)).AddTransient<Consumer>();
                    using var provider = services.BuildGeneratedServiceProvider();
                    return String.Join(", ", [.. provider.CreateFactoryReport().Select(static x => x.Status), provider.GetRequiredService<IRepository<Made>>().GetType().Name, .. provider.GetRequiredService<Consumer>().Values.Select(static x => x.GetType().GenericTypeArguments[0].Name)]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.DoesNotContain("new global::Demo.Source<global::Demo.Made[]>", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.Equal("RuntimeFallback, NotApplicable, Generated, Repository`1, List`1, Made[], String", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("extern alias lib;", "")]
    [InlineData("", "extern alias lib;")]
    public void FileWithExternAliasIsNotCopied(string fileAlias, string namespaceAlias)
    {
        // Arrange
        var source = $$"""
            {{fileAlias}}

            using BunnyTail.DependencyInjection;

            namespace Demo;

            {{namespaceAlias}}

            using lib::Library;

            public interface IKnown;

            [Transient]
            public sealed class Consumer(Made value, Known known)
            {
                public object[] Values => [value, known];
            }

            [Transient(As = typeof(IMade))]
            public sealed class First : IMade;

            [Transient(WithInterfaces = true)]
            public sealed class Second : IKnown, IMade;
            """;
        var library = new GeneratorTestRunner().WithAssemblyName("Library").Run("namespace Library; public sealed class Known;");

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Demo")
            .WithReference(library.CreateReference().WithAliases(["lib"]))
            .WithGeneratedSource(MadeTypes)
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(["GeneratedComponents.g.cs"], result.GeneratedSources.Keys);
        Assert.DoesNotContain("new global::Demo.Consumer(", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.Contains(".AddTransient<IMade, global::Demo.First>(services);", result.AllGeneratedText, StringComparison.Ordinal);
        Assert.Contains("ForwardingServiceDescriptor(typeof(IMade), ", result.AllGeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void SequenceOfServiceWithTypeArgumentMadeByAnotherGeneratorIsResolved()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IHandler<T>;

            public sealed class FirstHandler : IHandler<Made>;

            public sealed class SecondHandler : IHandler<Made>;

            public static class Entry
            {
                public static string Run()
                {
                    using var provider = new ServiceCollection().AddTransient<IHandler<Made>, FirstHandler>().AddTransient<IHandler<Made>, SecondHandler>().BuildGeneratedServiceProvider();
                    return String.Join(", ", provider.GetServices<IHandler<Made>>().Select(static x => x.GetType().Name));
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner().WithAssemblyName("App").WithGeneratedSource(MadeTypes).Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal("FirstHandler, SecondHandler", result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void ClassMadeDisposableByAnotherGeneratorIsDisposed()
    {
        // Arrange
        const string source = """
            using System;
            using System.Linq;

            using BunnyTail.DependencyInjection;
            using BunnyTail.DependencyInjection.Diagnostics;
            using Microsoft.Extensions.DependencyInjection;

            namespace Demo;

            public interface IService;

            [Transient]
            public sealed partial class Leaf
            {
                public static int Count { get; private set; }
            }

            [Transient(As = typeof(IService))]
            public sealed partial class First : IService
            {
                public static int Count { get; private set; }
            }

            [Transient(As = typeof(IService))]
            public sealed class Second : IService;

            [Transient]
            public sealed class Parent(Leaf leaf)
            {
                public Leaf Leaf { get; } = leaf;
            }

            [Transient]
            public sealed class Plain;

            [Transient]
            public sealed class PlainParent(Plain plain)
            {
                public Plain Plain { get; } = plain;
            }

            public static class Entry
            {
                public static string Run()
                {
                    using var provider = App.GeneratedComponents.RegisterComponents(new ServiceCollection()).BuildGeneratedServiceProvider();
                    using (var scope = provider.CreateScope())
                    {
                        scope.ServiceProvider.GetRequiredService<Parent>();
                        scope.ServiceProvider.GetServices<IService>().Count();
                    }

                    return String.Join(", ", [.. provider.CreateFactoryReport().Select(static x => $"{x.ImplementationType!.Name}={x.Status}"), Leaf.Count, First.Count]);
                }
            }
            """;

        // Act
        var result = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("App")
            .WithGeneratedSource("namespace Demo; partial class Leaf : System.IDisposable { public void Dispose() => Count++; } partial class First : System.IDisposable { public void Dispose() => Count++; }")
            .Run(source);

        // Assert
        Assert.Empty(result.Problems);
        Assert.Equal(
            "Leaf=Generated, Second=Generated, Parent=RuntimeFallback, Plain=Generated, PlainParent=Generated, 1, 1",
            result.LoadAssembly().GetType("Demo.Entry")!.GetMethod("Run")!.Invoke(null, null));
    }
}
