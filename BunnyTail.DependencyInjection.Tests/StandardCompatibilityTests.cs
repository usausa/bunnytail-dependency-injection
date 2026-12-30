namespace BunnyTail.DependencyInjection.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.RegularExpressions;

using BunnyTail.DependencyInjection;
using BunnyTail.DependencyInjection.Diagnostics;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

using SourceGenerateHelper.Testing;

public sealed class StandardCompatibilityTests
{
    private static string Describe(Func<object?> func)
    {
        try
        {
            return func()?.ToString() ?? "null";
        }
        catch (AggregateException e)
        {
            return $"{e.GetType().Name} {e.InnerExceptions.Count} {e.Message}";
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException)
        {
            return $"{e.GetType().Name} {e.Message}";
        }
    }

    private static string Describe(IServiceProvider provider, Func<IServiceProvider, object?> func) =>
        Describe(() => func(provider));

    private static void AssertSameAsStandard(IServiceCollection services, Func<IServiceProvider, object?> func)
    {
        using var standard = services.BuildServiceProvider();
        using var generated = services.BuildGeneratedServiceProvider();

        Assert.Equal(Describe(standard, func), Describe(generated, func));
    }

    //--------------------------------------------------------------------------------
    // Null from factory
    //--------------------------------------------------------------------------------

    public interface INullDependency;

    public sealed class NullConsumer(INullDependency dependency)
    {
        public INullDependency? Dependency { get; } = dependency;
    }

    public sealed class NullKeyedConsumer([FromKeyedServices("key")] INullDependency dependency)
    {
        public INullDependency? Dependency { get; } = dependency;
    }

    public sealed class NullInheritedKeyConsumer([FromKeyedServices] INullDependency dependency)
    {
        public INullDependency? Dependency { get; } = dependency;
    }

    public readonly record struct ConstructorStruct
    {
        public ConstructorStruct()
        {
            X = 1;
        }

        public int X { get; }
    }

    public sealed class StructDefaultConsumer(ConstructorStruct value = default)
    {
        public ConstructorStruct Value { get; } = value;
    }

    public sealed class NullableEnumDefaultConsumer(DayOfWeek? value = DayOfWeek.Monday)
    {
        public DayOfWeek? Value { get; } = value;
    }

    public sealed class NullValueConsumer(int value)
    {
        public int Value { get; } = value;
    }

    public sealed class NullKeyedValueConsumer([FromKeyedServices("key")] int value)
    {
        public int Value { get; } = value;
    }

    public sealed class NullPropertyConsumer
    {
        [Inject]
        public INullDependency? Dependency { get; set; }

        [Inject(Key = "key")]
        public INullDependency? KeyedDependency { get; set; }
    }

    public interface INullElement
    {
        INullDependency? Dependency { get; }
    }

    public sealed class NullFirstElement(INullDependency dependency) : INullElement
    {
        public INullDependency? Dependency { get; } = dependency;
    }

    public sealed class NullSecondElement(INullDependency dependency, int value) : INullElement
    {
        public INullDependency? Dependency { get; } = dependency;

        public int Value { get; } = value;
    }

    private static void AssertGenerated(GeneratedServiceProvider provider, Type serviceType) =>
        Assert.Equal(ServiceFactoryStatus.Generated, provider.CreateFactoryReport().First(x => x.ServiceType == serviceType).Status);

