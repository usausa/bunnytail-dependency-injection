namespace BunnyTail.DependencyInjection.Accessors;

using System.Runtime.CompilerServices;

internal abstract class ServiceAccessor
{
#pragma warning disable SA1401
    public readonly ResultCache Cache;

    public readonly int Slot;
#pragma warning restore SA1401

    private object? rootCached;

    public bool TrackDisposable { get; }

    protected ServiceAccessor(ResultCache cache, int slot, bool trackDisposable)
    {
        Cache = cache;
        Slot = slot;
        TrackDisposable = trackDisposable;
    }

    public virtual object? GetValue(ServiceProviderScope scope)
    {
        if (Cache == ResultCache.None)
        {
            var value = Create(scope);
            if (TrackDisposable)
            {
                scope.CaptureDisposable(value);
            }

            return value;
        }

        if (Cache == ResultCache.Root)
        {
            var cached = rootCached;
            return cached is not null ? ServiceProviderScope.UnwrapSlotValue(cached) : CreateRoot(scope);
        }

        var existing = scope.GetSlot(Slot);
        return existing is not null ? ServiceProviderScope.UnwrapSlotValue(existing) : CreateScoped(scope);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object? CreateRoot(ServiceProviderScope scope)
    {
        var storage = scope.RootScope;
        lock (storage.Sync)
        {
            var cached = rootCached;
            if (cached is not null)
            {
                return ServiceProviderScope.UnwrapSlotValue(cached);
            }

            storage.CheckDisposed();

            var value = Create(storage);
            if (TrackDisposable)
            {
                storage.CaptureDisposableUnderLock(value);
            }

            Volatile.Write(ref rootCached, ServiceProviderScope.WrapSlotValue(value));
            return value;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object? CreateScoped(ServiceProviderScope scope)
    {
        lock (scope.Sync)
        {
            var existing = scope.GetSlot(Slot);
            if (existing is not null)
            {
                return ServiceProviderScope.UnwrapSlotValue(existing);
            }

            scope.CheckDisposed();

            var value = Create(scope);
            if (TrackDisposable)
            {
                scope.CaptureDisposableUnderLock(value);
            }

            scope.SetSlotUnderLock(Slot, value);
            return value;
        }
    }

    protected abstract object? Create(ServiceProviderScope scope);
}
