namespace BunnyTail.DependencyInjection.Internal;

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

using BunnyTail.DependencyInjection.Accessors;

using Microsoft.Extensions.DependencyInjection;

internal sealed class ServiceRegistry
{
    [ThreadStatic]
    private static List<ServiceIdentifier>? realizationStack;

    internal static readonly ServiceRegistry DisposedSentinel = new();

    // Room for 16 activated types before the first rebuild
    private const int ActivationTableInitialCapacity = 32;

    // Registrations

    private readonly ServiceDescriptor[] descriptors;

    private readonly Dictionary<ServiceIdentifier, List<ServiceDescriptor>> exactMap;

    private readonly HashSet<Type> keyedServiceTypes;

    // Entries

    private readonly ConcurrentDictionary<ServiceIdentifier, ServiceAccessor?> entries = new();

    private readonly ConcurrentDictionary<AccessorCacheKey, ServiceAccessor> descriptorAccessors = new();

    // Lookup

    private FixedTypeServiceTable typeTable;

    private FixedKeyedServiceTable keyedTable;

    // Activation cache: same table as the type lookup (TypeHandle hash, lock-free reads), appended under tableSync
    private FixedTypeServiceTable activationTable = new(ActivationTableInitialCapacity);

    // Promotion is suppressed while the constructor is still building the tables
    private readonly bool warmupCompleted;

    // Tracking

    private readonly bool trackTransientDisposables;

    private readonly Dictionary<Type, DisposableTracking>? trackingOverrides;

    // Validation

    private readonly ScopeValidator? scopeValidator;

    private readonly bool validateOnBuild;

    // Misc

    private readonly Lock tableSync = new();

    private int slotCounter;

    private readonly bool disposedSentinel;

    //--------------------------------------------------------------------------------
    // Constructor
    //--------------------------------------------------------------------------------

    private ServiceRegistry()
    {
        disposedSentinel = true;
        trackTransientDisposables = true;
        typeTable = new FixedTypeServiceTable([]);
        keyedTable = new FixedKeyedServiceTable([]);
        descriptors = [];
        exactMap = [];
        keyedServiceTypes = [];
    }

    public ServiceRegistry(IEnumerable<ServiceDescriptor> source, GeneratedServiceProvider provider, GeneratedServiceProviderOptions? options)
    {
        trackTransientDisposables = options?.TrackTransientDisposables ?? true;
        trackingOverrides = options?.TrackingOverrides is { Count: > 0 } overrides ? new Dictionary<Type, DisposableTracking>(overrides) : null;
        scopeValidator = options is { ValidateScopes: true } ? new ScopeValidator() : null;
        validateOnBuild = options is { ValidateOnBuild: true };

        typeTable = new FixedTypeServiceTable([]);
        keyedTable = new FixedKeyedServiceTable([]);

        descriptors = [.. source];
        exactMap = [];
        keyedServiceTypes = [];
        foreach (var descriptor in descriptors)
        {
            var key = descriptor.IsKeyedService ? descriptor.ServiceKey : null;
            var id = new ServiceIdentifier(descriptor.ServiceType, key);
            if (!exactMap.TryGetValue(id, out var list))
            {
                list = [];
                exactMap[id] = list;
            }

            list.Add(descriptor);

            if (descriptor.IsKeyedService)
            {
                keyedServiceTypes.Add(descriptor.ServiceType);
            }
        }

        // Built-in
        entries[new ServiceIdentifier(typeof(IServiceProvider), null)] = new ServiceProviderAccessor();
        entries[new ServiceIdentifier(typeof(IServiceScopeFactory), null)] = new ConstantAccessor(provider);
        entries[new ServiceIdentifier(typeof(IServiceProviderIsService), null)] = new ConstantAccessor(provider);
        entries[new ServiceIdentifier(typeof(IServiceProviderIsKeyedService), null)] = new ConstantAccessor(provider);
        entries[new ServiceIdentifier(typeof(ITypeActivator), null)] = new ServiceProviderAccessor();

        if (validateOnBuild)
        {
            ValidateDescriptors();
        }

        // Warmup
        var typeEntries = new List<KeyValuePair<Type, ServiceAccessor>>(8)
        {
            new(typeof(IServiceProvider), entries[new ServiceIdentifier(typeof(IServiceProvider), null)]!),
            new(typeof(IServiceScopeFactory), entries[new ServiceIdentifier(typeof(IServiceScopeFactory), null)]!),
            new(typeof(IServiceProviderIsService), entries[new ServiceIdentifier(typeof(IServiceProviderIsService), null)]!),
            new(typeof(IServiceProviderIsKeyedService), entries[new ServiceIdentifier(typeof(IServiceProviderIsKeyedService), null)]!),
            new(typeof(ITypeActivator), entries[new ServiceIdentifier(typeof(ITypeActivator), null)]!)
        };
        var keyedEntries = new List<(Type, object, ServiceAccessor)>();
        foreach (var id in exactMap.Keys)
        {
            if (id.ServiceType.IsGenericTypeDefinition ||
                ReferenceEquals(id.Key, KeyedService.AnyKey) ||
                ((id.Key is null) && typeEntries.Exists(x => ReferenceEquals(x.Key, id.ServiceType))))
            {
                continue;
            }

            ServiceAccessor? accessor;
            try
            {
                accessor = GetEntrySlow(id);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                continue;
            }

            if (accessor is null)
            {
                continue;
            }

            if (id.Key is null)
            {
                typeEntries.Add(new KeyValuePair<Type, ServiceAccessor>(id.ServiceType, accessor));
            }
            else
            {
                keyedEntries.Add((id.ServiceType, id.Key, accessor));
            }
        }

        typeTable = new FixedTypeServiceTable(typeEntries);
        keyedTable = new FixedKeyedServiceTable(keyedEntries);
        warmupCompleted = true;
    }

