namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Runs the shared large-graph public workload on actual selected MariaDB and MySQL servers.</summary>
[Collection(GraphScalabilityIsolation.Name)]
public sealed partial class GraphScalabilityTests
{
    private static readonly string[] s_expectedStringNeighborContinuedNeighborFirst =
        ["neighbor-continued", "neighbor-first"];

    private static readonly long[] s_expectedLong1L = [1L];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphScalabilityTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Produces actual native plans independently of the measured scalability workload.</summary>
    public static TheoryData<string, bool> ExplainCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Preserves the same populations and layouts on both database families.</summary>
    public static TheoryData<string, bool, int> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, 10_000);
                cases.Add(targets[index].Alias, true, 10_000);
                cases.Add(targets[index].Alias, false, 100_000);
                cases.Add(targets[index].Alias, true, 100_000);
            }

            return cases;
        }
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

    private static async Task<IReadOnlyDictionary<string, long>> SnapshotAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SHOW SESSION STATUS
        WHERE Variable_name IN
        ('Questions','Com_select','Com_insert','Com_update','Com_delete','Com_stmt_execute',
        'Com_stmt_prepare','Com_stmt_close','Com_create_table','Com_drop_table','Handler_read_key',
        'Handler_read_next','Handler_read_rnd_next','Created_tmp_tables','Created_tmp_disk_tables',
        'Bytes_sent','Bytes_received','Rows_read','Rows_sent')
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0), long.Parse(reader.GetString(1), CultureInfo.InvariantCulture));
        }

        return values;
    }

    /// <summary>Describes completed-stage compiler callbacks without retaining queries or context state.</summary>

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record CompilationStage(
        string StageName,
        long Compilations
    );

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
