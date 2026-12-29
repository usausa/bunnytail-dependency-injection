// NativeAOT execution verification: exercises both attribute components (generated path) and runtime registrations (runtime path) in an executable built with PublishAot
using System.Diagnostics.CodeAnalysis;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.AotTests;
using BunnyTail.DependencyInjection.Diagnostics;
using BunnyTail.DependencyInjection.Internal;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

var failures = 0;

void Assert(bool condition, string name)
{
    if (condition)
    {
        Console.WriteLine($"OK   : {name}");
    }
    else
    {
        Console.WriteLine($"FAIL : {name}");
        failures++;
    }
}

static void AddRuntime<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicMethods)] T>(IServiceCollection services, ServiceLifetime lifetime)
    where T : class
    => services.Add(ServiceDescriptor.Describe(typeof(T), typeof(T), lifetime));

// AddGeneratedComponents = attribute components in one call (module aggregation included) / AddTransient = Add* collection -> generated factory
var services = new ServiceCollection()
    .AddGeneratedComponents()
    .AddTransient<RuntimeRegistered>()
    .AddTransient(typeof(IAotGeneric<>), typeof(AotGeneric<>));

using (var provider = services.BuildGeneratedServiceProvider())
{
    // Singleton identity
    var s1 = provider.GetRequiredService<AotSingleton>();
    var s2 = provider.GetRequiredService<AotSingleton>();
    Assert(ReferenceEquals(s1, s2), "singleton identity");

    // Transient + constructor injection + [Inject] property injection
    var t1 = provider.GetRequiredService<AotTransient>();
    var t2 = provider.GetRequiredService<AotTransient>();
    Assert(!ReferenceEquals(t1, t2), "transient distinct");
    Assert(ReferenceEquals(t1.Singleton, s1), "constructor injection");
    // The annotation says non-null, yet the value is default! before injection, so checking it verifies injection actually happened
    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
    Assert(t1.Prop is not null, "inject property");
    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
    Assert(provider.GetRequiredService<AotOverriddenProperty>().Prop is not null, "inject property with inherited setter");

    // Scoped
    using (var scope = provider.CreateScope())
    {
        var sc1 = scope.ServiceProvider.GetRequiredService<IAotScoped>();
        var sc2 = scope.ServiceProvider.GetRequiredService<IAotScoped>();
        Assert(ReferenceEquals(sc1, sc2), "scoped identity in scope");
        Assert(ReferenceEquals(sc1, scope.ServiceProvider.GetRequiredService<AotScoped>()), "forwarded interface identity");

        var forwarded = scope.ServiceProvider.GetRequiredKeyedService<IAotKeyedForward>("store");
        Assert(ReferenceEquals(forwarded, scope.ServiceProvider.GetRequiredKeyedService<AotKeyedForward>("store")), "keyed forwarded interface identity");
    }

    // Transient graph (inlined factory)
    var g1 = provider.GetRequiredService<AotGraphRoot>();
    var g2 = provider.GetRequiredService<AotGraphRoot>();
    Assert(!ReferenceEquals(g1, g2), "graph transient distinct");
    Assert(!ReferenceEquals(g1.B.Dep, g1.C.Dep), "graph fresh per use site");

    // Keyed (including [ServiceKey] injection)
    var keyed = provider.GetRequiredKeyedService<IAotKeyed>("primary");
    Assert(keyed is AotKeyed { Key: "primary" }, "keyed with ServiceKey");

    // IEnumerable
    var all = provider.GetServices<IAotMulti>().ToArray();
    Assert(all.Length == 2, "enumerable count");

    // Runtime registration (runtime path / collected factory)
    Assert(provider.GetService<RuntimeRegistered>() is not null, "runtime registered");

    // Initialization callbacks
    Assert(provider.GetRequiredService<AotPostConstruct>().Initialized, "post construct method");
    Assert(provider.GetRequiredService<AotInitializable>().Initialized, "initializable interface");

    // Closed forms of an open generic (value type arguments are AOT safe only through the generated factory)
    // The Type based path is intentional, and the typeof expressions double as the collected closed usages
    var closedReference = typeof(IAotGeneric<string>);
    var closedValueType = typeof(IAotGeneric<int>);
    Assert(provider.GetService(closedReference) is AotGeneric<string>, "open generic closed reference");
    Assert(provider.GetService(closedValueType) is AotGeneric<int>, "open generic closed value type");

    // No typeof usage: the closed form discovered from the constructor dependency alone (dependency driven discovery)
    Assert(provider.GetRequiredService<AotGenericConsumer>().Value is AotGeneric<double>, "open generic closed by dependency");
}