    //--------------------------------------------------------------------------------
    // Helper
    //--------------------------------------------------------------------------------

    private int NextSlot() => Interlocked.Increment(ref slotCounter) - 1;

    //--------------------------------------------------------------------------------
    // Validation
    //--------------------------------------------------------------------------------

    private void ValidateDescriptors()
    {
        List<Exception>? exceptions = null;
        foreach (var descriptor in descriptors)
        {
            if (descriptor.ServiceType.IsGenericTypeDefinition)
            {
                continue;
            }

            try
            {
                ValidateDescriptor(descriptor);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                (exceptions ??= []).Add(new InvalidOperationException($"Error while validating the service descriptor '{descriptor}': {e.Message}", e));
            }
        }

        if (exceptions is not null)
        {
            throw new AggregateException("Some services are not able to be constructed", exceptions);
        }
    }

    private void ValidateDescriptor(ServiceDescriptor descriptor)
    {
        var id = new ServiceIdentifier(descriptor.ServiceType, descriptor.IsKeyedService ? descriptor.ServiceKey : null);
        var accessor = ReferenceEquals(exactMap[id][^1], descriptor)
            ? GetEntry(id)
            : TryRealizeDescriptor(descriptor, id.ServiceType, id.Key, throwOnConstraintViolation: true);
        if (accessor is not null)
        {
            scopeValidator?.GetUsage(accessor)?.ThrowIfCaptive();
        }
    }

    //--------------------------------------------------------------------------------
    // Diagnostics
    //--------------------------------------------------------------------------------

    //--------------------------------------------------------------------------------
    // Activation
    //--------------------------------------------------------------------------------

