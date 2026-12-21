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
}