// Disposal
DisposableAot disposable;
using (var provider = services.BuildGeneratedServiceProvider())
{
    disposable = provider.GetRequiredService<DisposableAot>();
}

Assert(disposable.Disposed, "singleton disposed with provider");

// Disposable tracking (attribute Disabled / global option / registration override)
AotUntrackedTransient attributeUntracked;
AotTrackedTransient globalUntracked;
AotTrackedTransient overrideTracked;
using (var provider = services.BuildGeneratedServiceProvider())
{
    attributeUntracked = provider.GetRequiredService<AotUntrackedTransient>();
}

using (var provider = services.BuildGeneratedServiceProvider(static o => o.TrackTransientDisposables = false))
{
    globalUntracked = provider.GetRequiredService<AotTrackedTransient>();
}

using (var provider = services.BuildGeneratedServiceProvider(static o =>
{
    o.TrackTransientDisposables = false;
    o.EnableTracking(typeof(AotTrackedTransient));
}))
{
    overrideTracked = provider.GetRequiredService<AotTrackedTransient>();
}

Assert(!attributeUntracked.Disposed, "attribute disabled tracking skips disposal");
Assert(!globalUntracked.Disposed, "global option skips transient disposal");
Assert(overrideTracked.Disposed, "type override restores tracking");

// Type activation (generic call site collection / typeof collection / caller ownership / injection)
AotActivated activated;
using (var provider = services.BuildGeneratedServiceProvider())
{
    activated = provider.Activate<AotActivated>();
    var second = provider.Activate<AotActivated>();
    Assert(!ReferenceEquals(activated, second), "activation distinct");
    Assert(ReferenceEquals(activated.Singleton, provider.GetRequiredService<AotSingleton>()), "activation constructor injection");
    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
    Assert(activated.Prop is not null, "activation inject property");
    Assert(provider.GetService<AotActivated>() is null, "activation does not register");

    var scoped = provider.Activate<AotActivated>();
    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
    Assert(scoped is not null, "activation via interface reference");
}

Assert(!activated.Disposed, "activated instance is caller owned");

var runtimeServices = new ServiceCollection().AddGeneratedComponents();
AddRuntime<AotRuntimeLeaf>(runtimeServices, ServiceLifetime.Singleton);
AddRuntime<AotRuntimeComponent>(runtimeServices, ServiceLifetime.Transient);
AddRuntime<AotRuntimeOverriddenProperty>(runtimeServices, ServiceLifetime.Transient);
GeneratedFactoryRegistry.RegisterInitializer(typeof(AotRuntimeComponent), nameof(AotRuntimeComponent.Setup));
using (var provider = runtimeServices.BuildGeneratedServiceProvider())
{
    var runtime = provider.GetRequiredService<AotRuntimeComponent>();
    Assert(provider.CreateFactoryReport().First(static x => x.ServiceType == typeof(AotRuntimeComponent)).Status == ServiceFactoryStatus.RuntimeFallback, "runtime path fallback");
    Assert(ReferenceEquals(runtime.Leaf, provider.GetRequiredService<AotRuntimeLeaf>()), "runtime path constructor injection");
    Assert(ReferenceEquals(runtime.Singleton, provider.GetRequiredService<AotSingleton>()), "runtime path second constructor argument");
    Assert(ReferenceEquals(runtime.Prop, provider.GetRequiredService<AotPropDependency>()), "runtime path inject property");
    Assert(ReferenceEquals(provider.GetRequiredService<AotRuntimeOverriddenProperty>().Prop, runtime.Prop), "runtime path inject property with inherited setter");
    Assert(runtime.Initialized, "runtime path post construct");
}

var preservedServices = new ServiceCollection()
    .AddGeneratedComponents()
    .AddTransient(typeof(IAotPreserved<>), typeof(AotOpenPreserved<>))
    .AddTransient<Example.Library.LibraryCounter>()
    .Replace(ServiceDescriptor.Singleton<AotReplaceable, AotReplaceable>());
