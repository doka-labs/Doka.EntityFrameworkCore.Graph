namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsyncScope_AReusedPooledLogger_ObservesTheNewRentalsActualEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var connectionString = ConnectionString(database);
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddDbContextPool<PooledRouteContext>(
            options => options.UseMySql(
                connectionString,

                // WHY: All service-provider rentals finish before this test disposes the captured database owner.
                // ReSharper disable once AccessToDisposedClosure
                database.Target.NativeVersion,
                native => native.UseGraphs()),
            poolSize: 1);

        await using var provider = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });

        PooledRouteContext first;
        IRelationalCommandDiagnosticsLogger firstLogger;
        MySqlGraphHostProofAuthority? firstAuthority;
        GraphContextRental previousRental;

        await using (var scope = provider.CreateAsyncScope())
        {
            first = scope.ServiceProvider.GetRequiredService<PooledRouteContext>();
            firstLogger = first.GetService<IRelationalCommandDiagnosticsLogger>();
            previousRental = GraphContextRental.Capture(first, first.Model);
            await using var transaction = await first.Database.BeginTransactionAsync(cancellationToken);
            firstAuthority = MySqlGraphSessionLease.PeekAuthority(first.Database.GetDbConnection());
            await transaction.RollbackAsync(cancellationToken);
        }

        // Act
        await using var nextScope = provider.CreateAsyncScope();
        var next = nextScope.ServiceProvider.GetRequiredService<PooledRouteContext>();
        var nextLogger = next.GetService<IRelationalCommandDiagnosticsLogger>();
        await using var nextTransaction = await next.Database.BeginTransactionAsync(cancellationToken);
        var nextAuthority = MySqlGraphSessionLease.PeekAuthority(next.Database.GetDbConnection());
        var rentalError = Record.Exception(previousRental.Validate);
        var fault = await Record.ExceptionAsync(() => next.Database.ExecuteSqlRawAsync(
            "SELECT dg_missing_normal_path_column",
            cancellationToken));

        var retired = nextAuthority?.IsRetired;
        await nextTransaction.RollbackAsync(cancellationToken);

        // Assert
        var priorAuthority = Assert.IsType<MySqlGraphHostProofAuthority>(firstAuthority);

        Assert.Same(first, next);
        Assert.Same(firstLogger, nextLogger);
        Assert.NotSame(priorAuthority, nextAuthority);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(nextAuthority)
                .ObservedEfBirth);

        Assert.True(priorAuthority.IsRetired);
        Assert.True(retired);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(rentalError)
                .Code);

        Assert.IsType<MySqlException>(fault);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