    [Theory]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void NullFromFactoryIsPassedToGeneratedFactory(ServiceLifetime lifetime)
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(INullDependency), static _ => null!, lifetime));
        services.AddTransient<NullConsumer>();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        AssertGenerated(provider, typeof(NullConsumer));
        Assert.Null(provider.GetRequiredService<NullConsumer>().Dependency);
    }

    [Fact]
    public void NullFromKeyedFactoryIsPassedToGeneratedFactory()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddKeyedTransient<INullDependency>("key", static (_, _) => null!);
        services.AddTransient<NullKeyedConsumer>();
        services.AddKeyedTransient<NullInheritedKeyConsumer>("key");
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        AssertGenerated(provider, typeof(NullKeyedConsumer));
        AssertGenerated(provider, typeof(NullInheritedKeyConsumer));
        Assert.Null(provider.GetRequiredService<NullKeyedConsumer>().Dependency);
        Assert.Null(provider.GetRequiredKeyedService<NullInheritedKeyConsumer>("key").Dependency);
    }

    [Fact]
    public void NullFromFactoryIsDefaultValueForValueTypeParameter()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(int), static _ => null!, ServiceLifetime.Transient));
        services.AddTransient<NullValueConsumer>();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        AssertGenerated(provider, typeof(NullValueConsumer));
        Assert.Equal(0, provider.GetRequiredService<NullValueConsumer>().Value);
    }

    [Fact]
    public void NullFromKeyedFactoryIsDefaultValueForValueTypeParameter()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(int), "key", static (_, _) => null!, ServiceLifetime.Transient));
        services.AddTransient<NullKeyedValueConsumer>();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        AssertGenerated(provider, typeof(NullKeyedValueConsumer));
        Assert.Equal(0, provider.GetRequiredService<NullKeyedValueConsumer>().Value);
    }

    [Fact]
    public void DefaultValueOfStructParameterDoesNotRunConstructor()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<StructDefaultConsumer>();
        using var standard = services.BuildServiceProvider();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.Equal(0, standard.GetRequiredService<StructDefaultConsumer>().Value.X);
        Assert.Equal(0, provider.GetRequiredService<StructDefaultConsumer>().Value.X);
    }

    [Fact]
    public void DefaultValueOfNullableEnumParameterIsPassed()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<NullableEnumDefaultConsumer>();
        using var standard = services.BuildServiceProvider();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.Equal(DayOfWeek.Monday, standard.GetRequiredService<NullableEnumDefaultConsumer>().Value);
        Assert.Equal(DayOfWeek.Monday, provider.GetRequiredService<NullableEnumDefaultConsumer>().Value);
    }

    public sealed class DynamicConsumer(dynamic value, [FromKeyedServices("key")] dynamic keyed, IList<dynamic> values)
    {
        public object Value { get; } = value;

        public object Keyed { get; } = keyed;

        public object Values { get; } = values;
    }

    public sealed class DynamicDefaultConsumer(dynamic? value = null)
    {
        public object? Value { get; } = value;
    }

    public sealed class DynamicPropertyConsumer
    {
        [Inject]
        public dynamic Value { get; set; } = default!;
    }

    [Fact]
    public void DynamicDependencyIsResolvedAsObject()
    {
        // Arrange
        var value = new object();
        var keyed = new object();
        var values = new List<object>();
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton(value);
        services.AddKeyedSingleton("key", keyed);
        services.AddSingleton<IList<object>>(values);
        services.AddTransient<DynamicConsumer>();
        services.AddTransient<DynamicDefaultConsumer>();
        services.AddTransient<DynamicPropertyConsumer>();
        using var standard = services.BuildServiceProvider();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act & Assert
        foreach (var consumer in new[] { standard.GetRequiredService<DynamicConsumer>(), provider.GetRequiredService<DynamicConsumer>() })
        {
            Assert.Same(value, consumer.Value);
            Assert.Same(keyed, consumer.Keyed);
            Assert.Same(values, consumer.Values);
        }

        Assert.Same(value, standard.GetRequiredService<DynamicDefaultConsumer>().Value);
        Assert.Same(value, provider.GetRequiredService<DynamicDefaultConsumer>().Value);
        Assert.Same(value, (object)provider.GetRequiredService<DynamicPropertyConsumer>().Value);
    }

    [Fact]
    public void NullFromFactoryIsPassedToInjectProperty()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<INullDependency>(static _ => null!);
        services.AddKeyedTransient<INullDependency>("key", static (_, _) => null!);
        services.AddTransient<NullPropertyConsumer>();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        var consumer = provider.GetRequiredService<NullPropertyConsumer>();

        // Assert
        AssertGenerated(provider, typeof(NullPropertyConsumer));
        Assert.Null(consumer.Dependency);
        Assert.Null(consumer.KeyedDependency);
    }

    [Fact]
    public void KeyedInjectPropertyThatIsNotRegisteredThrows()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<INullDependency>(static _ => null!);
        services.AddTransient<NullPropertyConsumer>();
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        var exception = Assert.Throws<InvalidOperationException>(provider.GetRequiredService<NullPropertyConsumer>);

        // Assert
        Assert.Contains("service key 'key'", exception.Message, StringComparison.Ordinal);
    }

    private static void AddNullElements(IServiceCollection services)
    {
        services.AddTransient<INullElement, NullFirstElement>();
        services.AddTransient<INullElement, NullSecondElement>();
    }

    [Fact]
    public void NullFromFactoryIsPassedToElementsOfGeneratedEnumerable()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<INullDependency>(static _ => null!);
        services.Add(new ServiceDescriptor(typeof(int), static _ => null!, ServiceLifetime.Transient));
        AddNullElements(services);
        using var provider = services.BuildGeneratedServiceProvider();

        // Act
        var elements = provider.GetServices<INullElement>().ToList();

        // Assert
        Assert.Equal(2, elements.Count);
        Assert.All(elements, static x => Assert.Null(x.Dependency));
        Assert.Equal(0, elements.OfType<NullSecondElement>().Single().Value);
    }

    [Fact]
    public void DependencyThatIsNotRegisteredFailsInGeneratedEnumerable()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        AddNullElements(services);
        using var standard = services.BuildServiceProvider();
        using var generated = services.BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(standard.GetServices<INullElement>);
        Assert.Throws<InvalidOperationException>(generated.GetServices<INullElement>);
    }

    //--------------------------------------------------------------------------------
    // Open generic constraint
    //--------------------------------------------------------------------------------

    public interface IConstrained<out T>
    {
        T? Value => default;
    }

    public sealed class AnyConstrained<T> : IConstrained<T>;

    public sealed class StructConstrained<T> : IConstrained<T>
        where T : struct;

    public sealed class OptionalConstrained(IConstrained<string>? value = null)
    {
        public object? Value { get; } = value;
    }

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    [InlineData(true, "key", "key")]
    [InlineData(true, "*", "key")]
    public void LastOpenGenericThatViolatesConstraintIsSameAsStandard(bool hasFirst, string? registeredKey, string? key)
    {
        // Arrange
        var serviceKey = registeredKey == "*" ? KeyedService.AnyKey : registeredKey;
        IServiceCollection services = new ServiceCollection();
        if (hasFirst)
        {
            services.Add(new ServiceDescriptor(typeof(IConstrained<>), serviceKey, typeof(AnyConstrained<>), ServiceLifetime.Transient));
        }

        services.Add(new ServiceDescriptor(typeof(IConstrained<>), serviceKey, typeof(StructConstrained<>), ServiceLifetime.Transient));

        // Act & Assert
        foreach (var type in new[] { typeof(IConstrained<string>), typeof(IConstrained<int>) })
        {
            AssertSameAsStandard(services, x => ((IKeyedServiceProvider)x).GetKeyedService(type, key));
            AssertSameAsStandard(services, x => x.GetKeyedServices(type, key).Count());
        }

        using var provider = services.BuildGeneratedServiceProvider();
        Assert.Throws<ArgumentException>(() => provider.GetKeyedService<IConstrained<string>>(key));
    }

    [Fact]
    public void OptionalParameterThatViolatesConstraintIsSameAsStandard()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(IConstrained<>), typeof(StructConstrained<>), ServiceLifetime.Transient));
        services.Add(new ServiceDescriptor(typeof(OptionalConstrained), typeof(OptionalConstrained), ServiceLifetime.Transient));

        // Act & Assert
        AssertSameAsStandard(services, static x => x.GetRequiredService<OptionalConstrained>().Value);
    }

    //--------------------------------------------------------------------------------
    // Service key
    //--------------------------------------------------------------------------------

    public sealed class KeyConsumer<T>([ServiceKey] T key)
    {
        public T Key { get; } = key;
    }

    [Theory]
    [InlineData(typeof(string), "key", true)]
    [InlineData(typeof(object), "key", true)]
    [InlineData(typeof(IComparable), "key", false)]
    [InlineData(typeof(int), 1, true)]
    [InlineData(typeof(int?), 1, false)]
    [InlineData(typeof(string), 1, false)]
    public void TypeOfServiceKeyIsSameAsStandard(Type parameterType, object key, bool isResolved)
    {
        // Arrange
        var type = typeof(KeyConsumer<>).MakeGenericType(parameterType);
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(type, key, type, ServiceLifetime.Transient));
        using var standard = services.BuildServiceProvider();
        using var generated = services.BuildGeneratedServiceProvider();

        // Act & Assert
        foreach (var provider in new IKeyedServiceProvider[] { standard, generated })
        {
            if (isResolved)
            {
                Assert.NotNull(provider.GetKeyedService(type, key));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => provider.GetKeyedService(type, key));
            }
        }
    }

    //--------------------------------------------------------------------------------
    // Built-in service
    //--------------------------------------------------------------------------------

    [Fact]
    public void TypeActivatorIsService()
    {
        // Arrange
        using var provider = new ServiceCollection().BuildGeneratedServiceProvider();

        // Act & Assert
        Assert.True(provider.IsService(typeof(ITypeActivator)));
        Assert.True(provider.IsKeyedService(typeof(ITypeActivator), null));
        Assert.False(provider.IsKeyedService(typeof(ITypeActivator), "key"));
    }

    //--------------------------------------------------------------------------------
    // Validation
    //--------------------------------------------------------------------------------

    public sealed class ScopedTarget;

    public sealed class ScopedConsumer(ScopedTarget target)
    {
        public ScopedTarget Target { get; } = target;
    }

    public sealed class ScopedNestedConsumer(ScopedConsumer consumer)
    {
        public ScopedConsumer Consumer { get; } = consumer;
    }

    public sealed class OtherScopedTarget;

    public sealed class ScopedPairConsumer(ScopedTarget target, OtherScopedTarget other)
    {
        public ScopedTarget Target { get; } = target;

        public OtherScopedTarget Other { get; } = other;
    }

    public interface IScopedElement;

    public sealed class FirstScopedElement(ScopedTarget target) : IScopedElement
    {
        public ScopedTarget Target { get; } = target;
    }

    public sealed class SecondScopedElement(ScopedTarget target) : IScopedElement
    {
        public ScopedTarget Target { get; } = target;
    }

    public sealed class ScopedElementConsumer(IEnumerable<IScopedElement> elements)
    {
        public IEnumerable<IScopedElement> Elements { get; } = elements;
    }

    public sealed class ScopedEnumerableConsumer(IEnumerable<ScopedTarget> targets)
    {
        public IEnumerable<ScopedTarget> Targets { get; } = targets;
    }

    public sealed class ScopedPropertyConsumer
    {
        [Inject]
        public ScopedTarget? Target { get; set; }
    }

    public sealed class ScopeFactoryConsumer(IServiceScopeFactory factory)
    {
        public IServiceScopeFactory Factory { get; } = factory;
    }

    public sealed class ManyConstructorConsumer
    {
        public ManyConstructorConsumer()
        {
        }

        public ManyConstructorConsumer(ScopedConsumer consumer, INullDependency dependency)
        {
            _ = consumer;
            _ = dependency;
        }
    }

    private static ServiceDescriptor Descriptor(Type type, ServiceLifetime lifetime) => new(type, type, lifetime);

    public static TheoryData<string, ServiceDescriptor[], Type> ScopeCases { get; } = new()
    {
        { "Scoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped)], typeof(ScopedTarget) },
        { "TransientToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Transient)], typeof(ScopedConsumer) },
        { "TransientToTransientToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Transient), Descriptor(typeof(ScopedNestedConsumer), ServiceLifetime.Transient)], typeof(ScopedNestedConsumer) },
        { "ScopedToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Scoped)], typeof(ScopedConsumer) },
        { "SingletonToScopedToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Scoped), Descriptor(typeof(ScopedNestedConsumer), ServiceLifetime.Singleton)], typeof(ScopedNestedConsumer) },
        { "TransientToScopedToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Scoped), Descriptor(typeof(ScopedNestedConsumer), ServiceLifetime.Transient)], typeof(ScopedNestedConsumer) },
        { "SingletonToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Singleton)], typeof(ScopedConsumer) },
        { "SingletonToSingletonToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Singleton), Descriptor(typeof(ScopedNestedConsumer), ServiceLifetime.Singleton)], typeof(ScopedNestedConsumer) },
        { "TransientToSingletonToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Singleton), Descriptor(typeof(ScopedNestedConsumer), ServiceLifetime.Transient)], typeof(ScopedNestedConsumer) },
        { "SingletonToTransientToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Transient), Descriptor(typeof(ScopedNestedConsumer), ServiceLifetime.Singleton)], typeof(ScopedNestedConsumer) },
        { "Enumerable", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped)], typeof(IEnumerable<ScopedTarget>) },
        { "TransientToEnumerable", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedEnumerableConsumer), ServiceLifetime.Transient)], typeof(ScopedEnumerableConsumer) },
        { "SingletonToEnumerable", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedEnumerableConsumer), ServiceLifetime.Singleton)], typeof(ScopedEnumerableConsumer) },
        { "TransientToScopedPair", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(OtherScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedPairConsumer), ServiceLifetime.Transient)], typeof(ScopedPairConsumer) },
        { "SingletonToScopedPair", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(OtherScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedPairConsumer), ServiceLifetime.Singleton)], typeof(ScopedPairConsumer) },
        { "SingletonFactoryToScoped", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), new ServiceDescriptor(typeof(ScopedConsumer), static x => new ScopedConsumer(x.GetRequiredService<ScopedTarget>()), ServiceLifetime.Singleton)], typeof(ScopedConsumer) },
        { "SingletonToScopeFactory", [Descriptor(typeof(ScopeFactoryConsumer), ServiceLifetime.Singleton)], typeof(ScopeFactoryConsumer) },
        { "SingletonToSingleton", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Singleton), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Singleton)], typeof(ScopedConsumer) },
        { "UnselectedConstructor", [Descriptor(typeof(ScopedTarget), ServiceLifetime.Scoped), Descriptor(typeof(ScopedConsumer), ServiceLifetime.Singleton), Descriptor(typeof(ManyConstructorConsumer), ServiceLifetime.Transient)], typeof(ManyConstructorConsumer) },
        { "NotRegistered", [Descriptor(typeof(ScopedConsumer), ServiceLifetime.Transient)], typeof(ScopedConsumer) }
    };

    [Theory]
    [MemberData(nameof(ScopeCases), DisableDiscoveryEnumeration = true)]
    public void ScopeValidationIsSameAsStandard(string name, ServiceDescriptor[] descriptors, Type serviceType)
    {
        _ = name;

        // Arrange
        IServiceCollection services = new ServiceCollection();
        foreach (var descriptor in descriptors)
        {
            services.Add(descriptor);
        }

        using var standard = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var generated = services.BuildGeneratedServiceProvider(static x => x.ValidateScopes = true);
        using var standardScope = standard.CreateScope();
        using var generatedScope = generated.CreateScope();

        // Act & Assert
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(Describe(standard, x => x.GetService(serviceType)), Describe(generated, x => x.GetService(serviceType)));
            Assert.Equal(Describe(standardScope.ServiceProvider, x => x.GetService(serviceType)), Describe(generatedScope.ServiceProvider, x => x.GetService(serviceType)));
        }
    }

    private static string RemoveScopedType(string value) =>
        Regex.Replace(value, "scoped service '[^']+' from singleton", "scoped service from singleton");

    [Theory]
    [MemberData(nameof(ScopeCases), DisableDiscoveryEnumeration = true)]
    public void BuildValidationIsSameAsStandard(string name, ServiceDescriptor[] descriptors, Type serviceType)
    {
        _ = name;
        _ = serviceType;

        // Arrange
        IServiceCollection services = new ServiceCollection();
        foreach (var descriptor in descriptors)
        {
            services.Add(descriptor);
        }

        foreach (var validateScopes in new[] { true, false })
        {
            // Act
            var expected = Describe(() =>
            {
                using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = validateScopes, ValidateOnBuild = true });
                return "built";
            });
            var actual = Describe(() =>
            {
                using var provider = services.BuildGeneratedServiceProvider(x =>
                {
                    x.ValidateScopes = validateScopes;
                    x.ValidateOnBuild = true;
                });
                return "built";
            });

            // Assert
            Assert.Equal(RemoveScopedType(expected), RemoveScopedType(actual));
        }
    }

    [Fact]
    public void BuildValidationChecksEveryDescriptor()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(object), typeof(ScopedConsumer), ServiceLifetime.Transient));
        services.Add(new ServiceDescriptor(typeof(object), typeof(ScopedTarget), ServiceLifetime.Transient));
        services.Add(new ServiceDescriptor(typeof(IConstrained<>), typeof(AnyConstrained<>), ServiceLifetime.Transient));
        services.Add(new ServiceDescriptor(typeof(IConstrained<>), typeof(StructConstrained<>), ServiceLifetime.Transient));
        services.Add(new ServiceDescriptor(typeof(KeyConsumer<string>), KeyedService.AnyKey, typeof(KeyConsumer<string>), ServiceLifetime.Transient));

        // Act
        var standard = Assert.Throws<AggregateException>(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }));
        var generated = Assert.Throws<AggregateException>(() => services.BuildGeneratedServiceProvider(static x => x.ValidateOnBuild = true));

        // Assert
        Assert.Equal(standard.InnerExceptions.Select(static x => x.Message), generated.InnerExceptions.Select(static x => x.Message));
        Assert.Single(generated.InnerExceptions);
    }

    [Fact]
    public void BuildValidationChecksKeyedInjectProperty()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<INullDependency>(static _ => null!);
        services.AddTransient<NullPropertyConsumer>();

        // Act & Assert
        Assert.Throws<AggregateException>(() => services.BuildGeneratedServiceProvider(static x => x.ValidateOnBuild = true));
    }

    [Fact]
    public void ScopeValidationChecksInjectPropertyAndForwarding()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ScopedTarget>();
        services.AddSingleton<ScopedPropertyConsumer>();
        services.Add(new Internal.ForwardingServiceDescriptor(typeof(object), static x => x.GetRequiredService<ScopedPropertyConsumer>(), ServiceLifetime.Singleton, typeof(ScopedPropertyConsumer)));
        using var provider = services.BuildGeneratedServiceProvider(static x => x.ValidateScopes = true);

        // Act & Assert
        Assert.Contains("Cannot consume scoped service", Assert.Throws<InvalidOperationException>(provider.GetRequiredService<ScopedPropertyConsumer>).Message, StringComparison.Ordinal);
        Assert.Contains("Cannot consume scoped service", Assert.Throws<InvalidOperationException>(provider.GetRequiredService<object>).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ScopeValidationChecksGeneratedEnumerable()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ScopedTarget>();
        services.AddTransient<IScopedElement, FirstScopedElement>();
        services.AddTransient<IScopedElement, SecondScopedElement>();
        services.AddSingleton<ScopedElementConsumer>();
        using var standard = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var generated = services.BuildGeneratedServiceProvider(static x => x.ValidateScopes = true);

        // Act & Assert
        Assert.Equal(Describe(standard, static x => x.GetRequiredService<ScopedElementConsumer>()), Describe(generated, static x => x.GetRequiredService<ScopedElementConsumer>()));
        Assert.Equal(Describe(standard, static x => x.GetServices<IScopedElement>()), Describe(generated, static x => x.GetServices<IScopedElement>()));
    }

    [Fact]
    public void ScopeValidationChecksActivatedType()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ScopedTarget>();
        using var provider = services.BuildGeneratedServiceProvider(static x => x.ValidateScopes = true);
        using var scope = provider.CreateScope();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(provider.Activate<ScopedConsumer>);
        Assert.NotNull(((ServiceProviderScope)scope).Activate<ScopedConsumer>().Target);
        Assert.Contains(provider.CreateFactoryReport(), static x => (x.ServiceType == typeof(ScopedConsumer)) && (x.Status == ServiceFactoryStatus.Generated));
    }

    [Fact]
    public void ScopeValidationKeepsGeneratedFactories()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ScopedTarget>();
        services.AddTransient<ScopedConsumer>();
        services.AddTransient<ScopedNestedConsumer>();
        using var provider = services.BuildGeneratedServiceProvider(static x => x.ValidateScopes = true);

        // Act & Assert
        Assert.All(provider.CreateFactoryReport(), static x => Assert.Equal(ServiceFactoryStatus.Generated, x.Status));
    }

    //--------------------------------------------------------------------------------
    // Other assembly
    //--------------------------------------------------------------------------------

    private static MemoryStream Emit(GeneratorTestResult result)
    {
        var stream = new MemoryStream();
        var emitted = result.OutputCompilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, String.Join(Environment.NewLine, emitted.Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        return stream;
    }

    private static object? RunProgram(params GeneratorTestResult[] results) => RunProgram(false, results);

    private static object? RunProgram(bool isInitializedInOrder, IEnumerable<GeneratorTestResult> results)
    {
        var context = new AssemblyLoadContext(nameof(RunProgram));
        Assembly? assembly = null;
        foreach (var result in results)
        {
            using var stream = Emit(result);
            assembly = context.LoadFromStream(stream);
            if (isInitializedInOrder)
            {
                RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            }
        }

        return assembly!.GetType("Application.Program", throwOnError: true)!.GetMethod("Run")!.Invoke(null, null);
    }

    private const string ReplacementLibrary = """
        using BunnyTail.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection;

        namespace Library;

        public interface ILeaf;

        public sealed class LibraryLeaf : ILeaf;

        public interface INode
        {
            ILeaf Leaf { get; }
        }

        public sealed class Node(ILeaf leaf) : INode
        {
            public ILeaf Leaf { get; } = leaf;
        }

        public sealed class Root(INode node)
        {
            public INode Node { get; } = node;
        }

        public sealed class PropertyRoot
        {
            [Inject]
            public INode Node { get; set; } = default!;
        }

        public interface IElement
        {
            INode Node { get; }
        }

        public sealed class FirstElement(INode node) : IElement
        {
            public INode Node { get; } = node;
        }

        public sealed class SecondElement(INode node) : IElement
        {
            public INode Node { get; } = node;
        }

        public static class Extensions
        {
            public static IServiceCollection AddLibrary(this IServiceCollection services)
            {
                services.AddTransient<ILeaf, LibraryLeaf>();
                services.AddTransient<INode, Node>();
                services.AddTransient<Root>();
                services.AddKeyedTransient<Root>("key");
                services.AddTransient<PropertyRoot>();
                services.AddTransient<IElement, FirstElement>();
                services.AddTransient<IElement, SecondElement>();
                return services;
            }
        }
        """;

    [Theory]
    [InlineData("AddTransient<ILeaf, AppLeaf>().AddTransient<INode, Node>()", "AppLeaf", "RuntimeFallback")]
    [InlineData("AddTransient<ILeaf, AppLeaf>().AddTransient<INode, Node>().AddTransient<FirstElement>().AddTransient<SecondElement>()", "AppLeaf", "RuntimeFallback")]
    [InlineData("AddTransient<INode, Node>()", "LibraryLeaf", "Generated")]
    [InlineData("AddTransient<ILeaf, LibraryLeaf>().AddTransient<INode, Node>()", "LibraryLeaf", "Generated")]
    public void DependencyReplacedByOtherAssemblyIsUsedInNestedExpansion(string registration, string leaf, string status)
    {
        // Arrange
        var library = GeneratorTestHelper.CreateRunner().WithAssemblyName("Library").Run(ReplacementLibrary);
        var application = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Application")
            .WithReference(library.CreateReference())
            .Run(
                $$"""
                using System.Linq;
                using BunnyTail.DependencyInjection;
                using BunnyTail.DependencyInjection.Diagnostics;
                using Library;
                using Microsoft.Extensions.DependencyInjection;

                namespace Application;

                public sealed class AppLeaf : ILeaf;

                public static class Program
                {
                    public static string Run()
                    {
                        using var provider = new ServiceCollection().AddLibrary().{{registration}}.BuildGeneratedServiceProvider();
                        var leaves = new[]
                        {
                            provider.GetRequiredService<INode>().Leaf,
                            provider.GetRequiredService<Root>().Node.Leaf,
                            provider.GetRequiredKeyedService<Root>("key").Node.Leaf,
                            provider.GetRequiredService<PropertyRoot>().Node.Leaf
                        }.Concat(provider.GetServices<IElement>().Select(static x => x.Node.Leaf));
                        return string.Join(",", leaves.Select(static x => x.GetType().Name).Distinct()) + " " +
                            provider.CreateFactoryReport().First(static x => x.ServiceType == typeof(Root)).Status;
                    }
                }
                """);

        // Act
        var result = RunProgram(library, application);
        var libraryFirst = RunProgram(true, [library, application]);

        // Assert
        Assert.Equal($"{leaf} {status}", result);
        Assert.Equal($"{leaf} {status}", libraryFirst);
    }

    //--------------------------------------------------------------------------------
    // Forwarding on standard provider
    //--------------------------------------------------------------------------------

    [Theory]
    [InlineData("Singleton", "True True True 1 True")]
    [InlineData("Scoped", "True True True 1 True")]
    [InlineData("Transient", "False False False 1 True")]
    public void ForwardingWorksOnStandardProvider(string lifetime, string expected)
    {
        // Arrange
        var application = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Application")
            .Run(
                $$"""
                using System;
                using System.Linq;
                using BunnyTail.DependencyInjection;
                using Microsoft.Extensions.DependencyInjection;

                namespace Application;

                public interface IFoo;

                public interface IBar;

                public interface IBazService;

                [{{lifetime}}(WithInterfaces = true)]
                public sealed class Foo : IFoo;

                [{{lifetime}}(Key = "key", WithInterfaces = true)]
                public sealed class Bar : IBar;

                public sealed class BazService : IBazService;

                public static partial class Registrations
                {
                    [ComponentRegistration(Lifetime.{{lifetime}}, "Service$", WithInterfaces = true)]
                    public static partial IServiceCollection AddServices(this IServiceCollection services);
                }

                public static class Program
                {
                    public static string Run()
                    {
                        IServiceCollection services = new ServiceCollection();
                        services.AddGeneratedComponents();
                        services.AddServices();
                        using var standard = services.BuildServiceProvider();
                        using var generated = services.BuildGeneratedServiceProvider();
                        return Show(standard) + "|" + Show(generated);
                    }

                    private static string Show(IServiceProvider provider)
                    {
                        using var scope = provider.CreateScope();
                        var p = scope.ServiceProvider;
                        return string.Join(
                            " ",
                            ReferenceEquals(p.GetRequiredService<IFoo>(), p.GetRequiredService<Foo>()),
                            ReferenceEquals(p.GetRequiredKeyedService<IBar>("key"), p.GetRequiredKeyedService<Bar>("key")),
                            ReferenceEquals(p.GetRequiredService<IBazService>(), p.GetRequiredService<BazService>()),
                            p.GetServices<IFoo>().Count(),
                            p.GetKeyedService<IBar>("other") is null);
                    }
                }
                """);

        // Act
        var result = RunProgram(application);

        // Assert
        Assert.Equal($"{expected}|{expected}", result);
    }

    //--------------------------------------------------------------------------------
    // Type constraint
    //--------------------------------------------------------------------------------

    [Theory]
    [InlineData("public class Arg;", "struct", false, 1)]
    [InlineData("public struct Arg;", "struct", true, 2)]
    [InlineData("public struct Arg;", "class", false, 1)]
    [InlineData("public class Arg;", "class", true, 2)]
    [InlineData("public class Arg(int x) { public int X { get; } = x; }", "new()", false, 1)]
    [InlineData("public abstract class Arg;", "new()", false, 1)]
    [InlineData("public class Arg { internal Arg() { } }", "new()", false, 1)]
    [InlineData("public class Arg;", "new()", true, 2)]
    [InlineData("public struct Arg;", "new()", true, 2)]
    [InlineData("public class Arg;", "IMark", false, 1)]
    [InlineData("public class Arg : IMark;", "IMark", true, 2)]
    [InlineData("public struct Arg : IMark;", "IMark", true, 2)]
    [InlineData("public struct Arg { public string S; }", "unmanaged", false, 2)]
    [InlineData("public struct Arg { public int S; }", "unmanaged", true, 2)]
    [InlineData("public struct Arg;", "Enum", false, 1)]
    [InlineData("public enum Arg;", "Enum", true, 2)]
    [InlineData("public class Arg;", "IComparable<T>", false, 1)]
    [InlineData("public class Arg : IComparable<Arg> { public int CompareTo(Arg? other) => 0; }", "IComparable<T>", true, 2)]
    [InlineData("public class Arg : IBox<string>;", "IBox<T[]>", false, 1)]
    [InlineData("public class Arg : IBox<Arg[]>;", "IBox<T[]>", true, 2)]
    [InlineData("public class Arg : IBox<IBox<Arg>>;", "IBox<IBox<T>>", true, 2)]
    [InlineData("public class Arg : Outer<Arg>.IInner;", "Outer<T>.IInner", true, 2)]
    [InlineData("public class Arg : Outer<string>.IInner;", "Outer<T>.IInner", false, 1)]
    [InlineData("public class Base; public class Arg : Base;", "Base", true, 2)]
    [InlineData("public class Base; public class Arg;", "Base", false, 1)]
    [InlineData("public class Arg : IOut<string>;", "IOut<object>", true, 2)]
    [InlineData("public abstract class Arg { public Arg() { } }", "new()", false, 1)]
    [InlineData("public class Arg { public required int X { get; set; } }", "new()", false, 2)]
    [InlineData("public class Arg { [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public Arg() { } public required int X { get; set; } }", "new()", true, 2)]
    [InlineData("public struct Arg { public required int X { get; set; } }", "new()", false, 2)]
    [InlineData("public struct Arg { [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public Arg() { } public required int X { get; set; } }", "new()", true, 2)]
    [InlineData("public partial class Arg(int x) { public int X { get; } = x; }", "new()", false, 1)]
    [InlineData("public partial struct Arg;", "class, IMark", false, 1)]
    [InlineData("public partial class Arg;", "struct, IMark", false, 1)]
    [InlineData("public class Base; public class Root; public partial class Arg : Root;", "Base", false, 1)]
    [InlineData("public class Base; public class Arg { public static implicit operator Base(Arg value) => new(); }", "Base", false, 1)]
    public void OpenGenericThatViolatesConstraintIsNotGenerated(string declaration, string constraint, bool isGenerated, int count) =>
        AssertConstrainedOpenGeneric(declaration, "Arg", constraint, isGenerated, count);

    [Theory]
    [InlineData("int?", "struct", false)]
    [InlineData("int?", "IComparable", false)]
    [InlineData("int?", "new()", true)]
    public void OpenGenericOfNullableThatViolatesConstraintIsNotGenerated(string argument, string constraint, bool isGenerated) =>
        AssertConstrainedOpenGeneric(string.Empty, argument, constraint, isGenerated, isGenerated ? 2 : 1);

    [Theory]
    [InlineData("partial struct Arg : IMark;", "public partial struct Arg;", "struct, IMark")]
    [InlineData("partial class Arg : IMark;", "public partial class Arg;", "class, IMark")]
    [InlineData("partial class Arg : Base;", "public partial class Arg;", "Base")]
    [InlineData("partial class Middle : IMark;", "public partial class Middle; public class Arg : Middle;", "IMark")]
    [InlineData("public interface IMade;", "public class Arg : IMade;", "IMade")]
    [InlineData("public interface IMade<T>;", "public class Arg : IMade<Arg>;", "IMade<T>")]
    [InlineData("public class Made : IMark;", "public class Arg : Made;", "IMark")]
    public void OpenGenericWhoseConstraintIsSatisfiedByAnotherGeneratorIsGenerated(string generated, string declaration, string constraint)
    {
        // Arrange
        var application = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Application")
            .WithGeneratedSource("namespace Application; " + generated)
            .Run(
                $$"""
                using BunnyTail.DependencyInjection;
                using Microsoft.Extensions.DependencyInjection;

                namespace Application;

                public interface IMark;

                public class Base;

                {{declaration}}

                public interface IOpen<T>;

                public sealed class ConstrainedOpen<T> : IOpen<T>
                    where T : {{constraint}};

                public sealed class Consumer(IOpen<Arg> item)
                {
                    public IOpen<Arg> Item { get; } = item;
                }

                public static class Program
                {
                    public static string Run()
                    {
                        IServiceCollection services = new ServiceCollection();
                        services.AddTransient(typeof(IOpen<>), typeof(ConstrainedOpen<>));
                        services.AddTransient<Consumer>();
                        using var provider = services.BuildGeneratedServiceProvider();
                        return provider.GetRequiredService<Consumer>().Item.GetType().Name;
                    }
                }
                """);

        // Act
        var result = RunProgram(application);

        // Assert
        Assert.Empty(application.Problems);
        Assert.Equal("ConstrainedOpen`1", result);
        Assert.Contains("new global::Application.ConstrainedOpen<", application.GeneratedSource("GeneratedComponents.g.cs"), StringComparison.Ordinal);
    }

    private static void AssertConstrainedOpenGeneric(string declaration, string argument, string constraint, bool isGenerated, int count)
    {
        // Arrange
        var application = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Application")
            .Run(
                $$"""
                #nullable enable
                using System;
                using System.Collections.Generic;
                using System.Linq;
                using BunnyTail.DependencyInjection;
                using Microsoft.Extensions.DependencyInjection;

                namespace Application;

                public interface IMark;

                public interface IBox<T>;

                public interface IOut<out T>;

                public class Outer<T>
                {
                    public interface IInner;
                }

                {{declaration}}

                public interface IOpen<T>;

                public sealed class AnyOpen<T> : IOpen<T>;

                public sealed class ConstrainedOpen<T> : IOpen<T>
                    where T : {{constraint}};

                public sealed class Consumer(IEnumerable<IOpen<{{argument}}>> items)
                {
                    public IEnumerable<IOpen<{{argument}}>> Items { get; } = items;
                }

                public static class Program
                {
                    public static string Run()
                    {
                        IServiceCollection services = new ServiceCollection();
                        services.AddTransient(typeof(IOpen<>), typeof(AnyOpen<>));
                        services.AddTransient(typeof(IOpen<>), typeof(ConstrainedOpen<>));
                        services.AddTransient<Consumer>();
                        using var standard = services.BuildServiceProvider();
                        using var generated = services.BuildGeneratedServiceProvider();
                        return Count(standard.GetRequiredService<Consumer>()) + " " + Count(generated.GetRequiredService<Consumer>());
                    }

                    private static int Count(Consumer consumer) => consumer.Items.Count(IsOpen);

                    private static bool IsOpen(IOpen<{{argument}}> item) => item is not null;
                }
                """);

        // Act
        var result = RunProgram(application);

        // Assert
        Assert.Equal($"{count} {count}", result);
        Assert.Equal(isGenerated, application.GeneratedSource("GeneratedComponents.g.cs").Contains("new global::Application.ConstrainedOpen<", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("struct", false, 1)]
    [InlineData("class", true, 2)]
    public void OpenGenericInOtherAssemblyThatViolatesConstraintIsNotGenerated(string constraint, bool isGenerated, int count)
    {
        // Arrange
        var library = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Library")
            .Run(
                $$"""
                namespace Library;

                public interface IOpen<T>;

                public sealed class AnyOpen<T> : IOpen<T>;

                public sealed class ConstrainedOpen<T> : IOpen<T>
                    where T : {{constraint}};
                """);
        var application = GeneratorTestHelper.CreateRunner()
            .WithAssemblyName("Application")
            .WithReference(library.CreateReference())
            .Run(
                """
                using System.Collections.Generic;
                using System.Linq;
                using BunnyTail.DependencyInjection;
                using Library;
                using Microsoft.Extensions.DependencyInjection;

                namespace Application;

                public class Arg;

                public sealed class Consumer(IOpen<Arg> item)
                {
                    public IOpen<Arg> Item { get; } = item;
                }

                public sealed class Items(IEnumerable<IOpen<Arg>> items)
                {
                    public int Count { get; } = items.Count();
                }

                public static class Program
                {
                    public static string Run()
                    {
                        IServiceCollection services = new ServiceCollection();
                        services.AddTransient(typeof(IOpen<>), typeof(AnyOpen<>));
                        services.AddTransient(typeof(IOpen<>), typeof(ConstrainedOpen<>));
                        services.AddTransient<Items>();
                        using var standard = services.BuildServiceProvider();
                        using var generated = services.BuildGeneratedServiceProvider();
                        return standard.GetRequiredService<Items>().Count + " " + generated.GetRequiredService<Items>().Count;
                    }
                }
                """);

        // Act
        var result = RunProgram(library, application);

        // Assert
        Assert.Equal($"{count} {count}", result);
        Assert.Equal(isGenerated, application.GeneratedSource("GeneratedComponents.g.cs").Contains("new global::Library.ConstrainedOpen<", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("public sealed class Component(Missing.IHidden? value = null) { public object? Value { get; } = value; }")]
    [InlineData("public sealed class Component { [BunnyTail.DependencyInjection.Inject] public Missing.IHidden? Value { get; set; } }")]
    public void RegistrationWhoseAssemblyIsMissingFailsOnlyWhenResolved(string declaration)
    {
        // Arrange
        var missing = new GeneratorTestRunner().WithAssemblyName("Missing").Run("namespace Missing; public interface IHidden;");
        var library = new GeneratorTestRunner()
            .WithAssemblyName("Library")
            .WithReference(typeof(InjectAttribute).Assembly)
            .WithReference(missing.CreateReference())
            .Run("#nullable enable\nnamespace Library; " + declaration);
        var context = new AssemblyLoadContext(nameof(RegistrationWhoseAssemblyIsMissingFailsOnlyWhenResolved));
        using var stream = Emit(library);
        var type = context.LoadFromStream(stream).GetType("Library.Component", true)!;
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<ScopedTarget>();
        services.Add(new ServiceDescriptor(type, type, ServiceLifetime.Transient));

        // Act
        using var provider = services.BuildGeneratedServiceProvider();

        // Assert
        Assert.NotNull(provider.GetService<ScopedTarget>());
        Assert.Throws<FileNotFoundException>(() => provider.GetService(type));
        Assert.Contains(provider.CreateFactoryReport(), x => (x.ServiceType == type) && (x.Status == ServiceFactoryStatus.Unresolvable));
    }
}