using (var provider = preservedServices.BuildGeneratedServiceProvider())
{
    var prop = provider.GetRequiredService<AotPropDependency>();

    var replaced = provider.GetRequiredService<AotReplacedPreserved>();
    Assert(ReferenceEquals(replaced.Dependency, provider.GetRequiredService<AotReplaceable>()), "replaced dependency constructor injection");
    Assert(ReferenceEquals(replaced.Prop, prop), "replaced dependency inject property");
    Assert(replaced.Initialized, "replaced dependency post construct");

    Assert(provider.GetRequiredService<Example.Library.LibraryWorker>().Initialized, "replaced library dependency post construct");

    var optional = provider.GetRequiredService<AotOptionalPreserved>();
    Assert(ReferenceEquals(optional.Prop, prop), "default value parameter inject property");
    Assert(optional.Initialized, "default value parameter post construct");

    var open = provider.GetRequiredService<IAotPreserved<AotSingleton>>();
    Assert(ReferenceEquals(open.Value, provider.GetRequiredService<AotSingleton>()), "open generic constructor injection");
    Assert(ReferenceEquals(open.Prop, prop), "open generic inject property");
    Assert(open.Initialized, "open generic post construct");

    var hidden = provider.GetRequiredService<AotHiddenKeyConsumer>();
    Assert(hidden.Constructed is AotHiddenKeyed, "hidden key constructor injection");
    Assert(ReferenceEquals(hidden.Injected, hidden.Constructed), "hidden key inject property");
}

var validatedServices = new ServiceCollection()
    .AddGeneratedComponents()
    .AddTransient<AotReplaceable>()
    .AddTransient(typeof(IAotGeneric<>), typeof(AotGeneric<>))
    .AddTransient<IAotNull>(static _ => null!)
    .AddTransient<AotNullConsumer>()
    .AddTransient<AotScopedConsumer>();
using (var provider = validatedServices.BuildGeneratedServiceProvider(static o =>
{
    o.ValidateScopes = true;
    o.ValidateOnBuild = true;
}))
{
    Assert(ReferenceEquals(provider.GetRequiredService<AotTransient>().Prop, provider.GetRequiredService<AotPropDependency>()), "validated inject property");
    Assert(provider.GetRequiredService<AotNullConsumer>() is { Constructed: null, Injected: null }, "null from factory");

    var thrown = false;
    try
    {
        _ = provider.GetRequiredService<AotScopedConsumer>();
    }
    catch (InvalidOperationException)
    {
        thrown = true;
    }

    Assert(thrown, "scoped service from root provider");

    using var scope = provider.CreateScope();
    Assert(ReferenceEquals(scope.ServiceProvider.GetRequiredService<AotScopedConsumer>().Scoped, scope.ServiceProvider.GetRequiredService<IAotScoped>()), "scoped service from scope");
}

Console.WriteLine(failures == 0 ? "ALL OK" : $"FAILED: {failures}");
return failures == 0 ? 0 : 1;

namespace BunnyTail.DependencyInjection.AotTests
{
    public interface IAotScoped;

    public interface IAotKeyed;

    public interface IAotKeyedForward;

    public interface IAotMulti;

    public interface IAotNull;

    public sealed class AotNullConsumer(IAotNull? constructed)
    {
        public IAotNull? Constructed { get; } = constructed;

        [Inject]
        public IAotNull? Injected { get; set; }
    }

    public sealed class AotScopedConsumer(IAotScoped scoped)
    {
        public IAotScoped Scoped { get; } = scoped;
    }

    [Singleton]
    public sealed class AotSingleton;

    [Singleton]
    public sealed class AotPropDependency;

    [Transient]
    public sealed class AotTransient(AotSingleton singleton)
    {
        public AotSingleton Singleton { get; } = singleton;

        [Inject]
        public AotPropDependency Prop { get; set; } = default!;
    }

    public abstract class AotPropertyBase
    {
        public virtual AotPropDependency Prop { get; set; } = default!;
    }

    [Transient]
    public sealed class AotOverriddenProperty : AotPropertyBase
    {
        [Inject]
        public override AotPropDependency Prop => base.Prop;
    }

    [Scoped(WithInterfaces = true)]
    public sealed class AotScoped : IAotScoped;

    [Scoped(Key = "store", WithInterfaces = true)]
    public sealed class AotKeyedForward : IAotKeyedForward;

    [Singleton(PostConstruct = nameof(Setup))]
    public sealed class AotPostConstruct
    {
        public bool Initialized { get; private set; }

        public void Setup() => Initialized = true;
    }

    [Transient]
    public sealed class AotInitializable : IInitializable
    {
        public bool Initialized { get; private set; }

        public void Initialize() => Initialized = true;
    }

