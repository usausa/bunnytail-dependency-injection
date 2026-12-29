namespace BunnyTail.DependencyInjection.Accessors;

using BunnyTail.DependencyInjection.Internal;

internal sealed class ScopeValidationAccessor : ServiceAccessor
{
    private readonly Type serviceType;

    private readonly ScopeUsage usage;

    public ServiceAccessor Inner { get; }

    public ScopeValidationAccessor(ServiceAccessor inner, Type serviceType, ScopeUsage usage)
        : base(ResultCache.None, -1, trackDisposable: false)
    {
        Inner = inner;
        this.serviceType = serviceType;
        this.usage = usage;
    }

    public override object? GetValue(ServiceProviderScope scope)
    {
        usage.ThrowIfCaptive();

        if (scope.IsRootScope)
        {
            throw new InvalidOperationException(serviceType == usage.ScopedType
                ? $"Cannot resolve scoped service '{serviceType}' from root provider."
                : $"Cannot resolve '{serviceType}' from root provider because it requires scoped service '{usage.ScopedType}'.");
        }

        return Inner.GetValue(scope);
    }

    protected override object? Create(ServiceProviderScope scope) => Inner.GetValue(scope);
}
