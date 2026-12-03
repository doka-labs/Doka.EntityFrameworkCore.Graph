namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks read and repair regressions of the shared large-graph model on actual MariaDB and MySQL servers.</summary>
[Collection(GraphScalabilityIsolation.Name)]
public sealed partial class GraphScalabilityTests
{
    private static readonly long[] s_expectedLong1L = [1L];
    private readonly GraphDatabaseFixture _fixture;

    public GraphScalabilityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static void ConfigureOwnerWitness(
        ModelBuilder model
    )
    {
        GraphAdjacencyReadRegressionScenario.Configure(model);
        model
            .Entity<GraphScaleInstance>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphScaleNode>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphOwnerWitnessOriginal>()
            .UseStorageEngine("InnoDB");
    }

    /// <summary>Supplies an explicitly nongenuine reader only for the selected fixture catalog inventory.</summary>
    private sealed class SuppressedIndexInventory : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal bool Observed { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled && command.CommandText.Contains("FROM information_schema.STATISTICS", StringComparison.Ordinal))
            {
                Observed = true;

                return ValueTask.FromResult(
                    InterceptionResult<DbDataReader>.SuppressWithResult(
                        new DataTableReader(new DataTable())));
            }

            return ValueTask.FromResult(result);
        }
    }
}
