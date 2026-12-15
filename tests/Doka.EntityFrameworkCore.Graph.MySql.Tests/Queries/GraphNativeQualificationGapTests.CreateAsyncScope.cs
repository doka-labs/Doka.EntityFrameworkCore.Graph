namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeQualificationGapTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsyncScope_PooledFilteredRentals_ReuseTheModelAndQueryShapeWithCurrentTenantAndFlagValues(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = CreateContext(database))
        {
            await SeedTenantsAsync(setup, cancellationToken);
        }

        var services = new ServiceCollection();

        // WHY: The local provider and all pooled rentals are disposed before the enclosing database.
        // ReSharper disable once AccessToDisposedClosure
        services.AddDbContextPool<QualificationContext>(options => database.ConfigureOptions(options, false, true), 1);
        await using var provider = services.BuildServiceProvider();
        long[] tenants = [1, 2, 1];
        var flags = new[] { false, false, true };
        List<RentalObservation> rentals = [];

        // Act
        for (var index = 0; index < tenants.Length; index++)
        {
            await using var lease = provider.CreateAsyncScope();
            var context = lease.ServiceProvider.GetRequiredService<QualificationContext>();
            context.TenantId = tenants[index];
            context.IncludeDisabled = flags[index];
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var graph = context
                .Graph<TenantGraph>()
                .InGraph(7)
                .Structural();

            var start = tenants[index] == 1
                ? 1L
                : 3L;

            var other = tenants[index] == 1
                ? 3L
                : 1L;

            using var observation = database.Probe.Observe();
            var visible = await graph.ContainsNodeAsync(start, cancellationToken);
            var existenceSql = database.Probe.Commands.Last(command => command.Sql.Contains(
                    "`GapTenantNodes`",
                    StringComparison.Ordinal))
                .Sql;

            var answer = await graph.CanReachAsync(start, start + 1, cancellationToken);
            var hidden = await graph.ContainsNodeAsync(other, cancellationToken);
            rentals.Add(
                new RentalObservation(
                    context,
                    context.ContextId,
                    context.Model,
                    visible,
                    hidden,
                    answer,
                    existenceSql,

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    database.Probe.Commands.ToArray(),
                    database.Probe.OpenReaders,
                    ReferenceEquals(transaction, context.Database.CurrentTransaction)));
        }

        // Assert
        Assert.Equal(s_expectedBoolFalseTrueTrue, rentals.Select(rental => rental.Answer));
        Assert.Same(rentals[0].Context, rentals[1].Context);
        Assert.Same(rentals[1].Context, rentals[2].Context);
        Assert.Same(rentals[0].Model, rentals[1].Model);
        Assert.Same(rentals[1].Model, rentals[2].Model);
        Assert.NotEqual(rentals[0].Rental, rentals[1].Rental);
        Assert.NotEqual(rentals[1].Rental, rentals[2].Rental);
        Assert.Equal(rentals[0].ExistenceSql, rentals[1].ExistenceSql);
        Assert.Equal(rentals[1].ExistenceSql, rentals[2].ExistenceSql);

        for (var index = 0; index < rentals.Count; index++)
        {
            var rental = rentals[index];
            Assert.True(rental.Visible);
            Assert.False(rental.Hidden);
            Assert.True(rental.SameTransaction);
            Assert.Equal(0, rental.OpenReaders);
            Assert.Contains(
                rental.Commands,
                command => command.Parameters.Any(parameter
                    => parameter.Name.Contains("TenantId", StringComparison.Ordinal)
                    && Equals(parameter.Value, tenants[index])));

            Assert.Contains(
                rental.Commands,
                command => command.Parameters.Any(parameter
                    => parameter.Name.Contains("IncludeDisabled", StringComparison.Ordinal)
                    && Equals(parameter.Value, flags[index])));
        }
    }
}
