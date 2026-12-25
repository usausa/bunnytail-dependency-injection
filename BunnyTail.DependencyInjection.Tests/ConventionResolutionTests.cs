namespace BunnyTail.DependencyInjection.Tests;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Tests.Components;

using Microsoft.Extensions.DependencyInjection;

public sealed class ConventionResolutionTests
{
    private static GeneratedServiceProvider CreateProvider() =>
        new ServiceCollection().AddConventionServices().BuildGeneratedServiceProvider();

    [Fact]
    public void SelfRegistrationWhenNoInterface()
    {
        // Arrange
        using var provider = CreateProvider();

        // Act & Assert
        Assert.NotNull(provider.GetService<EchoService>());
    }

    [Fact]
    public void InterfaceRegistrationWhenSingleInterface()
    {
        // Arrange
        using var provider = CreateProvider();

        // Act
        var self = provider.GetRequiredService<BarService>();

        // Assert: the implementation is always registered, the interface is delegated to it
        Assert.Same(self, provider.GetRequiredService<IBarService>());
    }

    [Fact]
    public void ForwardingRegistrationWhenMultipleInterfaces()
    {
        // Arrange
        using var provider = CreateProvider();

        // Act
        var self = provider.GetRequiredService<MixedService>();

        // Assert
        Assert.Same(self, provider.GetRequiredService<IMixed1>());
        Assert.Same(self, provider.GetRequiredService<IMixed2>());
    }

    [Fact]
    public void MultipleRegistrationMethodsOnSameClass()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddConventionServices()
            .AddConventionRepositories()
            .BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.NotNull(provider.GetService<EchoService>());
        Assert.NotNull(provider.GetService<SampleRepository>());
    }

    public interface IConventionJob;

    public sealed class SharedConventionJob;

    public sealed class ScopedConventionJob : IConventionJob;

    [Fact]
    public void LaterAttributeChangesLifetimeOfMatchedClassAndForwardedInterface()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddConventionJobs()
            .BuildGeneratedServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        // Act
        var job = first.ServiceProvider.GetRequiredService<IConventionJob>();

        // Assert
        Assert.Same(first.ServiceProvider.GetRequiredService<ScopedConventionJob>(), job);
        Assert.NotSame(second.ServiceProvider.GetRequiredService<IConventionJob>(), job);
        Assert.Single(first.ServiceProvider.GetServices<ScopedConventionJob>());
        Assert.Same(first.ServiceProvider.GetRequiredService<SharedConventionJob>(), second.ServiceProvider.GetRequiredService<SharedConventionJob>());
    }

    [Fact]
    public void NonPublicRegistrationMethodIsGenerated()
    {
        // Arrange
        using var provider = new ServiceCollection()
            .AddConventionGadgetsThroughWrapper()
            .BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.NotNull(provider.GetService<SampleGadget>());
    }

    [Fact]
    public void IgnoredInterfaceIsNotRegistered()
    {
        // Arrange
        using var provider = CreateProvider();

        // Act & Assert
        Assert.NotNull(provider.GetService<IgnoredMarkerService>());
        Assert.Null(provider.GetService<IIgnoredMarker>());
        Assert.Null(provider.GetService<IOtherIgnoredMarker>());
    }
}
