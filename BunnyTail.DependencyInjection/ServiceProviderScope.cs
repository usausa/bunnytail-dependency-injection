namespace BunnyTail.DependencyInjection;

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using BunnyTail.DependencyInjection.Internal;

using Microsoft.Extensions.DependencyInjection;

// ReSharper disable RedundantExtendsListEntry
public sealed class ServiceProviderScope :
    IServiceScope,
    IServiceProvider,
    IKeyedServiceProvider,
    ISupportRequiredService,
    ITypeActivator,
    IDisposable,
    IAsyncDisposable
{
    private static readonly object NullSentinel = new();

    private const int MaxLinearDeduplicationCount = 64;

    private readonly GeneratedServiceProvider provider;

    private ServiceRegistry registry;

    private object?[] slots = [];

    private List<object?>? disposables;

    private bool disposed;

    internal bool IsRootScope { get; }

    internal ServiceProviderScope RootScope => IsRootScope ? this : provider.RootScope;

    internal object Sync { get; } = new();

    public IServiceProvider ServiceProvider => this;

    internal ServiceProviderScope(GeneratedServiceProvider provider, bool isRootScope)
    {
        this.provider = provider;
        registry = provider.Registry;
        IsRootScope = isRootScope;
    }

    //--------------------------------------------------------------------------------
    // Resolve
    //--------------------------------------------------------------------------------

    public object? GetService(Type serviceType) => registry.ResolveType(serviceType, this);

    public object GetRequiredService(Type serviceType)
    {
        var service = GetService(serviceType);
        if (service is null)
        {
            ThrowNoService(serviceType);
        }

        return service;
    }

    public object? GetKeyedService(Type serviceType, object? serviceKey)
    {
        if (serviceKey is null)
        {
            return GetService(serviceType);
        }

        if (ReferenceEquals(serviceKey, KeyedService.AnyKey) && !IsEnumerableService(serviceType))
        {
            ThrowAnyKeyNotEnumerable();
        }

        return registry.ResolveKeyed(serviceType, serviceKey, this);
    }

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
    {
        var service = GetKeyedService(serviceType, serviceKey);
        if (service is null)
        {
            ThrowNoKeyedService(serviceType, serviceKey);
        }

        return service;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CheckRegistered(Type serviceType, object? serviceKey)
    {
        if (registry.GetEntry(new ServiceIdentifier(serviceType, serviceKey)) is null)
        {
            ThrowNoKeyedService(serviceType, serviceKey);
        }
    }

    private static bool IsEnumerableService(Type serviceType) =>
        serviceType.IsConstructedGenericType && (serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>));

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNoService(Type serviceType) =>
        throw new InvalidOperationException($"No service for type '{serviceType}' has been registered.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNoKeyedService(Type serviceType, object? serviceKey)
    {
        throw serviceKey is null
            ? new InvalidOperationException($"No service for type '{serviceType}' has been registered.")
            : new InvalidOperationException($"No service for type '{serviceType}' and service key '{serviceKey}' has been registered.");
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowAnyKeyNotEnumerable() =>
        throw new InvalidOperationException("KeyedService.AnyKey can only be used to retrieve an IEnumerable of keyed services.");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T? GetService<T>() => (T?)GetService(typeof(T));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T GetRequiredService<T>() => (T)GetRequiredService(typeof(T));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T? GetKeyedService<T>(object? serviceKey) => (T?)GetKeyedService(typeof(T), serviceKey);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T GetRequiredKeyedService<T>(object? serviceKey) => (T)GetRequiredKeyedService(typeof(T), serviceKey);

    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T ResolveService<T>()
    {
        var serviceType = typeof(T);
        var value = GetService(serviceType);
        return value is null ? default! : (T)value;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T ResolveKeyedService<T>(object? serviceKey)
    {
        var serviceType = typeof(T);
        var value = GetKeyedService(serviceType, serviceKey);
        if (value is null)
        {
            CheckRegistered(serviceType, serviceKey);
            return default!;
        }

        return (T)value;
    }

    //--------------------------------------------------------------------------------
    // ITypeActivator
    //--------------------------------------------------------------------------------

    public object Activate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
    {
        CheckDisposed();
        return registry.Activate(type, this);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Activate<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>()
        where T : class
        => (T)Activate(typeof(T));

    //--------------------------------------------------------------------------------
    // Slot storage
    //--------------------------------------------------------------------------------

    internal static object WrapSlotValue(object? value) => value ?? NullSentinel;

    internal static object? UnwrapSlotValue(object value) => ReferenceEquals(value, NullSentinel) ? null : value;

    internal object? GetSlot(int index)
    {
        var array = slots;
        return (uint)index < (uint)array.Length ? array[index] : null;
    }

    internal void SetSlotUnderLock(int index, object? value)
    {
        var array = slots;
        if (index >= array.Length)
        {
            var newArray = new object?[((index >> 3) << 3) + 8];
            Array.Copy(array, newArray, array.Length);
            slots = newArray;
            array = newArray;
        }

        array[index] = WrapSlotValue(value);
    }

    //--------------------------------------------------------------------------------
    // Disposal tracking
    //--------------------------------------------------------------------------------

    internal void CheckDisposed() => ObjectDisposedException.ThrowIf(disposed, typeof(IServiceProvider));

    internal void CaptureDisposable(object? value)
    {
        if ((value is not IDisposable) && (value is not IAsyncDisposable))
        {
            return;
        }

        lock (Sync)
        {
            if (!disposed)
            {
                (disposables ??= []).Add(value);
                return;
            }
        }

        DisposeLateAndThrow(value);
    }

    internal void CaptureDisposableUnderLock(object? value)
    {
        if ((value is not IDisposable) && (value is not IAsyncDisposable))
        {
            return;
        }

        if (disposed)
        {
            DisposeLateAndThrow(value);
        }

        (disposables ??= []).Add(value);
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DisposeLateAndThrow(object value)
    {
        if (value is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else
        {
            Task.Run(() => ((IAsyncDisposable)value).DisposeAsync().AsTask()).GetAwaiter().GetResult();
        }

        throw new ObjectDisposedException(nameof(IServiceProvider));
    }

    //--------------------------------------------------------------------------------
    // Dispose
    //--------------------------------------------------------------------------------

    public void Dispose()
    {
        List<object?>? toDispose;
        lock (Sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            registry = ServiceRegistry.DisposedSentinel;
            toDispose = disposables;
            disposables = null;
        }

        if (toDispose is null)
        {
            return;
        }

        if (toDispose.Count > 1)
        {
            DeduplicateDisposables(CollectionsMarshal.AsSpan(toDispose));
        }

        DisposeFrom(toDispose, toDispose.Count - 1);
    }

    public ValueTask DisposeAsync()
    {
        List<object?>? toDispose;
        lock (Sync)
        {
            if (disposed)
            {
                return default;
            }

            disposed = true;
            registry = ServiceRegistry.DisposedSentinel;
            toDispose = disposables;
            disposables = null;
        }

        if (toDispose is null)
        {
            return default;
        }

        if (toDispose.Count > 1)
        {
            DeduplicateDisposables(CollectionsMarshal.AsSpan(toDispose));
        }

        return DisposeFromAsync(toDispose, toDispose.Count - 1);
    }

    private static void DeduplicateDisposables(Span<object?> span)
    {
        if (span.Length > MaxLinearDeduplicationCount)
        {
            var seen = new HashSet<object>(span.Length, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < span.Length; i++)
            {
                var value = span[i];
                if (value is null)
                {
                    continue;
                }

                if (!seen.Add(value))
                {
                    span[i] = null;
                }
            }
        }
        else
        {
            for (var i = 0; i < span.Length; i++)
            {
                var value = span[i];
                if (value is null)
                {
                    continue;
                }

                for (var j = i + 1; j < span.Length; j++)
                {
                    if (ReferenceEquals(value, span[j]))
                    {
                        span[j] = null;
                    }
                }
            }
        }
    }

    private static void DisposeFrom(List<object?> list, int start)
    {
        var i = start;
        try
        {
            for (; i >= 0; i--)
            {
                var value = list[i];
                if (value is null)
                {
                    continue;
                }

                if (value is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                else
                {
                    throw new InvalidOperationException($"'{value.GetType()}' type only implements IAsyncDisposable. Use DisposeAsync to dispose the container.");
                }
            }
        }
        finally
        {
            if (i >= 0)
            {
                DisposeFrom(list, i - 1);
            }
        }
    }

    private static async ValueTask DisposeFromAsync(List<object?> list, int start)
    {
        var i = start;
        try
        {
            for (; i >= 0; i--)
            {
                var value = list[i];
                if (value is null)
                {
                    continue;
                }

                if (value is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                else
                {
                    ((IDisposable)value).Dispose();
                }
            }
        }
        finally
        {
            if (i >= 0)
            {
                await DisposeFromAsync(list, i - 1).ConfigureAwait(false);
            }
        }
    }
}
// ReSharper restore RedundantExtendsListEntry
