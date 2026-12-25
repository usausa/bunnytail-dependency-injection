#pragma warning disable IDE0051
namespace BunnyTail.DependencyInjection.Tests.Components;

using BunnyTail.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

// Sample

public interface IScopedService
{
    Guid Id { get; }
}

public interface IKeyedService;

[Singleton]
public sealed class PropDependency;

[Singleton]
public sealed class SingletonComponent;

[Transient]
public sealed class TransientComponent
{
    public SingletonComponent Singleton { get; }

    [Inject]
    public PropDependency Prop { get; set; } = default!;

    public TransientComponent(SingletonComponent singleton)
    {
        Singleton = singleton;
    }
}

[Scoped(WithInterfaces = true)]
public sealed class ScopedComponent : IScopedService
{
    public Guid Id { get; } = Guid.NewGuid();
}

[Singleton(As = typeof(IKeyedService), Key = "primary")]
public sealed class PrimaryKeyedComponent : IKeyedService;

[Singleton]
public sealed class DisposableSingleton : IDisposable
{
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

// Transient graph

[Transient]
public class LeafDependency;

public sealed class DerivedLeafDependency : LeafDependency;

[Transient]
public sealed class BranchA(LeafDependency leaf)
{
    public LeafDependency Leaf { get; } = leaf;
}

[Transient]
public sealed class BranchB(LeafDependency leaf)
{
    public LeafDependency Leaf { get; } = leaf;
}

[Transient]
public sealed class GraphRoot(BranchA a, BranchB b)
{
    public BranchA A { get; } = a;

    public BranchB B { get; } = b;
}

// Disposable

[Transient]
public sealed class DisposableLeaf : IDisposable
{
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

// Multi-leaf

public interface IMultiLeaf;

[Transient(As = typeof(IMultiLeaf))]
public sealed class MultiLeafA : IMultiLeaf;

[Transient(As = typeof(IMultiLeaf))]
public sealed class MultiLeafB : IMultiLeaf;

// Class without a public constructor

public sealed class InternalConstructorLeaf
{
    internal InternalConstructorLeaf()
    {
    }
}

// Lazy dependency filling

[Singleton]
public sealed class LazyProbeSingleton
{
    private static int created;

    public static int Created => created;

    public LazyProbeSingleton()
    {
        Interlocked.Increment(ref created);
    }
}

[Transient]
public sealed class LazyProbeConsumer(LazyProbeSingleton dependency)
{
    public LazyProbeSingleton Dependency { get; } = dependency;
}

// Initialization callbacks

[Singleton(PostConstruct = nameof(Setup))]
public sealed class PostConstructComponent
{
    public bool Initialized { get; private set; }

    public void Setup() => Initialized = true;
}

[Transient]
public sealed class InitializableComponent : IInitializable
{
    public bool Initialized { get; private set; }

    public void Initialize() => Initialized = true;
}

// Property injection

[Transient]
public sealed class OrderedInitComponent : IInitializable
{
    [Inject]
    public PropDependency Prop { get; set; } = default!;

    public bool PropWasSetOnInitialize { get; private set; }

    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
    public void Initialize() => PropWasSetOnInitialize = Prop is not null;
}

// Default value parameter

[Transient(PostConstruct = nameof(Setup))]
public sealed class ReflectionInitComponent
{
    public ReflectionInitComponent(int value = 0)
    {
        _ = value;
    }

    public bool Initialized { get; private set; }

    public void Setup() => Initialized = true;
}

[Transient]
public sealed class NodeWithDisposable(DisposableLeaf leaf)
{
    public DisposableLeaf Leaf { get; } = leaf;
}

// Keyed dependency filling

[Singleton]
public sealed class KeyedProbeDependency;

public interface IKeyedWithDependency
{
    KeyedProbeDependency Probe { get; }

    string Key { get; }
}

[Transient(As = typeof(IKeyedWithDependency), Key = "kd")]
public sealed class KeyedWithDependency(KeyedProbeDependency probe, [ServiceKey] string key) : IKeyedWithDependency
{
    public KeyedProbeDependency Probe { get; } = probe;

    public string Key { get; } = key;
}

// Keyed dependency injection

public interface IKeyedLeaf
{
    string Name { get; }
}

[Singleton(As = typeof(IKeyedLeaf), Key = "left")]
public sealed class LeftKeyedLeaf : IKeyedLeaf
{
    public string Name => "left";
}

[Singleton(As = typeof(IKeyedLeaf), Key = "right")]
public sealed class RightKeyedLeaf : IKeyedLeaf
{
    public string Name => "right";
}

[Transient]
public sealed class KeyedConsumer([FromKeyedServices("left")] IKeyedLeaf left)
{
    public IKeyedLeaf Left { get; } = left;

