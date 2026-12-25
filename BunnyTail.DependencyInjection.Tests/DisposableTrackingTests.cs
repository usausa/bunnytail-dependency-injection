namespace BunnyTail.DependencyInjection.Tests;

using System.Runtime.CompilerServices;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Diagnostics;

using Microsoft.Extensions.DependencyInjection;

public sealed class DisposableTrackingTests
{
    private static GeneratedServiceProvider CreateGeneratedProvider(Action<GeneratedServiceProviderOptions>? configure = null) =>
        configure is null
            ? new ServiceCollection().AddGeneratedComponents().BuildGeneratedServiceProvider()
            : new ServiceCollection().AddGeneratedComponents().BuildGeneratedServiceProvider(configure);

    //--------------------------------------------------------------------------------
    // Global option
    //--------------------------------------------------------------------------------

    [Fact]
    public void DefaultTracksTransientDisposable()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>();
        var provider = services.BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void GlobalDisableSkipsTransientDisposal()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>();
        var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var rootInstance = provider.GetRequiredService<TrackingDisposable>();

        var scope = provider.CreateScope();
        var scopedInstance = scope.ServiceProvider.GetRequiredService<TrackingDisposable>();
        scope.Dispose();

        provider.Dispose();

        // Assert
        Assert.Equal(0, rootInstance.DisposeCount);
        Assert.Equal(0, scopedInstance.DisposeCount);
    }

    [Fact]
    public void GlobalDisableKeepsSingletonAndScopedDisposal()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<TrackingDisposable>();
        services.AddScoped<ScopedTrackingDisposable>();
        var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var singleton = provider.GetRequiredService<TrackingDisposable>();

        var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider.GetRequiredService<ScopedTrackingDisposable>();
        scope.Dispose();

        // Assert
        Assert.Equal(1, scoped.DisposeCount);

        // Act
        provider.Dispose();

        // Assert
        Assert.Equal(1, singleton.DisposeCount);
    }

    [Fact]
    public void GlobalDisableSkipsFactoryRegistration()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>(static _ => new TrackingDisposable());
        var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    [Fact]
    public void GlobalDisableSkipsRuntimeFallbackRegistration()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(TrackingFallbackDisposable), typeof(TrackingFallbackDisposable), ServiceLifetime.Transient));
        var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var instance = provider.GetRequiredService<TrackingFallbackDisposable>();

        // Assert: the registration must run on the runtime fallback path, not on a generated factory
        Assert.Contains(
            provider.CreateFactoryReport(),
            static x => (x.ImplementationType == typeof(TrackingFallbackDisposable)) && (x.Status == ServiceFactoryStatus.RuntimeFallback));

        // Act
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    [Fact]
    public void GlobalDisableDoesNotRetainTransient()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>();
        using var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var references = CreateAndRelease(provider);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Assert
        Assert.DoesNotContain(references, static x => x.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CreateAndRelease(GeneratedServiceProvider provider)
    {
        var references = new WeakReference[16];
        for (var i = 0; i < references.Length; i++)
        {
            references[i] = new WeakReference(provider.GetRequiredService<TrackingDisposable>());
        }

        return references;
    }

    //--------------------------------------------------------------------------------
    // Attribute
    //--------------------------------------------------------------------------------

    [Fact]
    public void AttributeDisabledOverridesDefault()
    {
        // Arrange
        var provider = CreateGeneratedProvider();

        // Act
        var instance = provider.GetRequiredService<TrackingUntrackedComponent>();

        // Assert: the component must run on its generated factory
        Assert.Contains(
            provider.CreateFactoryReport(),
            static x => (x.ImplementationType == typeof(TrackingUntrackedComponent)) && (x.Status == ServiceFactoryStatus.Generated));

        // Act
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    [Fact]
    public void AttributeEnabledOverridesGlobalDisable()
    {
        // Arrange
        var provider = CreateGeneratedProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var tracked = provider.GetRequiredService<TrackingEnabledComponent>();
        var untracked = provider.GetRequiredService<TrackingUntrackedComponent>();
        provider.Dispose();

        // Assert
        Assert.Equal(1, tracked.DisposeCount);
        Assert.Equal(0, untracked.DisposeCount);
    }

    [Fact]
    public void AttributeDisabledAppliesToInterfaceForwarding()
    {
        // Arrange
        var provider = CreateGeneratedProvider();

        // Act
        var instance = provider.GetRequiredService<ITrackingForwardProbe>();
        provider.Dispose();

        // Assert
        Assert.Equal(0, ((TrackingForwardComponent)instance).DisposeCount);
    }

    [Fact]
    public void SingletonForwardedToInterfaceIsDisposedOnce()
    {
        var provider = CreateGeneratedProvider();

        var instance = provider.GetRequiredService<IForwardSingletonProbe>();
        var self = provider.GetRequiredService<ForwardSingletonComponent>();
        provider.Dispose();

        Assert.Same(self, instance);
        Assert.Equal(1, self.DisposeCount);
    }

    [Fact]
    public void ScopedForwardedToInterfaceIsDisposedOnce()
    {
        using var provider = CreateGeneratedProvider();
        var scope = provider.CreateScope();

        var instance = scope.ServiceProvider.GetRequiredService<IForwardScopedProbe>();
        var self = scope.ServiceProvider.GetRequiredService<ForwardScopedComponent>();
        scope.Dispose();

        Assert.Same(self, instance);
        Assert.Equal(1, self.DisposeCount);
    }

    [Fact]
    public void TransientForwardedToInterfaceIsDisposedOnce()
    {
        var provider = CreateGeneratedProvider();

        var instance = provider.GetRequiredService<IForwardTransientProbe>();
        provider.Dispose();

        Assert.Equal(1, ((ForwardTransientComponent)instance).DisposeCount);
    }

    [Fact]
    public void ConventionForwardedToInterfaceIsDisposedOnce()
    {
        var provider = new ServiceCollection().AddConventionServices().BuildGeneratedServiceProvider();

        var instance = provider.GetRequiredService<IForwardConventionProbe>();
        provider.Dispose();

        Assert.Equal(1, ((ForwardConventionService)instance).DisposeCount);
    }

    [Theory]
    [InlineData("singleton", 0, 1)]
    [InlineData("scoped", 1, 1)]
    [InlineData("transient", 1, 1)]
    [InlineData("untracked", 0, 0)]
    public void KeyedForwardedToInterfaceIsDisposedWithTheImplementation(string key, int scopeDisposeCount, int providerDisposeCount)
    {
        var provider = CreateGeneratedProvider();
        var scope = provider.CreateScope();

        var instance = scope.ServiceProvider.GetRequiredKeyedService<IForwardKeyedProbe>(key);
        scope.Dispose();

        Assert.Equal(scopeDisposeCount, instance.DisposeCount);

        provider.Dispose();

        Assert.Equal(providerDisposeCount, instance.DisposeCount);
    }

    //--------------------------------------------------------------------------------
    // Add overloads
    //--------------------------------------------------------------------------------

    [Fact]
    public void AddOverloadDisabledOverridesDefault()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>(DisposableTracking.Disabled);
        var provider = services.BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    [Fact]
    public void AddOverloadEnabledOverridesGlobalDisable()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>(DisposableTracking.Enabled);
        var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false);

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void FactoryOverloadDisabledOverridesDefault()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient(static _ => new TrackingDisposable(), DisposableTracking.Disabled);
        var provider = services.BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    [Fact]
    public void KeyedOverloadDisabledOverridesDefault()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddKeyedTransient<TrackingDisposable>("tracking", DisposableTracking.Disabled);
        var provider = services.BuildGeneratedServiceProvider();

        // Act
        var instance = provider.GetRequiredKeyedService<TrackingDisposable>("tracking");
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    //--------------------------------------------------------------------------------
    // Type override
    //--------------------------------------------------------------------------------

    [Fact]
    public void TypeOverrideDisablesTracking()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>();
        var provider = services.BuildGeneratedServiceProvider(static o => o.DisableTracking(typeof(TrackingDisposable)));

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(0, instance.DisposeCount);
    }

    [Fact]
    public void TypeOverrideEnablesTrackingUnderGlobalDisable()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>();
        var provider = services.BuildGeneratedServiceProvider(static o =>
        {
            o.TrackTransientDisposables = false;
            o.EnableTracking(typeof(TrackingDisposable));
        });

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void DescriptorSettingBeatsTypeOverride()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient<TrackingDisposable>(DisposableTracking.Enabled);
        var provider = services.BuildGeneratedServiceProvider(static o =>
        {
            o.TrackTransientDisposables = false;
            o.DisableTracking(typeof(TrackingDisposable));
        });

        // Act
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        // Assert
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void ImplementationTypeOverrideAppliesToForwarding()
    {
        var provider = CreateGeneratedProvider(static o =>
        {
            o.TrackTransientDisposables = false;
            o.EnableTracking(typeof(ForwardTransientComponent));
        });

        var instance = provider.GetRequiredService<IForwardTransientProbe>();
        provider.Dispose();

        Assert.Equal(1, ((ForwardTransientComponent)instance).DisposeCount);
    }

    [Fact]
    public void ImplementationTypeDisableAppliesToForwarding()
    {
        var provider = CreateGeneratedProvider(static o => o.DisableTracking(typeof(ForwardTransientComponent)));

        var instance = provider.GetRequiredService<IForwardTransientProbe>();
        provider.Dispose();

        Assert.Equal(0, ((ForwardTransientComponent)instance).DisposeCount);
    }

    [Fact]
    public void InterfaceTypeOverrideIsNotAppliedToForwarding()
    {
        var provider = CreateGeneratedProvider(static o =>
        {
            o.TrackTransientDisposables = false;
            o.EnableTracking(typeof(IForwardTransientProbe));
        });

        var instance = provider.GetRequiredService<IForwardTransientProbe>();
        provider.Dispose();

        Assert.Equal(0, ((ForwardTransientComponent)instance).DisposeCount);
    }

    [Fact]
    public void RootDisposeDisposesAllWhenOneThrows()
    {
        var services = new ServiceCollection();
        services.AddKeyedSingleton("first", static (_, _) => new TestDisposable());
        services.AddKeyedSingleton("failing", static (_, _) => new TestDisposable(static () => throw new InvalidOperationException()));
        services.AddKeyedSingleton("last", static (_, _) => new TestDisposable());
        var provider = services.BuildGeneratedServiceProvider();
        var first = provider.GetRequiredKeyedService<TestDisposable>("first");
        var failing = provider.GetRequiredKeyedService<TestDisposable>("failing");
        var last = provider.GetRequiredKeyedService<TestDisposable>("last");

        Assert.Throws<InvalidOperationException>(provider.Dispose);

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, failing.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public async Task RootDisposeAsyncDisposesAllWhenOneThrows()
    {
        var services = new ServiceCollection();
        services.AddKeyedSingleton("first", static (_, _) => new TestDisposable());
        services.AddKeyedSingleton("failing", static (_, _) => new TestDisposable(static () => throw new InvalidOperationException()));
        services.AddKeyedSingleton("last", static (_, _) => new TestDisposable());
        var provider = services.BuildGeneratedServiceProvider();
        var first = provider.GetRequiredKeyedService<TestDisposable>("first");
        var failing = provider.GetRequiredKeyedService<TestDisposable>("failing");
        var last = provider.GetRequiredKeyedService<TestDisposable>("last");

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.DisposeAsync().AsTask());

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, failing.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public void ScopeDisposeDisposesAllWhenOneThrows()
    {
        var services = new ServiceCollection();
        services.AddKeyedScoped("first", static (_, _) => new TestDisposable());
        services.AddKeyedScoped("failing", static (_, _) => new TestDisposable(static () => throw new InvalidOperationException()));
        services.AddKeyedScoped("last", static (_, _) => new TestDisposable());
        using var provider = services.BuildGeneratedServiceProvider();
        var scope = provider.CreateScope();
        var first = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("first");
        var failing = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("failing");
        var last = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("last");

        Assert.Throws<InvalidOperationException>(scope.Dispose);

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, failing.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public async Task ScopeDisposeAsyncDisposesAllWhenOneThrows()
    {
        var services = new ServiceCollection();
        services.AddKeyedScoped("first", static (_, _) => new TestDisposable());
        services.AddKeyedScoped("failing", static (_, _) => new TestDisposable(static () => throw new InvalidOperationException()));
        services.AddKeyedScoped("last", static (_, _) => new TestDisposable());
        await using var provider = services.BuildGeneratedServiceProvider();
        var scope = ((IServiceProvider)provider).CreateAsyncScope();
        var first = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("first");
        var failing = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("failing");
        var last = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("last");

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.DisposeAsync().AsTask());

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, failing.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public void ScopeDisposeThrowsExceptionOfLastDisposed()
    {
        var services = new ServiceCollection();
        services.AddKeyedScoped("first", static (_, _) => new TestDisposable(static () => throw new NotSupportedException()));
        services.AddKeyedScoped("last", static (_, _) => new TestDisposable(static () => throw new InvalidOperationException()));
        using var provider = services.BuildGeneratedServiceProvider();
        var scope = provider.CreateScope();
        var first = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("first");
        var last = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("last");

        Assert.Throws<NotSupportedException>(scope.Dispose);

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public async Task ScopeDisposeAsyncThrowsExceptionOfLastDisposed()
    {
        var services = new ServiceCollection();
        services.AddKeyedScoped("first", static (_, _) => new TestDisposable(static () => throw new NotSupportedException()));
        services.AddKeyedScoped("last", static (_, _) => new TestDisposable(static () => throw new InvalidOperationException()));
        await using var provider = services.BuildGeneratedServiceProvider();
        var scope = ((IServiceProvider)provider).CreateAsyncScope();
        var first = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("first");
        var last = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("last");

        await Assert.ThrowsAsync<NotSupportedException>(() => scope.DisposeAsync().AsTask());

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public void ScopeDisposeThrowsForAsyncOnlyServiceAndDisposesOthers()
    {
        var services = new ServiceCollection();
        services.AddKeyedScoped("first", static (_, _) => new TestDisposable());
        services.AddKeyedScoped("asyncOnly", static (_, _) => new AsyncOnlyDisposable());
        services.AddKeyedScoped("last", static (_, _) => new TestDisposable());
        using var provider = services.BuildGeneratedServiceProvider();
        var scope = provider.CreateScope();
        var first = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("first");
        _ = scope.ServiceProvider.GetRequiredKeyedService<AsyncOnlyDisposable>("asyncOnly");
        var last = scope.ServiceProvider.GetRequiredKeyedService<TestDisposable>("last");

        Assert.Throws<InvalidOperationException>(scope.Dispose);

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, last.DisposeCount);
    }

    [Fact]
    public void SingletonAliasedByFactoryIsDisposedOnce()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TrackingDisposable>();
        services.AddSingleton<IDisposable>(static sp => sp.GetRequiredService<TrackingDisposable>());
        var provider = services.BuildGeneratedServiceProvider();

        var alias = provider.GetRequiredService<IDisposable>();
        var instance = provider.GetRequiredService<TrackingDisposable>();
        provider.Dispose();

        Assert.Same(instance, alias);
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public async Task SingletonAliasedByFactoryIsDisposedOnceByDisposeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TrackingDisposable>();
        services.AddSingleton<IDisposable>(static sp => sp.GetRequiredService<TrackingDisposable>());
        var provider = services.BuildGeneratedServiceProvider();

        var alias = provider.GetRequiredService<IDisposable>();
        var instance = provider.GetRequiredService<TrackingDisposable>();
        await provider.DisposeAsync();

        Assert.Same(instance, alias);
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void ScopedAliasedByFactoryIsDisposedOnce()
    {
        var services = new ServiceCollection();
        services.AddScoped<ScopedTrackingDisposable>();
        services.AddScoped<IDisposable>(static sp => sp.GetRequiredService<ScopedTrackingDisposable>());
        using var provider = services.BuildGeneratedServiceProvider();
        var scope = provider.CreateScope();

        var alias = scope.ServiceProvider.GetRequiredService<IDisposable>();
        var instance = scope.ServiceProvider.GetRequiredService<ScopedTrackingDisposable>();
        scope.Dispose();

        Assert.Same(instance, alias);
        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void ManyDuplicateCapturesAreDisposedOnce()
    {
        var services = new ServiceCollection();
        services.AddScoped<ScopedTrackingDisposable>();
        services.AddTransient<IDisposable>(static sp => sp.GetRequiredService<ScopedTrackingDisposable>());
        services.AddTransient<TrackingDisposable>();
        using var provider = services.BuildGeneratedServiceProvider();
        var scope = provider.CreateScope();

        var transients = new TrackingDisposable[40];
        for (var i = 0; i < transients.Length; i++)
        {
            _ = scope.ServiceProvider.GetRequiredService<IDisposable>();
            transients[i] = scope.ServiceProvider.GetRequiredService<TrackingDisposable>();
        }

        var instance = scope.ServiceProvider.GetRequiredService<ScopedTrackingDisposable>();
        scope.Dispose();

        Assert.Equal(1, instance.DisposeCount);
        Assert.All(transients, static x => Assert.Equal(1, x.DisposeCount));
    }

    private sealed class TestDisposable : IDisposable, IAsyncDisposable
    {
        private readonly Action? onDispose;

        public int DisposeCount { get; private set; }

        public TestDisposable(Action? onDispose = null)
        {
            this.onDispose = onDispose;
        }

        public void Dispose()
        {
            DisposeCount++;
            onDispose?.Invoke();
        }

        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            DisposeCount++;
            onDispose?.Invoke();
        }
    }

    private sealed class AsyncOnlyDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => default;
    }
}

public sealed class TrackingDisposable : IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public sealed class ScopedTrackingDisposable : IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public sealed class TrackingFallbackDisposable : IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

[Transient(Tracking = DisposableTracking.Disabled)]
public sealed class TrackingUntrackedComponent : IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

[Transient(Tracking = DisposableTracking.Enabled)]
public sealed class TrackingEnabledComponent : IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public interface ITrackingForwardProbe;

[Transient(Tracking = DisposableTracking.Disabled, WithInterfaces = true)]
public sealed class TrackingForwardComponent : ITrackingForwardProbe, IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public interface IForwardSingletonProbe;

[Singleton(WithInterfaces = true)]
public sealed class ForwardSingletonComponent : IForwardSingletonProbe, IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public interface IForwardScopedProbe;

[Scoped(WithInterfaces = true)]
public sealed class ForwardScopedComponent : IForwardScopedProbe, IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public interface IForwardTransientProbe;

[Transient(WithInterfaces = true)]
public sealed class ForwardTransientComponent : IForwardTransientProbe, IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public interface IForwardConventionProbe;

public sealed class ForwardConventionService : IForwardConventionProbe, IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}

public interface IForwardKeyedProbe
{
    int DisposeCount { get; }
}

[Singleton(Key = "singleton", WithInterfaces = true)]
[Scoped(Key = "scoped", WithInterfaces = true)]
[Transient(Key = "transient", WithInterfaces = true)]
[Transient(Key = "untracked", WithInterfaces = true, Tracking = DisposableTracking.Disabled)]
public sealed class ForwardKeyedComponent : IForwardKeyedProbe, IDisposable
{
    public int DisposeCount { get; private set; }

    public void Dispose() => DisposeCount++;
}
