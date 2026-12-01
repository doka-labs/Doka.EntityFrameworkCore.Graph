namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void WrapServices_PreservedCustomScopedServices_AreConstructedLazilyAndDisposedOnce()
    {
        // Arrange
        var preparer = new HostProofTestPreparer();
        var executor = new HostProofTestExecutor();
        var preparerCalls = 0;
        var executorCalls = 0;
        var services = new ServiceCollection();
        services.AddScoped<ICommandBatchPreparer>(_ =>
        {
            preparerCalls++;
            return preparer;
        });

        services.AddScoped<IBatchExecutor>(_ =>
        {
            executorCalls++;
            return executor;
        });

        // Act
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        var before = (preparerCalls, executorCalls);
        using (var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            using var scope = provider.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<ICommandBatchPreparer>();
            _ = scope.ServiceProvider.GetRequiredService<IBatchExecutor>();
            _ = scope.ServiceProvider.GetRequiredService<IResettableService>();
            _ = GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(scope.ServiceProvider);
            _ = GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(scope.ServiceProvider);
            _ = GraphHostProofServiceRegistration.Original<IBatchExecutor>(scope.ServiceProvider);
        }

        // Assert
        Assert.Equal((0, 0), before);
        Assert.Equal(1, preparerCalls);
        Assert.Equal(1, executorCalls);
        Assert.Equal(1, preparer.Disposals);
        Assert.Equal(1, executor.Disposals);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("singleton")]
    [InlineData("transient")]
    [InlineData("instance")]
    [InlineData("wrong-type")]
    public void WrapServices_InvalidOriginalDescriptors_RejectWithoutActivation(
        string kind
    )
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();

        if (kind is "instance")
        {
            services.Add(ServiceDescriptor.Singleton<ICommandBatchPreparer>(new HostProofTestPreparer()));
        }
        else if (kind is not "missing")
        {
            services.Add(
                new ServiceDescriptor(
                    typeof(ICommandBatchPreparer),
                    kind is "wrong-type"
                        ? typeof(string)
                        : typeof(HostProofTestPreparer),
                    kind switch
                    {
                        "singleton" => ServiceLifetime.Singleton,
                        "transient" => ServiceLifetime.Transient,
                        _ => ServiceLifetime.Scoped,
                    }));
        }

        if (kind is "duplicate")
        {
            services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        }

        var before = services.ToArray();

        // Act
        var error = Record.Exception(() => GraphHostProofServiceRegistration.WrapServices(
            services,
            typeof(TestRegistration),
            "Test.Provider"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(before, services);
    }

    [Fact]
    public void WrapServices_RepeatedInstallation_RejectsRemovedOrDuplicatedPrivateOriginalDescriptors()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        var original = services.Single(item => item.IsKeyedService
            && item.ServiceType == typeof(ICommandBatchPreparer));

        services.Add(original);

        // Act
        var error = Record.Exception(() => GraphHostProofServiceRegistration.WrapServices(
            services,
            typeof(TestRegistration),
            "Test.Provider"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }
}
