namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    [Fact]
    public void ApplyServices_NativeConventionServices_AreScopedIdempotentAndPreserveOtherPlugins()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddScoped<IConventionSetPlugin, ForeignConventionPlugin>();
        var extension = NativeExtension();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        ((IDbContextOptionsExtension)extension).ApplyServices(services);

        var plugins = services
            .Where(service => service.ServiceType == typeof(IConventionSetPlugin))
            .ToArray();

        // Assert
        Assert.Equal(3, plugins.Length);
        Assert.All(plugins, service => Assert.Equal(ServiceLifetime.Scoped, service.Lifetime));
        Assert.Single(plugins, service => service.ImplementationType == typeof(ForeignConventionPlugin));
        Assert.Single(plugins, service => service.ImplementationType == typeof(GraphConventionSetPlugin));
        Assert.Single(plugins, service => service.ImplementationType == extension.NativeConventionType);
    }

    [Theory]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Transient)]
    public void ApplyServices_ConflictingNativeConventionLifetime_IsRejected(
        ServiceLifetime lifetime
    )
    {
        // Arrange
        var extension = NativeExtension();
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(IConventionSetPlugin), extension.NativeConventionType!, lifetime));

        // Act
        var capturedError = Record.Exception(() =>
            ((IDbContextOptionsExtension)extension).ApplyServices(services));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(capturedError);

        Assert.Contains("must be scoped", error.Message, StringComparison.Ordinal);
        Assert.Single(services, service => service.ImplementationType == extension.NativeConventionType);
    }
}
