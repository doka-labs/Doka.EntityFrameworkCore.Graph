namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [InlineData("preparer")]
    [InlineData("executor")]
    [InlineData("logger")]
    public void Original_ASelfResolvingOriginalFactory_IsRejectedBeforeAWrapperCanCacheItself(
        string service
    )
    {
        // Arrange
        IServiceCollection registrations = new ServiceCollection();
        var contract = service switch
        {
            "preparer" => typeof(ICommandBatchPreparer),
            "executor" => typeof(IBatchExecutor),
            _ => typeof(IRelationalCommandDiagnosticsLogger),
        };

        registrations.Add(ServiceDescriptor.Scoped(contract, provider => provider.GetRequiredService(contract)));
        var requests = 0;
        registrations.AddScoped<ICurrentDbContext>(_ =>
        {
            requests++;

            throw new InvalidOperationException("Original resolution must not request a context.");
        });

        new MySqlGraphHostProofRegistration().ApplyServices(registrations);
        using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        object? returned = null;

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Resolve only the proposed original. Calling its forwarding methods would make
            // the unfixed regression unsafe instead of producing a controlled failing assertion.
            returned = service switch
            {
                "preparer" => GraphHostProofServiceRegistration

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .Original<ICommandBatchPreparer>(scope.ServiceProvider),
                "executor" => GraphHostProofServiceRegistration

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .Original<IBatchExecutor>(scope.ServiceProvider),
                _ => GraphHostProofServiceRegistration

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .Original<IRelationalCommandDiagnosticsLogger>(scope.ServiceProvider),
            };
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
        Assert.Null(returned);
        Assert.Equal(0, requests);
    }
}
