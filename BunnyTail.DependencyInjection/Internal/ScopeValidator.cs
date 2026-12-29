namespace BunnyTail.DependencyInjection.Internal;

using System.Collections.Concurrent;

using BunnyTail.DependencyInjection.Accessors;

internal sealed class ScopeValidator
{
    private readonly ConcurrentDictionary<ServiceAccessor, ScopeUsage?> usages = new();

    public void Add(ServiceAccessor accessor, Type serviceType, IEnumerable<ServiceAccessor> dependencies)
    {
        if (usages.ContainsKey(accessor))
        {
            return;
        }

        ScopeUsage? usage = null;
        foreach (var dependency in dependencies)
        {
            var candidate = GetUsage(dependency);
            if (candidate?.SingletonType is not null)
            {
                usages.TryAdd(accessor, candidate);
                return;
            }

            usage ??= candidate;
        }

        if (accessor.Cache == ResultCache.Scoped)
        {
            usage = new ScopeUsage(serviceType, usage?.InnerScopedType ?? serviceType, null);
        }
        else if ((accessor.Cache == ResultCache.Root) && (usage is not null))
        {
            usage = new ScopeUsage(usage.ScopedType, usage.InnerScopedType, serviceType);
        }

        usages.TryAdd(accessor, usage);
    }

    public ScopeUsage? GetUsage(ServiceAccessor accessor) => usages.GetValueOrDefault(accessor);

    public ServiceAccessor Wrap(ServiceAccessor accessor, Type serviceType) =>
        GetUsage(accessor) is { } usage ? new ScopeValidationAccessor(accessor, serviceType, usage) : accessor;

    public static ServiceAccessor? Unwrap(ServiceAccessor? accessor) =>
        accessor is ScopeValidationAccessor validation ? validation.Inner : accessor;
}
