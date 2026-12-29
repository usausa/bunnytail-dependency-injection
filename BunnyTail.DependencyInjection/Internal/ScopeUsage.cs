namespace BunnyTail.DependencyInjection.Internal;

internal sealed class ScopeUsage
{
    public Type ScopedType { get; }

    public Type InnerScopedType { get; }

    public Type? SingletonType { get; }

    public ScopeUsage(Type scopedType, Type innerScopedType, Type? singletonType)
    {
        ScopedType = scopedType;
        InnerScopedType = innerScopedType;
        SingletonType = singletonType;
    }

    public void ThrowIfCaptive()
    {
        if (SingletonType is not null)
        {
            throw new InvalidOperationException($"Cannot consume scoped service '{InnerScopedType}' from singleton '{SingletonType}'.");
        }
    }
}
