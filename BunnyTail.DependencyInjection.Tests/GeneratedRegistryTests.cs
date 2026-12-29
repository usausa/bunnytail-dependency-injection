namespace BunnyTail.DependencyInjection.Tests;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Internal;

using Microsoft.Extensions.DependencyInjection;

public sealed class GeneratedRegistryTests
{
    public sealed class HookComponent
    {
        public bool CreatedByGeneratedFactory { get; init; }
    }

    public sealed class MismatchComponent
    {
        public MismatchComponent(HookComponent dependency)
        {
            _ = dependency;
        }
    }

    public sealed class KeyedHookComponent
    {
        public object? ReceivedKey { get; init; }
    }

    public sealed class InlineDependencyComponent;

    public sealed class InlineRootComponent
    {
        public bool CreatedByGeneratedFactory { get; init; }
    }

    public sealed class OverriddenDependencyComponent;

    public sealed class OverriddenRootComponent
    {
        public bool CreatedByGeneratedFactory { get; init; }
    }

    static GeneratedRegistryTests()
    {
        // Matching assumption: HookComponent has a parameterless constructor
        GeneratedFactoryRegistry.Register(
            typeof(HookComponent),
            Type.EmptyTypes,
            static _ => new HookComponent { CreatedByGeneratedFactory = true });

        // Mismatching assumption: MismatchComponent's real constructor is (HookComponent) but registered as parameterless
        GeneratedFactoryRegistry.Register(
            typeof(MismatchComponent),
            Type.EmptyTypes,
            static _ => throw new InvalidOperationException("The generated factory was used unexpectedly"));

        // Keyed generated factory
        GeneratedFactoryRegistry.RegisterKeyed(
            typeof(KeyedHookComponent),
            Type.EmptyTypes,
            static (_, key) => new KeyedHookComponent { ReceivedKey = key });

        // Inline assumption: registered assuming InlineDependencyComponent resolves as a transient through its generated factory
        GeneratedFactoryRegistry.Register(
            typeof(InlineDependencyComponent),
            Type.EmptyTypes,
            static _ => new InlineDependencyComponent());

        GeneratedFactoryRegistry.Register(
            typeof(InlineRootComponent),
            Type.EmptyTypes,
            [new InlinedDependency(typeof(InlineDependencyComponent), typeof(InlineDependencyComponent))],
            static _ => new InlineRootComponent { CreatedByGeneratedFactory = true });

        // Overridden by a delegate whose assembly is unknown
        GeneratedFactoryRegistry.Register(typeof(OverriddenDependencyComponent), Type.EmptyTypes, CreateOverriddenDependency);
        GeneratedFactoryRegistry.Register(typeof(OverriddenDependencyComponent), Type.EmptyTypes, CreateOverriddenDependency);

        GeneratedFactoryRegistry.Register(
            typeof(OverriddenRootComponent),
            Type.EmptyTypes,
            [new InlinedDependency(typeof(OverriddenDependencyComponent), typeof(OverriddenDependencyComponent))],
            CreateOverriddenRoot);
    }

    private static object CreateOverriddenDependency(IServiceProvider provider) => new OverriddenDependencyComponent();

    private static object CreateOverriddenRoot(IServiceProvider provider) => new OverriddenRootComponent { CreatedByGeneratedFactory = true };

    [Fact]
    public void GeneratedFactoryIsUsedWhenConstructorMatches()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddTransient<HookComponent>()
            .BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<HookComponent>();

        // Assert
        Assert.True(instance.CreatedByGeneratedFactory);
    }

    [Fact]
    public void FallsBackToReflectionWhenConstructorMismatches()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddTransient<HookComponent>()
            .AddTransient<MismatchComponent>()
            .BuildGeneratedServiceProvider();

        // Act
        // The reflection path must be used instead of the generated factory
        var instance = provider.GetRequiredService<MismatchComponent>();

        // Assert
        Assert.NotNull(instance);
    }

    [Fact]
    public void KeyedGeneratedFactoryIsUsedAndReceivesKey()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddKeyedTransient<KeyedHookComponent>("first")
            .AddKeyedTransient<KeyedHookComponent>(KeyedService.AnyKey)
            .BuildGeneratedServiceProvider();

        // Act & Assert
        var exact = provider.GetRequiredKeyedService<KeyedHookComponent>("first");
        Assert.Equal("first", exact.ReceivedKey);

        // The requested key is passed through even via the AnyKey registration
        var derived = provider.GetRequiredKeyedService<KeyedHookComponent>("something-else");
        Assert.Equal("something-else", derived.ReceivedKey);
    }

    [Fact]
    public void InlinedFactoryIsUsedWhenAssumptionHolds()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddTransient<InlineDependencyComponent>()
            .AddTransient<InlineRootComponent>()
            .BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<InlineRootComponent>();

        // Assert
        Assert.True(instance.CreatedByGeneratedFactory);
    }

    [Fact]
    public void InlinedFactoryFallsBackWhenDependencyLifetimeDiffers()
    {
        // Arrange
        // Assumed transient but registered as singleton at runtime
        using var provider = new ServiceCollection()
            .AddSingleton<InlineDependencyComponent>()
            .AddTransient<InlineRootComponent>()
            .BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<InlineRootComponent>();

        // Assert
        Assert.False(instance.CreatedByGeneratedFactory);
    }

    [Fact]
    public void InlinedFactoryFallsBackWhenDependencyIsFactoryRegistered()
    {
        // Arrange
        // The dependency was replaced by a user factory registration
        using var provider = new ServiceCollection()
            .AddTransient(static _ => new InlineDependencyComponent())
            .AddTransient<InlineRootComponent>()
            .BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<InlineRootComponent>();

        // Assert
        Assert.False(instance.CreatedByGeneratedFactory);
    }

    [Fact]
    public void InlinedFactoryFallsBackWhenOverriddenDependencyAssemblyIsUnknown()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddTransient<OverriddenDependencyComponent>()
            .AddTransient<OverriddenRootComponent>()
            .BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<OverriddenRootComponent>();

        // Assert
        Assert.False(instance.CreatedByGeneratedFactory);
    }

    [Fact]
    public void FactoryRegistrationIsNotAffectedByGeneratedFactory()
    {
        // Arrange
        // ImplementationFactory registrations take precedence over generated factories
        using var provider = new ServiceCollection()
            .AddTransient(static _ => new HookComponent { CreatedByGeneratedFactory = false })
            .BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<HookComponent>();

        // Assert
        Assert.False(instance.CreatedByGeneratedFactory);
    }
}