    // Marker for verifying open generic registration; the type parameter exists only to shape the registration
    // ReSharper disable once UnusedTypeParameter
    public interface IAotGeneric<T>;

    public sealed class AotGeneric<T> : IAotGeneric<T>;

    // IAotGeneric<double> is never written in a typeof; this constructor dependency is its only occurrence
    [Transient]
    public sealed class AotGenericConsumer(IAotGeneric<double> value)
    {
        public IAotGeneric<double> Value { get; } = value;
    }

    [Transient]
    public sealed class AotGraphDep;

    [Transient]
    public sealed class AotGraphB(AotGraphDep dep)
    {
        public AotGraphDep Dep { get; } = dep;
    }

    [Transient]
    public sealed class AotGraphC(AotGraphDep dep)
    {
        public AotGraphDep Dep { get; } = dep;
    }

    [Transient]
    public sealed class AotGraphRoot(AotGraphB b, AotGraphC c)
    {
        public AotGraphB B { get; } = b;

        public AotGraphC C { get; } = c;
    }

    [Singleton(As = typeof(IAotKeyed), Key = "primary")]
    public sealed class AotKeyed([ServiceKey] string key) : IAotKeyed
    {
        public string Key { get; } = key;
    }

    [Singleton(As = typeof(IAotMulti))]
    public sealed class AotMulti1 : IAotMulti;

    [Singleton(As = typeof(IAotMulti))]
    public sealed class AotMulti2 : IAotMulti;

    [Singleton]
    public sealed class DisposableAot : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    [Transient(Tracking = DisposableTracking.Disabled)]
    public sealed class AotUntrackedTransient : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    [Transient]
    public sealed class AotTrackedTransient : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    // Not registered anywhere: constructed only through ITypeActivator.Activate
    public sealed class AotActivated(AotSingleton singleton) : IDisposable
    {
        public AotSingleton Singleton { get; } = singleton;

        [Inject]
        public AotPropDependency Prop { get; set; } = default!;

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    public sealed class RuntimeRegistered;

    public sealed class AotRuntimeLeaf;

    public sealed class AotRuntimeComponent(AotRuntimeLeaf leaf, AotSingleton singleton)
    {
        public AotRuntimeLeaf Leaf { get; } = leaf;

        public AotSingleton Singleton { get; } = singleton;

        [Inject]
        public AotPropDependency Prop { get; set; } = default!;

        public bool Initialized { get; private set; }

        public void Setup() => Initialized = true;
    }

    public sealed class AotRuntimeOverriddenProperty : AotPropertyBase
    {
        [Inject]
        public override AotPropDependency Prop => base.Prop;
    }

    [Transient]
    public sealed class AotReplaceable;

    public abstract class AotPreservedBase : AotPropertyBase
    {
        public bool Initialized { get; private set; }

        [Inject]
        public override AotPropDependency Prop => base.Prop;

        public void Setup() => Initialized = true;
    }

    [Transient(PostConstruct = nameof(Setup))]
    public sealed class AotReplacedPreserved(AotReplaceable dependency) : AotPreservedBase
    {
        public AotReplaceable Dependency { get; } = dependency;
    }

    [Transient(PostConstruct = nameof(Setup))]
    public sealed class AotOptionalPreserved(AotSingleton? singleton = null) : AotPreservedBase
    {
        public AotSingleton? Singleton { get; } = singleton;
    }

    public interface IAotPreserved<out T>
    {
        T Value { get; }

        AotPropDependency Prop { get; }

        bool Initialized { get; }
    }

    [Transient(PostConstruct = nameof(Setup))]
    public sealed class AotOpenPreserved<T>(T value) : IAotPreserved<T>
    {
        public T Value { get; } = value;

        [Inject]
        public AotPropDependency Prop { get; set; } = default!;

        public bool Initialized { get; private set; }

        public void Setup() => Initialized = true;
    }

    file enum AotHiddenKey
    {
        None,
        Primary
    }

    [Singleton(As = typeof(IAotKeyed), Key = AotHiddenKey.Primary)]
    public sealed class AotHiddenKeyed : IAotKeyed;

    [Transient]
    public sealed class AotHiddenKeyConsumer([FromKeyedServices(AotHiddenKey.Primary)] IAotKeyed constructed)
    {
        public IAotKeyed Constructed { get; } = constructed;

        [Inject(Key = AotHiddenKey.Primary)]
        public IAotKeyed Injected { get; set; } = default!;
    }
}
