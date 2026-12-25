namespace BunnyTail.DependencyInjection.Internal;

using System.ComponentModel;

using Microsoft.Extensions.DependencyInjection;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ForwardingServiceDescriptor : ServiceDescriptor
{
    public ForwardingServiceDescriptor(Type serviceType, Func<IServiceProvider, object> factory, ServiceLifetime lifetime)
        : base(serviceType, factory, lifetime)
    {
    }

    public ForwardingServiceDescriptor(Type serviceType, object? serviceKey, Func<IServiceProvider, object?, object> factory, ServiceLifetime lifetime)
        : base(serviceType, serviceKey, factory, lifetime)
    {
    }
}
