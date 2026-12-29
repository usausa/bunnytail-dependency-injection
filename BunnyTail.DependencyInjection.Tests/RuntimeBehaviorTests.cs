namespace BunnyTail.DependencyInjection.Tests;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Internal;

using Microsoft.Extensions.DependencyInjection;

public sealed class RuntimeBehaviorTests
{
    //--------------------------------------------------------------------------------
    // Promotion
    //--------------------------------------------------------------------------------

    // ReSharper disable once UnusedTypeParameter
    public interface IPromotedService<T>;

    public sealed class PromotedService<T> : IPromotedService<T>;

    [Fact]
    public void PromotedEntriesSurviveLookupTableGrowth()
    {
        // Arrange: closed generics are realized on first use and promoted into the fixed lookup table one by one,
        // so 40 of them force several rebuilds of that table
        using var provider = new ServiceCollection()
            .AddSingleton<SlowSingleton>()
            .AddTransient(typeof(IPromotedService<>), typeof(PromotedService<>))
            .BuildGeneratedServiceProvider();

        Type[] arguments =
        [
            typeof(bool), typeof(byte), typeof(sbyte), typeof(char), typeof(short), typeof(ushort), typeof(int), typeof(uint),
            typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal), typeof(string), typeof(object), typeof(Guid),
            typeof(DateTime), typeof(DateTimeOffset), typeof(TimeSpan), typeof(DateOnly), typeof(TimeOnly), typeof(Uri), typeof(Version), typeof(Half),
            typeof(Int128), typeof(UInt128), typeof(nint), typeof(nuint), typeof(Exception), typeof(Type), typeof(Random), typeof(Attribute),
            typeof(List<int>), typeof(List<string>), typeof(Dictionary<int, int>), typeof(HashSet<int>), typeof(Queue<int>), typeof(Stack<int>), typeof(int[]), typeof(string[])
        ];
        var closedTypes = arguments.Select(static x => typeof(IPromotedService<>).MakeGenericType(x)).ToArray();
        var singleton = provider.GetRequiredService<SlowSingleton>();

        // Act: first pass realizes and promotes, second pass must hit the (rebuilt) table for every earlier entry
        var first = closedTypes.Select(provider.GetRequiredService).ToArray();
        var second = closedTypes.Select(provider.GetRequiredService).ToArray();

        // Assert
        for (var i = 0; i < closedTypes.Length; i++)
        {
            Assert.IsAssignableFrom(closedTypes[i], first[i]);
            Assert.IsAssignableFrom(closedTypes[i], second[i]);
            Assert.NotSame(first[i], second[i]);
        }

