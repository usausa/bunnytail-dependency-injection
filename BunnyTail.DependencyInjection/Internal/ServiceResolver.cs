namespace BunnyTail.DependencyInjection.Internal;

using System.ComponentModel;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class ServiceResolver
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Resolve(IServiceProvider provider, Type serviceType) =>
        provider is ServiceProviderScope scope ? scope.GetRequiredService(serviceType) : provider.GetRequiredService(serviceType);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Resolve(IServiceProvider provider, Type serviceType, object? serviceKey) =>
        provider is ServiceProviderScope scope ? scope.GetRequiredKeyedService(serviceType, serviceKey) : provider.GetRequiredKeyedService(serviceType, serviceKey);
}
