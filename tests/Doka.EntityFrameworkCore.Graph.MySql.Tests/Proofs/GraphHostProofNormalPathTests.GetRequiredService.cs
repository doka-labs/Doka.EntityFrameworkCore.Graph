namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Fact]
    public void GetRequiredService_RelationalDiWithoutANativeProvider_PreservesARealNullHostCommandAggregate()
    {
        // Arrange
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddScoped<IDbContextOptions>(_ => new DbContextOptionsBuilder().Options);
        new EntityFrameworkRelationalServicesBuilder(registrations).TryAddCoreServices();
        var original = registrations.Single(item => !item.IsKeyedService
            && item.ServiceType == typeof(IInterceptors));

        GraphHostProofServiceRegistration.WrapServices(
            registrations,
            typeof(MySqlGraphHostProofRegistration),
            MySqlGraphOperationQualification.ProviderName);

        GraphHostProofServiceRegistration.WrapCommandDiagnostics(
            registrations,
            static services => new MySqlGraphHostProofCommandDiagnostics(services));

        using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        // Act
        var interceptors = scope.ServiceProvider.GetRequiredService<IInterceptors>();
        var aggregate = interceptors.Aggregate<IDbCommandInterceptor>();
        var logger = scope.ServiceProvider.GetRequiredService<IRelationalCommandDiagnosticsLogger>();

        // Assert
        Assert.Same(
            original,
            registrations.Single(item => !item.IsKeyedService
                && item.ServiceType == typeof(IInterceptors)));

        Assert.Null(aggregate);
        Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(logger);
    }
}
