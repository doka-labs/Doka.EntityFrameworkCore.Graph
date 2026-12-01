namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void GraphHostProofRegistration_UnusedPoolReset_IsLazyAndDoesNotRequireAContextModelOrConnection()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var reset = scope.ServiceProvider.GetRequiredService<IResettableService>();

        // Act
        var error = Record.Exception(reset.ResetState);

        // Assert
        Assert.Null(error);
        Assert.IsType<GraphHostProofPoolReset>(reset);
    }
}