    [Inject(Key = "right")]
    public IKeyedLeaf Right { get; set; } = default!;
}

public interface IKeyedPropertyConsumer
{
    IKeyedLeaf Leaf { get; }
}

[Transient(As = typeof(IKeyedPropertyConsumer), Key = "left")]
public sealed class KeyedPropertyConsumer : IKeyedPropertyConsumer
{
    [Inject(Key = "right")]
    public IKeyedLeaf Leaf { get; set; } = default!;
}

public interface IKeyedReader;

public interface IKeyedWriter;

[Singleton(Key = "first", WithInterfaces = true)]
[Singleton(Key = "second", WithInterfaces = true)]
public sealed class KeyedStore : IKeyedReader, IKeyedWriter;

// Add* calls

public interface IUntrackedProbe;

public sealed class UntrackedProbe : IUntrackedProbe;

// Convention based registration

public interface IBarService;

public interface IMixed1;

public interface IMixed2;

public sealed class EchoService;

public sealed class BarService : IBarService;

public sealed class MixedService : IMixed1, IMixed2;

// Second registration

public sealed class SampleRepository;

// Private registration

public sealed class SampleGadget;

// DependencyInjectionIgnoreAttribute

public interface IIgnoredMarker;

public interface IOtherIgnoredMarker;

public sealed class IgnoredMarkerService : IIgnoredMarker, IOtherIgnoredMarker;

public interface IReflectionArityComponent
{
    IReadOnlyList<object> Arguments { get; }
}

public sealed class ReflectionLeaf1;

public sealed class ReflectionLeaf2;

public sealed class ReflectionLeaf3;

public sealed class ReflectionLeaf4;

public sealed class ReflectionLeaf5;

public sealed class ReflectionArity0Component : IReflectionArityComponent
{
    public IReadOnlyList<object> Arguments { get; } = [];
}

public sealed class ReflectionArity1Component(ReflectionLeaf1 a) : IReflectionArityComponent
{
    public IReadOnlyList<object> Arguments { get; } = [a];
}

public sealed class ReflectionArity2Component(ReflectionLeaf1 a, ReflectionLeaf2 b) : IReflectionArityComponent
{
    public IReadOnlyList<object> Arguments { get; } = [a, b];
}

public sealed class ReflectionArity3Component(ReflectionLeaf1 a, ReflectionLeaf2 b, ReflectionLeaf3 c) : IReflectionArityComponent
{
    public IReadOnlyList<object> Arguments { get; } = [a, b, c];
}

public sealed class ReflectionArity4Component(ReflectionLeaf1 a, ReflectionLeaf2 b, ReflectionLeaf3 c, ReflectionLeaf4 d) : IReflectionArityComponent
{
    public IReadOnlyList<object> Arguments { get; } = [a, b, c, d];
}

public sealed class ReflectionArity5Component(ReflectionLeaf1 a, ReflectionLeaf2 b, ReflectionLeaf3 c, ReflectionLeaf4 d, ReflectionLeaf5 e) : IReflectionArityComponent
{
    public IReadOnlyList<object> Arguments { get; } = [a, b, c, d, e];
}

public sealed class ReflectionPropertyComponent
{
    [Inject]
    public ReflectionLeaf1 Leaf { get; set; } = default!;
}

public abstract class ReflectionPropertyBase
{
    public virtual ReflectionLeaf1 Leaf { get; set; } = default!;
}

public sealed class ReflectionOverriddenPropertyComponent : ReflectionPropertyBase
{
    [Inject]
    public override ReflectionLeaf1 Leaf => base.Leaf;
}

public sealed class ReflectionHidingPropertyComponent : ReflectionPropertyBase
{
    [Inject]
    public new ReflectionLeaf1 Leaf => base.Leaf;
}

public sealed class ReflectionThrowingPropertyComponent
{
    [Inject]
    public ReflectionLeaf1? Leaf
    {
        get;
        set
        {
            field = value;
            throw new InvalidOperationException();
        }
    }
}

public sealed class ReflectionThrowingInitComponent
{
    public bool Attempted { get; private set; }

    public void Setup()
    {
        Attempted = true;
        throw new InvalidOperationException();
    }
}
