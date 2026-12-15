namespace Doka.Graph.Providers.Stress.Tests;

/// <summary>Measures a real large native PostgreSQL graph through the public operation surface.</summary>
[Collection(GraphScalabilityIsolation.Name)]
public sealed partial class ProviderScalabilityTests
{
    private static readonly string[] s_expectedProviderScalability1 = ["neighbor-continued", "neighbor-first"];
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderScalabilityTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Selects only actual PostgreSQL profiles for exact native plan diagnostics.</summary>
    public static TheoryData<string> ExplainTargets
    {
        get
        {
            var targets = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the available PostgreSQL cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index].IsPostgres)
                {
                    targets.Add(selected[index].Alias);
                }
            }

            return targets;
        }
    }

    /// <summary>Uses the selected PostgreSQL engines and both source representations at growing populations.</summary>
    public static TheoryData<string, bool, int> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, int>();
            var targets = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection while expanding only PostgreSQL workload cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (!targets[index].IsPostgres)
                {
                    continue;
                }

                cases.Add(targets[index].Alias, false, 10_000);
                cases.Add(targets[index].Alias, true, 10_000);
                cases.Add(targets[index].Alias, false, 100_000);
                cases.Add(targets[index].Alias, true, 100_000);
            }

            return cases;
        }
    }

    /// <summary>Reads only fixed fixture catalog statements on the same native diagnostic transaction.</summary>
    private static async Task<IReadOnlyList<string[]>> CatalogRowsAsync(
        DbContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        List<string[]> rows = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new string[reader.FieldCount];

            for (var index = 0; index < row.Length; index++)
            {
                row[index] = reader.GetString(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static Dictionary<string, long> Snapshot(
        ProviderNativeCommandProbe native
    )
    {
        var sample = native.Capture();

        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["Starts"] = sample.Starts,
            ["Stops"] = sample.Stops ?? throw new InvalidOperationException("PostgreSQL completion metric is absent."),
            ["Failures"] = sample.Failures
                ?? throw new InvalidOperationException("PostgreSQL failure metric is absent."),
            ["BytesRead"] =
                sample.ProtocolBytesRead
                ?? throw new InvalidOperationException("PostgreSQL read-byte metric is absent."),
            ["BytesWritten"] = sample.ProtocolBytesWritten
                ?? throw new InvalidOperationException("PostgreSQL written-byte metric is absent."),
        };
    }

    /// <summary>Retains only the failed artificial-fixture command, without parameters or connection data.</summary>
    private sealed class FailedCommandCapture : DbCommandInterceptor
    {
        internal string? LastSql { get; private set; }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            LastSql = command.CommandText;

            return Task.CompletedTask;
        }
    }

    private sealed class ScaleContext : DbContext
    {
        public ScaleContext(
            DbContextOptions<ScaleContext> options,
            bool adjacency
        ) : base(options)
        {
            Adjacency = adjacency;
        }

        internal bool Adjacency { get; }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphScalabilityWorkload.Configure(model, Adjacency);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScaleModelKey : IModelCacheKeyFactory
    {
        public object Create(
            DbContext context,
            bool designTime
        ) => context is ScaleContext scale
            ? (context.GetType(), scale.Adjacency, designTime)
            : (context.GetType(), designTime);
    }
}