    internal object Activate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        ServiceProviderScope scope)
    {
        var accessor = activationTable.Get(type) ?? AddActivationAccessor(type);

        var value = accessor.GetValue(scope);
        if (value is null)
        {
            throw new InvalidOperationException($"Type activation failed. type=[{type}]");
        }

        return value;
    }

    // Miss path. The accessor is created outside the lock as before (a racing thread discards its copy),
    // and the first one published under tableSync wins
    [MethodImpl(MethodImplOptions.NoInlining)]
    private ServiceAccessor AddActivationAccessor(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
    {
        var created = CreateActivationAccessor(type);
        lock (tableSync)
        {
            var existing = activationTable.Get(type);
            if (existing is not null)
            {
                return existing;
            }

            Volatile.Write(ref activationTable, activationTable.Add(type, created));
            return created;
        }
    }

    private ServiceAccessor CreateActivationAccessor(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
    {
        if (type.IsInterface || type.IsAbstract || type.IsGenericTypeDefinition)
        {
            throw new InvalidOperationException($"Type activation requires a concrete class. type=[{type}]");
        }

        // Descriptor-less accessor: fresh instance per call, never captured by the container.
        // Generated factory adoption, constructor selection, [Inject] and PostConstruct all come from the shared pipeline
        var accessor = CreateConstructorAccessor(type, type, ResultCache.None, serviceKey: null, trackDisposable: false, throwOnConstraintViolation: false);
        if (accessor is null)
        {
            throw new InvalidOperationException($"Type activation failed. type=[{type}]");
        }

        return scopeValidator is null ? accessor : scopeValidator.Wrap(accessor, type);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "The report is a development time diagnostic, and the types come from registrations the container already holds.")]
    internal List<Diagnostics.ServiceFactoryReportEntry> CreateFactoryReport()
    {
        var report = new List<Diagnostics.ServiceFactoryReportEntry>();
        foreach (var pair in exactMap)
        {
            var descriptor = pair.Value[^1];
            var key = descriptor.IsKeyedService ? descriptor.ServiceKey : null;
            var implementationType = descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType;

            if ((implementationType is null) || implementationType.IsGenericTypeDefinition || descriptor.ServiceType.IsGenericTypeDefinition)
            {
                report.Add(new Diagnostics.ServiceFactoryReportEntry(descriptor.ServiceType, implementationType, key, descriptor.Lifetime, Diagnostics.ServiceFactoryStatus.NotApplicable, null));
                continue;
            }

            ServiceAccessor? accessor;
            try
            {
                accessor = GetEntry(new ServiceIdentifier(descriptor.ServiceType, key));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                accessor = null;
            }

            var status = accessor switch
            {
                FactoryAccessor or DependencyFactoryAccessor or KeyedFactoryAccessor or KeyedDependencyFactoryAccessor => Diagnostics.ServiceFactoryStatus.Generated,
                ConstructorAccessor => Diagnostics.ServiceFactoryStatus.RuntimeFallback,
                null => Diagnostics.ServiceFactoryStatus.Unresolvable,
                _ => Diagnostics.ServiceFactoryStatus.NotApplicable
            };
            report.Add(new Diagnostics.ServiceFactoryReportEntry(descriptor.ServiceType, implementationType, key, descriptor.Lifetime, status, (accessor as ConstructorAccessor)?.Constructor));
        }

        // Activated types (realized lazily, so only types activated so far appear)
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var pair in activationTable.ToArray())
        {
            var accessor = ScopeValidator.Unwrap(pair.Value);
            var status = accessor switch
            {
                FactoryAccessor or DependencyFactoryAccessor => Diagnostics.ServiceFactoryStatus.Generated,
                ConstructorAccessor => Diagnostics.ServiceFactoryStatus.RuntimeFallback,
                _ => Diagnostics.ServiceFactoryStatus.NotApplicable
            };
            report.Add(new Diagnostics.ServiceFactoryReportEntry(pair.Key, pair.Key, null, ServiceLifetime.Transient, status, (accessor as ConstructorAccessor)?.Constructor));
        }

        return report;
    }

    //--------------------------------------------------------------------------------
    // Entry
    //--------------------------------------------------------------------------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ServiceAccessor? GetEntry(ServiceIdentifier id)
    {
        var fixedAccessor = id.Key is null ? typeTable.Get(id.ServiceType) : keyedTable.Get(id.ServiceType, id.Key);
        var accessor = fixedAccessor ?? GetEntrySlow(id);
        return scopeValidator is null ? accessor : ScopeValidator.Unwrap(accessor);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? ResolveType(Type serviceType, ServiceProviderScope scope)
    {
        return typeTable.TryResolve(serviceType, scope, out var value) ? value : GetEntrySlow(new ServiceIdentifier(serviceType, null))?.GetValue(scope);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? ResolveKeyed(Type serviceType, object serviceKey, ServiceProviderScope scope)
    {
        return keyedTable.TryResolve(serviceType, serviceKey, scope, out var value) ? value : GetEntrySlow(new ServiceIdentifier(serviceType, serviceKey))?.GetValue(scope);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ServiceAccessor? GetEntrySlow(ServiceIdentifier id)
    {
        // IEnumerable, Closed generic, AnyKey, Unrealized registration, Unknown type

        ObjectDisposedException.ThrowIf(disposedSentinel, typeof(IServiceProvider));

        if (entries.TryGetValue(id, out var existing))
        {
            if (existing is not null)
            {
                PromoteEntry(id, existing);
            }

            return existing;
        }

        var stack = realizationStack ??= [];
        for (var i = 0; i < stack.Count; i++)
        {
            if (stack[i].Equals(id))
            {
                throw CreateCircularDependencyException(stack, i, id);
            }
        }

        stack.Add(id);
        try
        {
            var created = CreateEntry(id);
            if ((scopeValidator is not null) && (created is not null))
            {
                created = scopeValidator.Wrap(created, id.ServiceType);
            }

            var realized = entries.GetOrAdd(id, created);
            if (realized is not null)
            {
                PromoteEntry(id, realized);
            }

            return realized;
        }
        finally
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PromoteEntry(ServiceIdentifier id, ServiceAccessor accessor)
    {
        lock (tableSync)
        {
            if (!warmupCompleted)
            {
                return;
            }

            if (id.Key is null)
            {
                if (typeTable.Get(id.ServiceType) is null)
                {
                    Volatile.Write(ref typeTable, typeTable.Add(id.ServiceType, accessor));
                }
            }
            else
            {
                if (keyedTable.Get(id.ServiceType, id.Key) is null)
                {
                    Volatile.Write(ref keyedTable, keyedTable.Add(id.ServiceType, id.Key, accessor));
                }
            }
        }
    }

    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    private static InvalidOperationException CreateCircularDependencyException(List<ServiceIdentifier> stack, int startIndex, ServiceIdentifier id)
    {
        var chain = String.Join(" -> ", stack.Skip(startIndex).Select(static x => TypeNameHelper.GetTypeDisplayName(x.ServiceType)));
        var message = $"A circular dependency was detected for the service of type '{TypeNameHelper.GetTypeDisplayName(id.ServiceType)}'." +
                      Environment.NewLine +
                      chain +
                      " -> " + TypeNameHelper.GetTypeDisplayName(id.ServiceType);
        return new InvalidOperationException(message);
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    private ServiceAccessor? CreateEntry(ServiceIdentifier id)
    {
        var serviceType = id.ServiceType;
        if (serviceType.IsGenericTypeDefinition)
        {
            return null;
        }

        // Exact match
        if (exactMap.TryGetValue(id, out var list))
        {
            return TryRealizeDescriptor(list[^1], serviceType, id.Key, throwOnConstraintViolation: true);
        }

        // Check for AnyKey match
        if ((id.Key is not null) &&
            !ReferenceEquals(id.Key, KeyedService.AnyKey) &&
            exactMap.TryGetValue(new ServiceIdentifier(serviceType, KeyedService.AnyKey), out var anyList))
        {
            return TryRealizeDescriptor(anyList[^1], serviceType, id.Key, throwOnConstraintViolation: true);
        }

        if (serviceType.IsConstructedGenericType)
        {
            var definition = serviceType.GetGenericTypeDefinition();

            // IEnumerable<T>
            if (definition == typeof(IEnumerable<>))
            {
                return CreateEnumerableAccessor(serviceType, id.Key);
            }

            // Open generics
            if (exactMap.TryGetValue(new ServiceIdentifier(definition, id.Key), out var openList))
            {
                return TryRealizeDescriptor(openList[^1], serviceType, id.Key, throwOnConstraintViolation: true);
            }

            if ((id.Key is not null) && !ReferenceEquals(id.Key, KeyedService.AnyKey) &&
                exactMap.TryGetValue(new ServiceIdentifier(definition, KeyedService.AnyKey), out var anyOpenList))
            {
                return TryRealizeDescriptor(anyOpenList[^1], serviceType, id.Key, throwOnConstraintViolation: true);
            }
        }

        return null;
    }

    //--------------------------------------------------------------------------------
    // Descriptor
    //--------------------------------------------------------------------------------

    private ServiceAccessor? TryRealizeDescriptor(ServiceDescriptor descriptor, Type serviceType, object? requestedKey, bool throwOnConstraintViolation)
    {
        var effectiveKey = descriptor.IsKeyedService
            ? (ReferenceEquals(descriptor.ServiceKey, KeyedService.AnyKey) ? requestedKey : descriptor.ServiceKey)
            : null;

        var cacheKey = new AccessorCacheKey(descriptor, serviceType, effectiveKey);
        if (descriptorAccessors.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var created = CreateAccessor(descriptor, serviceType, effectiveKey, throwOnConstraintViolation);
        if (created is null)
        {
            return null;
        }

        scopeValidator?.Add(created, serviceType, []);

        return descriptorAccessors.GetOrAdd(cacheKey, created);
    }

    private ServiceAccessor? CreateAccessor(ServiceDescriptor descriptor, Type serviceType, object? effectiveKey, bool throwOnConstraintViolation)
    {
        var cache = descriptor.Lifetime switch
        {
            ServiceLifetime.Singleton => ResultCache.Root,
            ServiceLifetime.Scoped => ResultCache.Scoped,
            _ => ResultCache.None
        };

        if (descriptor is ForwardingServiceDescriptor forwarding)
        {
            _ = GetEntry(new ServiceIdentifier(forwarding.TargetType, effectiveKey));
        }

        // Transient tracking can be disabled per registration or globally. Root/Scoped disposal is always tracked.
        var trackDisposable = (descriptor is not ForwardingServiceDescriptor) && ((cache != ResultCache.None) || ResolveTransientTracking(descriptor));

        if (!descriptor.IsKeyedService)
        {
            if (descriptor.ImplementationInstance is not null)
            {
                // Constant
                return new ConstantAccessor(descriptor.ImplementationInstance);
            }

            if (descriptor.ImplementationFactory is not null)
            {
                // Factory
                return new FactoryAccessor(descriptor.ImplementationFactory, cache, cache == ResultCache.Scoped ? NextSlot() : -1, trackDisposable);
            }

            return CreateConstructorAccessor(descriptor.ImplementationType!, serviceType, cache, serviceKey: null, trackDisposable, throwOnConstraintViolation);
        }

        if (descriptor.KeyedImplementationInstance is not null)
        {
            // Constant
            return new ConstantAccessor(descriptor.KeyedImplementationInstance);
        }

        if (descriptor.KeyedImplementationFactory is not null)
        {
            // Keyed
            return new KeyedFactoryAccessor(descriptor.KeyedImplementationFactory, effectiveKey, cache, cache == ResultCache.Scoped ? NextSlot() : -1, trackDisposable);
        }

        return CreateConstructorAccessor(descriptor.KeyedImplementationType!, serviceType, cache, serviceKey: effectiveKey, trackDisposable, throwOnConstraintViolation);
    }

    private bool ResolveTransientTracking(ServiceDescriptor descriptor)
    {
        if (descriptor is TrackingServiceDescriptor { Tracking: not DisposableTracking.Default } tracked)
        {
            return tracked.Tracking == DisposableTracking.Enabled;
        }

        if (trackingOverrides is not null)
        {
            var implementationType = descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType;
            if ((implementationType is not null) && trackingOverrides.TryGetValue(implementationType, out var tracking))
            {
                return tracking == DisposableTracking.Enabled;
            }

            if (trackingOverrides.TryGetValue(descriptor.ServiceType, out tracking))
            {
                return tracking == DisposableTracking.Enabled;
            }
        }

        return trackTransientDisposables;
    }

    [UnconditionalSuppressMessage("AotAnalysis", "IL3050", Justification = "Only open generics with value type arguments can fail at runtime, which is documented as a runtime path limitation.")]
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "Constructors of the closed type are preserved through the metadata of the registered open generic implementation type.")]
    [UnconditionalSuppressMessage("Trimming", "IL2068", Justification = "Same as above.")]
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    private static Type MakeClosedGenericType(Type definition, Type[] typeArguments) => definition.MakeGenericType(typeArguments);

    //--------------------------------------------------------------------------------
    // Constructor
    //--------------------------------------------------------------------------------

    private ServiceAccessor? CreateConstructorAccessor(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType,
        Type serviceType,
        ResultCache cache,
        object? serviceKey,
        bool trackDisposable,
        bool throwOnConstraintViolation)
    {
        var implType = implementationType;
        if (implType.IsGenericTypeDefinition)
        {
            try
            {
                implType = MakeClosedGenericType(implType, serviceType.GenericTypeArguments);
            }
            catch (ArgumentException) when (!throwOnConstraintViolation)
            {
                // Invalid closed generic type
                return null;
            }
        }

        var slot = cache == ResultCache.Scoped ? NextSlot() : -1;

        var constructors = implType.GetConstructors();
        if (constructors.Length == 0)
        {
            if (implType.IsValueType)
            {
                // Value type
                return new ValueTypeAccessor(implType, typeof(IInitializable).IsAssignableFrom(implType), cache, slot, trackDisposable && IsDisposableType(implType));
            }

            throw new InvalidOperationException($"A suitable constructor for type '{implType}' could not be located. Ensure the type is concrete and all parameters of a public constructor are either registered as services or passed as arguments. Also ensure no extraneous arguments are provided.");
        }

        if (constructors.Length == 1)
        {
            var plans = BuildParameterPlans(constructors[0], implType, serviceKey, throwOnMiss: true)!;
            return CreateFinalAccessor(serviceType, implType, constructors[0], plans, serviceKey, cache, slot, trackDisposable);
        }

        // Select best constructor according to the MEDI rules
        Array.Sort(constructors, static (x, y) => y.GetParameters().Length.CompareTo(x.GetParameters().Length));

        ConstructorInfo? best = null;
        ParameterPlan[]? bestPlans = null;
        HashSet<Type>? bestTypes = null;
        foreach (var constructor in constructors)
        {
            var plans = BuildParameterPlans(constructor, implType, serviceKey, throwOnMiss: false);
            if (plans is null)
            {
                continue;
            }

            var types = new HashSet<Type>(constructor.GetParameters().Select(static p => p.ParameterType));
            if (best is null)
            {
                best = constructor;
                bestPlans = plans;
                bestTypes = types;
            }
            else if (bestTypes!.IsSupersetOf(types))
            {
                // Current is better
            }
            else
            {
                throw new InvalidOperationException($"Unable to activate type '{implType}'. The following constructors are ambiguous:{Environment.NewLine}{best}{Environment.NewLine}{constructor}");
            }
        }

        if (best is null)
        {
            throw new InvalidOperationException($"No constructor for type '{implType}' can be instantiated using services from the service container and default values.");
        }

        return CreateFinalAccessor(serviceType, implType, best, bestPlans!, serviceKey, cache, slot, trackDisposable);
    }

    private static bool IsDisposableType(Type type) => typeof(IDisposable).IsAssignableFrom(type) || typeof(IAsyncDisposable).IsAssignableFrom(type);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Types with a PostConstruct specification are preserved because generated code references them statically, and types registered only at runtime are documented as a limitation.")]
    private static (MethodInfo? PostConstruct, bool Initializable) ResolveInitializer(Type implType)
    {
        string? name = null;
        foreach (var attribute in implType.GetCustomAttributes(inherit: false))
        {
            var candidate = attribute switch
            {
                SingletonAttribute singleton => singleton.PostConstruct,
                ScopedAttribute scoped => scoped.PostConstruct,
                TransientAttribute transient => transient.PostConstruct,
                _ => null
            };

            if (candidate is not null)
            {
                name = candidate;
                break;
            }
        }

        if (GeneratedFactoryRegistry.TryGetInitializer(implType, out var registered))
        {
            name = registered;
        }

        if (name is not null)
        {
            var method = implType.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
            if ((method is null) || (method.ReturnType != typeof(void)) || method.IsGenericMethodDefinition)
            {
                throw new InvalidOperationException($"PostConstruct method must be a public parameterless instance method returning void. type=[{implType}] method=[{name}]");
            }

            return (method, false);
        }

        return (null, typeof(IInitializable).IsAssignableFrom(implType));
    }

    //--------------------------------------------------------------------------------
    // Generated factory
    //--------------------------------------------------------------------------------

    private ServiceAccessor CreateFinalAccessor(Type serviceType, Type implType, ConstructorInfo constructor, ParameterPlan[] plans, object? serviceKey, ResultCache cache, int slot, bool trackDisposable)
    {
        var accessor = CreateFinalAccessor(implType, constructor, plans, serviceKey, cache, slot, trackDisposable);
        if (validateOnBuild || (scopeValidator is not null))
        {
            var properties = BuildPropertyInjections(implType);
            scopeValidator?.Add(accessor, serviceType, plans.Concat(properties.Select(static x => x.Plan)).Select(static x => x.Accessor).OfType<ServiceAccessor>());
        }

        return accessor;
    }

    private ServiceAccessor CreateFinalAccessor(Type implType, ConstructorInfo constructor, ParameterPlan[] plans, object? serviceKey, ResultCache cache, int slot, bool trackDisposable)
    {
        var track = trackDisposable && IsDisposableType(implType);

        if (serviceKey is null)
        {
            if (GeneratedFactoryRegistry.TryGet(implType, out var generated) &&
                ConstructorMatches(constructor, generated.ConstructorParameterTypes) &&
                IsAllPlansAreServices(plans) &&
                InlinedDependenciesMatch(generated.InlinedDependencies, generated.Factory))
            {
                if (generated.Dependencies is null)
                {
                    // Factory
                    return new FactoryAccessor(Unsafe.As<Func<IServiceProvider, object>>(generated.Factory), cache, slot, track);
                }

                if (TryResolveDependencies(generated.Dependencies, out var dependencyAccessors, out var dependencyHandles))
                {
                    // Dependency factory
                    return new DependencyFactoryAccessor(Unsafe.As<Func<IServiceProvider, object?[], object>>(generated.Factory), dependencyAccessors, dependencyHandles, cache, slot, track);
                }
            }
        }
        else
        {
            if (GeneratedFactoryRegistry.TryGetKeyed(implType, out var generatedKeyed) &&
                ConstructorMatches(constructor, generatedKeyed.ConstructorParameterTypes) &&
                IsAllPlansAreServicesOrServiceKey(plans) &&
                InlinedDependenciesMatch(generatedKeyed.InlinedDependencies, (Delegate?)generatedKeyed.Factory ?? generatedKeyed.KeyedDependencyFactory!))
            {
                if (generatedKeyed.KeyedDependencyFactory is null)
                {
                    // Keyed
                    return new KeyedFactoryAccessor(generatedKeyed.Factory!, serviceKey, cache, slot, track);
                }

                if (TryResolveDependencies(generatedKeyed.Dependencies, out var keyedDependencyAccessors, out var keyedDependencyHandles))
                {
                    // Keyed dependency
                    return new KeyedDependencyFactoryAccessor(generatedKeyed.KeyedDependencyFactory, serviceKey, keyedDependencyAccessors, keyedDependencyHandles, cache, slot, track);
                }
            }
        }

        // Constructor
        var properties = BuildPropertyInjections(implType);
        var (postConstruct, initializable) = ResolveInitializer(implType);
        return new ConstructorAccessor(constructor, plans, properties, postConstruct, initializable, cache, slot, track);
    }

    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    private static bool IsAllPlansAreServices(ParameterPlan[] plans)
    {
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var plan in plans)
        {
            if (!plan.IsService)
            {
                return false;
            }
        }

        return true;
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    private static bool IsAllPlansAreServicesOrServiceKey(ParameterPlan[] plans)
    {
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var plan in plans)
        {
            if (!plan.IsService && !plan.IsServiceKey)
            {
                return false;
            }
        }

        return true;
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    private bool InlinedDependenciesMatch(InlinedDependency[] dependencies, Delegate factory)
    {
        foreach (var dependency in dependencies)
        {
            var accessor = GetEntry(new ServiceIdentifier(dependency.ServiceType, null));
            if (!GeneratedFactoryRegistry.TryGet(dependency.ImplementationType, out var entry) ||
                !UsesGeneratedFactory(accessor, entry, ResultCache.None) ||
                ((entry.Overridden is not null) && !OverriddenFactoryMatches(entry, factory)))
            {
                return false;
            }
        }

        return true;
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    private bool OverriddenFactoryMatches(GeneratedFactoryRegistry.Entry entry, Delegate factory)
    {
        var assembly = factory.Target?.GetType().Assembly;
        if (assembly is null)
        {
            return false;
        }

        for (var current = entry; current is not null; current = current.Overridden)
        {
            if (current.Factory.Target?.GetType().Assembly == assembly)
            {
                return ReferenceEquals(current, entry) || InlinedDependenciesMatch(current.InlinedDependencies, factory);
            }
        }

        return false;
    }

    private bool TryResolveDependencies(DependencyPlan[] dependencies, out ServiceAccessor[] accessors, out DependencyAccessor?[] handles)
    {
        accessors = dependencies.Length == 0 ? [] : new ServiceAccessor[dependencies.Length];
        handles = dependencies.Length == 0 ? [] : new DependencyAccessor?[dependencies.Length];
        for (var i = 0; i < dependencies.Length; i++)
        {
            var accessor = GetEntry(new ServiceIdentifier(dependencies[i].ServiceType, null));
            if (dependencies[i].UseAccessor)
            {
                if (accessor is null)
                {
                    return false;
                }

                accessors[i] = accessor;
                handles[i] = new DependencyAccessor(accessor, dependencies[i].ServiceType);
                continue;
            }

            if (!GeneratedFactoryRegistry.TryGet(dependencies[i].ImplementationType!, out var entry) ||
                !UsesGeneratedFactory(accessor, entry, ResultCache.Root))
            {
                return false;
            }

            accessors[i] = accessor!;
        }

        return true;
    }

    private static bool UsesGeneratedFactory(ServiceAccessor? accessor, GeneratedFactoryRegistry.Entry entry, ResultCache requiredCache)
    {
        if ((requiredCache == ResultCache.None) && (accessor is { TrackDisposable: true }))
        {
            return false;
        }

        return accessor switch
        {
            FactoryAccessor factory when factory.Cache == requiredCache => ReferenceEquals(factory.Factory, entry.Factory),
            DependencyFactoryAccessor withDependencies when withDependencies.Cache == requiredCache => ReferenceEquals(withDependencies.Factory, entry.Factory),
            _ => false
        };
    }

    private static bool ConstructorMatches(ConstructorInfo constructor, Type[] assumedParameterTypes)
    {
        var parameters = constructor.GetParameters();
        if (parameters.Length != assumedParameterTypes.Length)
        {
            return false;
        }

        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var i = 0; i < parameters.Length; i++)
        {
            if (!ReferenceEquals(parameters[i].ParameterType, assumedParameterTypes[i]))
            {
                return false;
            }
        }

        return true;
    }

    //--------------------------------------------------------------------------------
    // Injection
    //--------------------------------------------------------------------------------

    private static readonly PropertyInjection[] EmptyPropertyInjections = [];

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Types with [Inject] properties are preserved because generated code references them statically, and types registered only at runtime are documented as a limitation.")]
    private PropertyInjection[] BuildPropertyInjections(Type implType)
    {
        List<PropertyInjection>? list = null;
        foreach (var property in implType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var inject = property.GetCustomAttribute<InjectAttribute>();
            if (inject is null)
            {
                continue;
            }

            var setter = property.SetMethod;
            if ((setter is null) &&
                (implType.GetMethod("set_" + property.Name, BindingFlags.Public | BindingFlags.Instance, [property.PropertyType]) is { } inherited) &&
                (inherited.GetBaseDefinition().DeclaringType == property.GetMethod!.GetBaseDefinition().DeclaringType))
            {
                setter = inherited;
            }

            if ((setter is null) || !setter.IsPublic)
            {
                throw new InvalidOperationException($"[Inject] property must have a public setter. type=[{implType}] property=[{property.Name}]");
            }

            var accessor = GetEntry(new ServiceIdentifier(property.PropertyType, inject.Key));
            if (accessor is null)
            {
                throw new InvalidOperationException($"Unable to resolve service for type '{property.PropertyType}' while attempting to activate '{implType}'.");
            }

            (list ??= []).Add(new PropertyInjection(MethodInvoker.Create(setter), ParameterPlan.FromService(accessor)));
        }

        return list is null ? EmptyPropertyInjections : [.. list];
    }

    private ParameterPlan[]? BuildParameterPlans(ConstructorInfo constructor, Type implementationType, object? serviceKey, bool throwOnMiss)
    {
        var parameters = constructor.GetParameters();
        if (parameters.Length == 0)
        {
            return [];
        }

        var plans = new ParameterPlan[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];

            if (parameter.GetCustomAttribute<ServiceKeyAttribute>() is not null)
            {
                if (serviceKey is not null)
                {
                    if ((parameter.ParameterType != serviceKey.GetType()) && (parameter.ParameterType != typeof(object)) && !ReferenceEquals(serviceKey, KeyedService.AnyKey))
                    {
                        throw new InvalidOperationException($"The type of the key '{serviceKey.GetType()}' used for lookup doesn't match the type '{parameter.ParameterType}' in the constructor parameter with the ServiceKey attribute.");
                    }

                    plans[i] = ParameterPlan.FromServiceKey(serviceKey);
                    continue;
                }

                if (ParameterDefaults.TryGetDefaultValue(parameter, out var keyDefault))
                {
                    plans[i] = ParameterPlan.FromConstant(keyDefault);
                    continue;
                }

                if (throwOnMiss)
                {
                    throw new InvalidOperationException($"Unable to resolve service for type '{parameter.ParameterType}' while attempting to activate '{implementationType}'.");
                }

                return null;
            }

            object? key = null;
            var fromKeyed = parameter.GetCustomAttribute<FromKeyedServicesAttribute>();
            if (fromKeyed is not null)
            {
                key = fromKeyed.LookupMode == ServiceKeyLookupMode.InheritKey ? serviceKey : fromKeyed.Key;
            }

            var accessor = GetEntry(new ServiceIdentifier(parameter.ParameterType, key));
            if (accessor is not null)
            {
                plans[i] = ParameterPlan.FromService(accessor);
                continue;
            }

            if (ParameterDefaults.TryGetDefaultValue(parameter, out var defaultValue))
            {
                plans[i] = ParameterPlan.FromConstant(defaultValue);
                continue;
            }

            if (throwOnMiss)
            {
                throw new InvalidOperationException($"Unable to resolve service for type '{parameter.ParameterType}' while attempting to activate '{implementationType}'.");
            }

            return null;
        }

        return plans;
    }

    //--------------------------------------------------------------------------------
    // IEnumerable<T>
    //--------------------------------------------------------------------------------

    private ServiceAccessor CreateEnumerableAccessor(Type serviceType, object? key)
    {
        var elementType = serviceType.GenericTypeArguments[0];
        var items = new List<ServiceAccessor>();

        if (ReferenceEquals(key, KeyedService.AnyKey))
        {
            foreach (var descriptor in descriptors)
            {
                if (!descriptor.IsKeyedService || ReferenceEquals(descriptor.ServiceKey, KeyedService.AnyKey))
                {
                    continue;
                }

                AddEnumerableItem(items, descriptor, elementType, descriptor.ServiceKey);
            }
        }
        else
        {
            foreach (var descriptor in descriptors)
            {
                var matches = key is null
                    ? !descriptor.IsKeyedService
                    : descriptor.IsKeyedService &&
                      !ReferenceEquals(descriptor.ServiceKey, KeyedService.AnyKey) &&
                      Equals(descriptor.ServiceKey, key);
                if (!matches)
                {
                    continue;
                }

                AddEnumerableItem(items, descriptor, elementType, key);
            }
        }

        var cache = ResultCache.Root;
        foreach (var item in items)
        {
            if (item.Cache == ResultCache.None)
            {
                cache = ResultCache.None;
                break;
            }

            if (item.Cache == ResultCache.Scoped)
            {
                cache = ResultCache.Scoped;
            }
        }

        if (items.Count == 0)
        {
            cache = ResultCache.None;
        }

        if ((key is null) &&
            (cache == ResultCache.None) &&
            GeneratedFactoryRegistry.TryGetEnumerable(elementType, out var generatedEnumerable) &&
            IsEnumerableElementsMatch(items, generatedEnumerable))
        {
            // Factory
            var factoryAccessor = new FactoryAccessor(generatedEnumerable.Factory, ResultCache.None, -1, trackDisposable: false);
            scopeValidator?.Add(factoryAccessor, serviceType, items);
            return factoryAccessor;
        }

        // Enumerable
        var accessor = new EnumerableAccessor(elementType, items, cache, cache == ResultCache.Scoped ? NextSlot() : -1);
        scopeValidator?.Add(accessor, serviceType, items);
        return accessor;
    }

    private bool IsEnumerableElementsMatch(List<ServiceAccessor> items, GeneratedFactoryRegistry.EnumerableEntry enumerable)
    {
        var expected = enumerable.ElementImplementationTypes;
        if (items.Count != expected.Length)
        {
            return false;
        }

        for (var i = 0; i < expected.Length; i++)
        {
            if (!GeneratedFactoryRegistry.TryGet(expected[i], out var entry) ||
                !UsesGeneratedFactory(items[i], entry, ResultCache.None) ||
                ((entry.Overridden is not null) && !OverriddenFactoryMatches(entry, enumerable.Factory)))
            {
                return false;
            }
        }

        return true;
    }

    private void AddEnumerableItem(List<ServiceAccessor> items, ServiceDescriptor descriptor, Type elementType, object? requestedKey)
    {
        if (ReferenceEquals(descriptor.ServiceType, elementType))
        {
            var accessor = TryRealizeDescriptor(descriptor, elementType, requestedKey, throwOnConstraintViolation: false);
            if (accessor is not null)
            {
                items.Add(accessor);
            }
        }
        else if (elementType.IsConstructedGenericType && ReferenceEquals(descriptor.ServiceType, elementType.GetGenericTypeDefinition()))
        {
            var accessor = TryRealizeDescriptor(descriptor, elementType, requestedKey, throwOnConstraintViolation: false);
            if (accessor is not null)
            {
                items.Add(accessor);
            }
        }
    }

    //--------------------------------------------------------------------------------
    // IsService
    //--------------------------------------------------------------------------------

    public bool IsService(ServiceIdentifier id)
    {
        var serviceType = id.ServiceType;
        if (serviceType.IsGenericTypeDefinition)
        {
            return false;
        }

        if ((id.Key is null) &&
            ((serviceType == typeof(IServiceProvider)) ||
             (serviceType == typeof(IServiceScopeFactory)) ||
             (serviceType == typeof(IServiceProviderIsService)) ||
             (serviceType == typeof(IServiceProviderIsKeyedService)) ||
             (serviceType == typeof(ITypeActivator))))
        {
            return true;
        }

        if (ReferenceEquals(id.Key, KeyedService.AnyKey))
        {
            return keyedServiceTypes.Contains(serviceType) || (serviceType.IsConstructedGenericType && keyedServiceTypes.Contains(serviceType.GetGenericTypeDefinition()));
        }

        if (exactMap.ContainsKey(id))
        {
            return true;
        }

        if ((id.Key is not null) && exactMap.ContainsKey(new ServiceIdentifier(serviceType, KeyedService.AnyKey)))
        {
            return true;
        }

        if (serviceType.IsConstructedGenericType)
        {
            var definition = serviceType.GetGenericTypeDefinition();
            if (definition == typeof(IEnumerable<>))
            {
                return true;
            }

            if (exactMap.ContainsKey(new ServiceIdentifier(definition, id.Key)))
            {
                return true;
            }

            if ((id.Key is not null) && exactMap.ContainsKey(new ServiceIdentifier(definition, KeyedService.AnyKey)))
            {
                return true;
            }
        }

        return false;
    }

    //--------------------------------------------------------------------------------
    // Inner
    //--------------------------------------------------------------------------------

    private readonly struct AccessorCacheKey : IEquatable<AccessorCacheKey>
    {
        private readonly ServiceDescriptor descriptor;
        private readonly Type serviceType;
        private readonly object? key;

        public AccessorCacheKey(ServiceDescriptor descriptor, Type serviceType, object? key)
        {
            this.descriptor = descriptor;
            this.serviceType = serviceType;
            this.key = key;
        }

        public bool Equals(AccessorCacheKey other) =>
            ReferenceEquals(descriptor, other.descriptor) &&
            ReferenceEquals(serviceType, other.serviceType) &&
            (key is null ? other.key is null : (other.key is not null) && key.Equals(other.key));

        public override bool Equals(object? obj) => (obj is AccessorCacheKey other) && Equals(other);

        public override int GetHashCode()
        {
            var hash = RuntimeHelpers.GetHashCode(descriptor) * 397;
            hash ^= RuntimeHelpers.GetHashCode(serviceType);
            return key is null ? hash : (hash * 397) ^ key.GetHashCode();
        }
    }
}
