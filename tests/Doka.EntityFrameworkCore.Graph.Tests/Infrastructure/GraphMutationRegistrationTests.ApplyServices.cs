namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    [Theory]
    [InlineData(typeof(MutationForwardingExecutor))]
    [InlineData(typeof(GenericExecutor<int>))]
    public void ApplyServices_RepeatedApplication_KeepsOneExactScopedImplementation(
        Type type
    )
    {
        // Arrange
        var extension = Extension(type);
        IServiceCollection services = new ServiceCollection();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var selected = first.ServiceProvider.GetRequiredService<GraphMutationExecutor>();
        var repeated = first.ServiceProvider.GetRequiredService<GraphMutationExecutor>();
        var independent = second.ServiceProvider.GetRequiredService<GraphMutationExecutor>();

        // Assert
        var descriptor = Assert.Single(services, item => item.ServiceType == typeof(GraphMutationExecutor));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(type, descriptor.ImplementationType);
        Assert.Equal(type, selected.GetType());
        Assert.Same(selected, repeated);
        Assert.NotSame(selected, independent);
    }

    [Theory]
    [InlineData("singleton")]
    [InlineData("transient")]
    [InlineData("foreign")]
    [InlineData("factory")]
    [InlineData("instance")]
    [InlineData("duplicate")]
    [InlineData("foreign-first")]
    [InlineData("foreign-last")]
    public void ApplyServices_ConflictingDescriptors_AreRejectedBeforeTheExecutorTryAdd(
        string kind
    )
    {
        // Arrange
        var extension = Extension(typeof(MutationForwardingExecutor));
        IServiceCollection services = new ServiceCollection();
        var factoryCalls = 0;
        var descriptor = kind switch
        {
            "singleton" => ServiceDescriptor.Singleton<GraphMutationExecutor, MutationForwardingExecutor>(),
            "transient" => ServiceDescriptor.Transient<GraphMutationExecutor, MutationForwardingExecutor>(),
            "foreign" or "foreign-first" => ServiceDescriptor.Scoped<GraphMutationExecutor, GenericExecutor<int>>(),
            "factory" => ServiceDescriptor.Scoped<GraphMutationExecutor>(_ =>
            {
                factoryCalls++;

                return new MutationForwardingExecutor();
            }),
            "instance" => ServiceDescriptor.Singleton<GraphMutationExecutor>(new MutationForwardingExecutor()),
            _ => ServiceDescriptor.Scoped<GraphMutationExecutor, MutationForwardingExecutor>(),
        };

        services.Add(descriptor);

        if (kind is "duplicate" or "foreign-first")
        {
            services.Add(ServiceDescriptor.Scoped<GraphMutationExecutor, MutationForwardingExecutor>());
        }
        else if (kind is "foreign-last")
        {
            services.Add(ServiceDescriptor.Scoped<GraphMutationExecutor, GenericExecutor<int>>());
        }

        var before = services
            .Where(item => item.ServiceType == typeof(GraphMutationExecutor))
            .ToArray();

        // Act
        var error = Record.Exception(() => ((IDbContextOptionsExtension)extension).ApplyServices(services));

        // Assert
        Assert.Contains(
            "matching scoped executor",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(before, services.Where(item => item.ServiceType == typeof(GraphMutationExecutor)));
        Assert.Equal(0, factoryCalls);
    }

    [Fact]
    public void ApplyServices_AnExistingExactDescriptor_IsPreservedInsteadOfReplaced()
    {
        // Arrange
        var extension = Extension(typeof(MutationForwardingExecutor));
        IServiceCollection services = new ServiceCollection();
        var descriptor = ServiceDescriptor.Scoped<GraphMutationExecutor, MutationForwardingExecutor>();
        services.Add(descriptor);

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);

        // Assert
        Assert.Same(descriptor, Assert.Single(services, item => item.ServiceType == typeof(GraphMutationExecutor)));
    }

    [Fact]
    public void ApplyServices_OmittedSelection_RegistersNoMutationRoute()
    {
        // Arrange
        var extension = Extension(null);
        IServiceCollection services = new ServiceCollection();
        var debug = new Dictionary<string, string>();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        extension.Info.PopulateDebugInfo(debug);

        // Assert
        Assert.Null(extension.MutationExecutorType);
        Assert.DoesNotContain(services, item => item.ServiceType == typeof(GraphMutationExecutor));
        Assert.Equal("none", debug["Doka:Graph:MutationExecutor"]);
    }
}
