namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphEntityProjectionSingleRootTests
{
    /// <summary>Retains the isolated provider alias defect without treating it as a Graph query failure.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_OrdinaryEf_ControlRecordsTheNativeMariaDbNavigationAliasDefect(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken, overlappingClaim: true);
        await using var context = HostOnly(database);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = OrdinaryQuery(context, projectWithinSource: false);
        _output.WriteLine(query.ToQueryString());
        using var observation = database.Probe.Observe();
        List<ProjectedHost>? entities = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            entities = await query.ToListAsync(cancellationToken);
        });

        // Assert
        if (database.Target.IsMariaDb)
        {
            // WHY: This ordinary EF negative control keeps the independently reproduced provider defect visible.
            var native = Assert.IsType<MySqlException>(failure);
            Assert.Equal(1054, native.Number);
            Assert.Contains("HostId", native.Message, StringComparison.Ordinal);
            Assert.Null(entities);
            Assert.Equal(0, database.Probe.HostMaterializations);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                new long[] { 92, 11 },
                Assert
                    .IsType<List<ProjectedHost>>(entities)
                    .Select(entity => entity.Id));

            Assert.Equal(2, database.Probe.HostMaterializations);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
