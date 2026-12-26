namespace BunnyTail.DependencyInjection.Internal;

using System.ComponentModel;

using Microsoft.Extensions.DependencyInjection;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ForwardingServiceDescriptor : ServiceDescriptor
{
    public Type TargetType { get; }

    public ForwardingServiceDescriptor(Type serviceType, Func<IServiceProvider, object> factory, ServiceLifetime lifetime, Type targetType)
        : base(serviceType, factory, lifetime)
    {
        TargetType = targetType;
    }

    public ForwardingServiceDescriptor(Type serviceType, object? serviceKey, Func<IServiceProvider, object?, object> factory, ServiceLifetime lifetime, Type targetType)
        : base(serviceType, serviceKey, factory, lifetime)
    {
        TargetType = targetType;
    }
}