        // Entries that were in the table before the rebuilds are still there, including the cached singleton
        Assert.Same(singleton, provider.GetRequiredService<SlowSingleton>());
        Assert.NotNull(provider.GetRequiredService<IServiceProvider>());
        Assert.NotNull(provider.GetRequiredService<IServiceScopeFactory>());
    }

    //--------------------------------------------------------------------------------
    // Concurrent
    //--------------------------------------------------------------------------------

    public sealed class SlowSingleton
    {
        private static int created;

        public static int Created => created;

        public SlowSingleton()
        {
            Interlocked.Increment(ref created);
            Thread.Sleep(10);
        }

        public static void Reset() => created = 0;
    }

    public sealed class SlowScoped
    {
        private static int created;

        public static int Created => created;

        public SlowScoped()
        {
            Interlocked.Increment(ref created);
            Thread.Sleep(10);
        }

        public static void Reset() => created = 0;
    }

    public sealed class SlowDependency
    {
        public SlowDependency(SlowSingleton singleton)
        {
            Singleton = singleton;
        }

        public SlowSingleton Singleton { get; }
    }

    [Fact]
    public void ConcurrentFirstResolutionCreatesSingletonOnce()
    {
        // Arrange
        SlowSingleton.Reset();
        using var provider = new ServiceCollection()
            .AddSingleton<SlowSingleton>()
            .BuildGeneratedServiceProvider();

        var results = new SlowSingleton[32];

        // Act
        // ReSharper disable once AccessToDisposedClosure
        Parallel.For(0, results.Length, i => results[i] = provider.GetRequiredService<SlowSingleton>());

        // Assert
        Assert.Equal(1, SlowSingleton.Created);
        Assert.All(results, x => Assert.Same(results[0], x));
    }

    [Fact]
    public void ConcurrentFirstResolutionCreatesScopedOncePerScope()
    {
        // Arrange
        SlowScoped.Reset();
        using var provider = new ServiceCollection()
            .AddScoped<SlowScoped>()
            .BuildGeneratedServiceProvider();

        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        var first = new SlowScoped[16];
        var second = new SlowScoped[16];
        // ReSharper disable AccessToDisposedClosure
        Parallel.For(0, 32, i =>
        {
            if (i < 16)
            {
                first[i] = scope1.ServiceProvider.GetRequiredService<SlowScoped>();
            }
            else
            {
                second[i - 16] = scope2.ServiceProvider.GetRequiredService<SlowScoped>();
            }
        });

        // Act
        // ReSharper restore AccessToDisposedClosure

        Assert.Equal(2, SlowScoped.Created);

        // Assert
        Assert.All(first, x => Assert.Same(first[0], x));
        Assert.All(second, x => Assert.Same(second[0], x));
        Assert.NotSame(first[0], second[0]);
    }

    [Fact]
    public void ConcurrentResolutionOfDependentGraphSharesSingleton()
    {
        // Arrange
        SlowSingleton.Reset();
        using var provider = new ServiceCollection()
            .AddSingleton<SlowSingleton>()
            .AddTransient<SlowDependency>()
            .BuildGeneratedServiceProvider();

        // Resolves the same singleton directly and through a dependency at the same time.
        var direct = new SlowSingleton[16];
        var indirect = new SlowDependency[16];
        // ReSharper disable AccessToDisposedClosure
        Parallel.For(0, 32, i =>
        {
            if (i < 16)
            {
                direct[i] = provider.GetRequiredService<SlowSingleton>();
            }
            else
            {
                indirect[i - 16] = provider.GetRequiredService<SlowDependency>();
            }
        });

        // Act
        // ReSharper restore AccessToDisposedClosure

        Assert.Equal(1, SlowSingleton.Created);

        // Assert
        Assert.All(direct, x => Assert.Same(direct[0], x));
        Assert.All(indirect, x => Assert.Same(direct[0], x.Singleton));
    }

    //--------------------------------------------------------------------------------
    // Disposal
    //--------------------------------------------------------------------------------

    private sealed class TrackedDisposable : IDisposable
    {
        private readonly List<string> log;

        private readonly string name;

        public TrackedDisposable(List<string> log, string name)
        {
            this.log = log;
            this.name = name;
        }

        public void Dispose()
        {
            lock (log)
            {
                log.Add(name);
            }
        }
    }

    private sealed class TrackedAsyncDisposable : IAsyncDisposable
    {
        private readonly List<string> log;

        private readonly string name;

        public TrackedAsyncDisposable(List<string> log, string name)
        {
            this.log = log;
            this.name = name;
        }

        public ValueTask DisposeAsync()
        {
            lock (log)
            {
                log.Add(name);
            }

            return default;
        }
    }

    [Fact]
    public void ScopedDisposablesAreDisposedInReverseCreationOrder()
    {
        // Arrange
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddScoped(_ => new TrackedDisposable(log, "first"));
        services.AddScoped<IDisposable>(_ => new TrackedDisposable(log, "second"));
        using var provider = services.BuildGeneratedServiceProvider();

        var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();
        _ = scope.ServiceProvider.GetRequiredService<IDisposable>();

        // Act
        scope.Dispose();

        // Assert
        Assert.Equal(["second", "first"], log);
    }

    [Fact]
    public void TransientDisposablesAreTrackedByTheResolvingScope()
    {
        // Arrange
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddTransient(_ => new TrackedDisposable(log, "transient"));
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();
        _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();

        // Assert
        Assert.Empty(log);

        // Act
        scope.Dispose();

        // Assert
        Assert.Equal(["transient", "transient"], log);
    }

    [Fact]
    public void SingletonDisposablesAreDisposedWithTheRootProvider()
    {
        // Arrange
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddSingleton(_ => new TrackedDisposable(log, "singleton"));
        var provider = services.BuildGeneratedServiceProvider();

        // Act
        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();
        }

        // Assert
        Assert.Empty(log);

        // Act
        provider.Dispose();

        // Assert
        Assert.Equal(["singleton"], log);
    }

    [Fact]
    public async Task AsyncDisposablesAreDisposedInReverseCreationOrder()
    {
        // Arrange
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddScoped(_ => new TrackedAsyncDisposable(log, "first"));
        services.AddScoped(_ => new TrackedDisposable(log, "second"));
        await using var provider = services.BuildGeneratedServiceProvider();

        var scope = ((IServiceProvider)provider).CreateAsyncScope();
        _ = scope.ServiceProvider.GetRequiredService<TrackedAsyncDisposable>();
        _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();

        // Act
        await scope.DisposeAsync();

        // Assert
        Assert.Equal(["second", "first"], log);
    }

    [Fact]
    public void DisposingScopeTwiceDisposesInstancesOnce()
    {
        // Arrange
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddScoped(_ => new TrackedDisposable(log, "scoped"));
        using var provider = services.BuildGeneratedServiceProvider();

        var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();
        scope.Dispose();

        // Act
        scope.Dispose();

        // Assert
        Assert.Equal(["scoped"], log);
    }

    public interface ICircularFirst;

    public interface ICircularSecond;

    public sealed class CircularFirst(ICircularSecond second) : ICircularFirst
    {
        public ICircularSecond Second { get; } = second;
    }

    public sealed class CircularSecond(ICircularFirst first) : ICircularSecond
    {
        public ICircularFirst First { get; } = first;
    }

    [Fact]
    public void CircularDependencyThroughForwardedInterfacesThrows()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(CircularFirst), typeof(CircularFirst), ServiceLifetime.Singleton));
        services.Add(new ForwardingServiceDescriptor(typeof(ICircularFirst), static provider => provider.GetRequiredService<CircularFirst>(), ServiceLifetime.Singleton, typeof(CircularFirst)));
        services.Add(new ServiceDescriptor(typeof(CircularSecond), typeof(CircularSecond), ServiceLifetime.Singleton));
        services.Add(new ForwardingServiceDescriptor(typeof(ICircularSecond), static provider => provider.GetRequiredService<CircularSecond>(), ServiceLifetime.Singleton, typeof(CircularSecond)));
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        var exception = Assert.Throws<InvalidOperationException>(provider.GetRequiredService<ICircularFirst>);

        // Assert
        Assert.Contains("+ICircularFirst -> ", exception.Message, StringComparison.Ordinal);
        Assert.Contains("+CircularSecond -> ", exception.Message, StringComparison.Ordinal);
    }

    public sealed class KeyedCircularFirst([FromKeyedServices("key")] ICircularSecond second) : ICircularFirst
    {
        public ICircularSecond Second { get; } = second;
    }

    public sealed class KeyedCircularSecond([FromKeyedServices("key")] ICircularFirst first) : ICircularSecond
    {
        public ICircularFirst First { get; } = first;
    }

    [Fact]
    public void KeyedCircularDependencyThroughForwardedInterfacesThrows()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(KeyedCircularFirst), "key", typeof(KeyedCircularFirst), ServiceLifetime.Singleton));
        services.Add(new ForwardingServiceDescriptor(typeof(ICircularFirst), "key", static (provider, key) => provider.GetRequiredKeyedService<KeyedCircularFirst>(key), ServiceLifetime.Singleton, typeof(KeyedCircularFirst)));
        services.Add(new ServiceDescriptor(typeof(KeyedCircularSecond), "key", typeof(KeyedCircularSecond), ServiceLifetime.Singleton));
        services.Add(new ForwardingServiceDescriptor(typeof(ICircularSecond), "key", static (provider, key) => provider.GetRequiredKeyedService<KeyedCircularSecond>(key), ServiceLifetime.Singleton, typeof(KeyedCircularSecond)));
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredKeyedService<ICircularFirst>("key"));

        // Assert
        Assert.Contains("+ICircularFirst -> ", exception.Message, StringComparison.Ordinal);
        Assert.Contains("+KeyedCircularSecond -> ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvingFromDisposedScopeThrows()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddTransient<SlowDependency>()
            .AddSingleton<SlowSingleton>()
            .BuildGeneratedServiceProvider();

        var scope = provider.CreateScope();

        // Act
        scope.Dispose();

        // Assert
        Assert.Throws<ObjectDisposedException>(scope.ServiceProvider.GetRequiredService<SlowDependency>);
    }

    [Theory]
    [InlineData(ServiceLifetime.Transient)]
    [InlineData(ServiceLifetime.Scoped)]
    public void InstanceCreatedWhileScopeIsDisposedIsDisposed(ServiceLifetime lifetime)
    {
        // Arrange
        var log = new List<string>();
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(
            typeof(TrackedDisposable),
            x =>
            {
                ((IDisposable)x).Dispose();
                return new TrackedDisposable(log, "sync");
            },
            lifetime));
        services.Add(new ServiceDescriptor(
            typeof(TrackedAsyncDisposable),
            x =>
            {
                ((IDisposable)x).Dispose();
                return new TrackedAsyncDisposable(log, "async");
            },
            lifetime));
        using var provider = services.BuildGeneratedServiceProvider();
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(scope1.ServiceProvider.GetRequiredService<TrackedDisposable>);
        Assert.Throws<ObjectDisposedException>(scope2.ServiceProvider.GetRequiredService<TrackedAsyncDisposable>);
        Assert.Equal(["sync", "async"], log);
    }

    private sealed class ScopeUsingAsyncDisposable(IDisposable scope) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() =>
            await Task.Run(scope.Dispose).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    [Fact]
    public void InstanceCreatedWhileScopeIsDisposedIsDisposedOutsideLock()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddTransient(static x =>
        {
            var disposable = (IDisposable)x;
            disposable.Dispose();
            return new ScopeUsingAsyncDisposable(disposable);
        });
        using var provider = services.BuildGeneratedServiceProvider();
        using var scope = provider.CreateScope();

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(scope.ServiceProvider.GetRequiredService<ScopeUsingAsyncDisposable>);
    }

    [Fact]
    public void ConcurrentDisposalOfScopesIsIsolated()
    {
        // Arrange
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddScoped(_ => new TrackedDisposable(log, "scoped"));
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        // ReSharper disable once AccessToDisposedClosure
        Parallel.For(0, 32, index =>
        {
            _ = index;
            using var scope = provider.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<TrackedDisposable>();
        });

        // Assert
        Assert.Equal(32, log.Count);
    }
}
