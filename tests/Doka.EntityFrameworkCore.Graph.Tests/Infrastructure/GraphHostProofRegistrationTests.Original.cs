namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_InvalidFactoryResults_DoNotGainAnOriginalServiceIdentity(
        bool returnsNull
    )
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();

        // WHY: The factory must be a delegate value so the cast below can erase its nullable annotation.
        // ReSharper disable once ConvertToLocalFunction
        Func<IServiceProvider, object?> invalidFactory = _ => returnsNull
            ? null
            : new object();

        // WHY: Erase nullable annotations only at this deliberately malformed external DI boundary.
        // The product must reject the actual factory result without invoking it during installation.
        services.Add(
            ServiceDescriptor.Scoped(
                typeof(ICommandBatchPreparer),
                (Func<IServiceProvider, object>)invalidFactory));

        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        // Act
        var error = Record.Exception(() =>

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(scope.ServiceProvider));

        // Assert
        Assert.NotNull(error);

        if (returnsNull)
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.IsType<InvalidCastException>(error);
        }
    }
}
