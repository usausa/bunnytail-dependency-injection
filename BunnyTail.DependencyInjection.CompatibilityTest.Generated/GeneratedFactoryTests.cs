namespace BunnyTail.DependencyInjection.CompatibilityTest.Generated;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Specification;
using Microsoft.Extensions.DependencyInjection.Specification.Fakes;

public sealed class GeneratedFactoryTests
{
    private static ServiceCollection CreateKeyedServices()
    {
        var services = new ServiceCollection();
        services.AddKeyedTransient<KeyedDependencyInjectionSpecificationTests.AnotherSimpleService>("key");
        services.AddKeyedTransient<KeyedDependencyInjectionSpecificationTests.NonKeyedServiceProvider>("key");
        services.AddKeyedTransient<KeyedDependencyInjectionSpecificationTests.OtherService>("key");
        services.AddKeyedTransient<KeyedDependencyInjectionSpecificationTests.SimpleParentWithDynamicKeyedService>("key");
        services.AddKeyedTransient<KeyedDependencyInjectionSpecificationTests.SimpleService>("key");
        return services;
    }

    [Theory]
    [InlineData(typeof(FakeService))]
    [InlineData(typeof(FakeOneMultipleService))]
    [InlineData(typeof(ClassWithServiceProvider))]
    [InlineData(typeof(FakeOpenGenericService<PocoClass>))]
    [InlineData(typeof(ConstrainedFakeOpenGenericService<PocoClass>))]
    public void SpecificationServiceUsesGeneratedFactory(Type type)
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(PocoClass), typeof(PocoClass), ServiceLifetime.Transient));
        services.Add(new ServiceDescriptor(type, type, ServiceLifetime.Transient));
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.All(provider.CreateFactoryReport(), static x => Assert.Equal(ServiceFactoryStatus.Generated, x.Status));
    }

    [Fact]
    public void KeyedSpecificationServiceUsesGeneratedFactory()
    {
        // Arrange
        using var provider = CreateKeyedServices().BuildGeneratedServiceProvider();

        // Act
        var entry = Assert.Single(provider.CreateFactoryReport(), static x => x.ServiceType == typeof(KeyedDependencyInjectionSpecificationTests.SimpleService));

        // Assert
        Assert.Equal(ServiceFactoryStatus.Generated, entry.Status);
    }
}
