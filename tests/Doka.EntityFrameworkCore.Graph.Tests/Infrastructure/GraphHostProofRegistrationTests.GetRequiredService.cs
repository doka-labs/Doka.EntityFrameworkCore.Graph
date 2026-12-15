namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void
        GetRequiredService_NativeObserverAliases_ShareActualScopedInstancesWithoutTransactionCallbackDuplication()
    {
        // Arrange
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        registrations.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        registrations.AddEntityFrameworkDokaMySql();
        var originalResets = new HashSet<ServiceDescriptor>(
            registrations.Where(item => item.ServiceType == typeof(IResettableService)),
            ReferenceEqualityComparer.Instance);

        List<Type> operationalRequests = [];
        ReplaceOperationalDependencies(registrations, operationalRequests);

        var registration = new MySqlGraphHostProofRegistration();
        registration.ApplyServices(registrations);
        registration.ApplyServices(registrations);

        RemovePreexistingResets(registrations, originalResets);
        using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        // Act
        var services = scope.ServiceProvider;
        var transaction = services.GetRequiredService<MySqlGraphHostProofTransactionObserver>();
        var connection = services.GetRequiredService<MySqlGraphHostProofConnectionObserver>();
        var command = services.GetRequiredService<IRelationalCommandDiagnosticsLogger>();
        var interceptors = services
            .GetServices<IInterceptor>()
            .ToArray();

        var state = services.GetRequiredService<GraphHostProofScopeState>();
        var resets = services
            .GetServices<IResettableService>()
            .ToArray();

        var preparer = services.GetRequiredService<ICommandBatchPreparer>();
        var executor = services.GetRequiredService<IBatchExecutor>();

        foreach (var reset in resets)
        {
            reset.ResetState();
        }

        // Assert
        Assert.Single(interceptors, item => ReferenceEquals(item, connection));

        // WHY: The assertion proves that the diagnostics logger is not also registered as an EF interceptor.
        // ReSharper disable once SuspiciousTypeConversion.Global
        Assert.DoesNotContain(interceptors, item => ReferenceEquals(item, command));
        Assert.DoesNotContain(interceptors, item => ReferenceEquals(item, transaction));
        Assert.Single(resets, item => ReferenceEquals(item, transaction));
        Assert.Equal(2, resets.Length);
        Assert.DoesNotContain(resets, item => ReferenceEquals(item, state));
        Assert.Same(
            state,
            Assert.Single(resets.OfType<GraphHostProofPoolReset>())
                .State);

        Assert.Same(
            state,
            Assert.IsType<GraphHostProofCommandBatchPreparer>(preparer)
                .State);

        Assert.Same(
            state,
            Assert.IsType<GraphHostProofBatchExecutor>(executor)
                .State);

        Assert.Same(
            state,
            Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(command)
                .State);

        // WHY: The wrapped diagnostics logger already observes every command, so a second observer would report each
        // one twice. The sort setting only rewrites marked Graph reads; installing twice must register it once.
        Assert.IsType<MySqlGraphExactSortInterceptor>(
            Assert.Single(
                interceptors,
                item => item is IDbCommandInterceptor
                    && item.GetType()
                        .Assembly
                    == typeof(MySqlGraphHostProofCommandDiagnostics).Assembly));

        Assert.Empty(operationalRequests);
    }

    /// <summary>Replaces operational EF services by factories that record and reject any construction.</summary>
    private static void ReplaceOperationalDependencies(
        IServiceCollection registrations,
        List<Type> operationalRequests
    )
    {
        Type[] forbidden =
        [
            typeof(ICurrentDbContext), typeof(IModel), typeof(IRelationalConnection),
            typeof(DbContext), typeof(DbConnection), typeof(IDbContextOptions),
        ];

        foreach (var type in forbidden)
        {
            for (var descriptor = registrations.Count - 1; descriptor >= 0; descriptor--)
            {
                if (!registrations[descriptor].IsKeyedService
                    && registrations[descriptor].ServiceType == type)
                {
                    registrations.RemoveAt(descriptor);
                }
            }

            registrations.Add(
                ServiceDescriptor.Scoped(
                    type,
                    _ =>
                    {
                        operationalRequests.Add(type);

                        throw new InvalidOperationException(
                            "Construction requested an operational dependency: " + type.Name);
                    }));
        }
    }

    private static void RemovePreexistingResets(
        IServiceCollection registrations,
        HashSet<ServiceDescriptor> originalResets
    )
    {
        // WHY: Other provider reset aliases legitimately construct operational EF services. Exclude
        // only those preexisting descriptors; retain the actual newly installed R/N alias factories.
        for (var index = registrations.Count - 1; index >= 0; index--)
        {
            if (originalResets.Contains(registrations[index]))
            {
                registrations.RemoveAt(index);
            }
        }
    }
}
