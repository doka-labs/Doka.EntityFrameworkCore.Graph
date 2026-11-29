namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationDatabase
{
    /// <summary>Installs the actual host baseline and its dependency-ordered data.</summary>
    /// <param name="cancellationToken">Cancels scaffolding, migration execution, and seeding.</param>
    /// <returns>The applied host migration chain.</returns>
    public async Task<GraphMigrationChain> PreparePopulatedBaselineAsync(
        CancellationToken cancellationToken
    )
    {
        var baseline = await ScaffoldAsync(GraphMigrationStage.Baseline, "Baseline", null, cancellationToken);
        await MigrateAsync(baseline, cancellationToken);
        await SeedAsync(cancellationToken);

        return baseline;
    }

    /// <summary>Applies host-owned SQLite principal keys before their dependent Graph constraints.</summary>
    /// <param name="preceding">The preceding applied migration chain.</param>
    /// <param name="cancellationToken">Cancels actual scaffolding and migration execution.</param>
    /// <returns>The applied preparation, or the unchanged chain when preparation is unnecessary.</returns>
    public async Task<GraphMigrationChain> PrepareHostParentKeysAsync(
        GraphMigrationChain preceding,
        CancellationToken cancellationToken
    )
    {
        if (Target is not ("sqlite" or "sqlite-memory")
            || preceding.Stage is not GraphMigrationStage.Baseline)
        {
            return preceding;
        }

        var prepared = await ScaffoldAsync(
            GraphMigrationStage.PreparedParents,
            "PrepareHostParentKeys",
            preceding,
            cancellationToken);

        await MigrateAsync(prepared, cancellationToken);

        return prepared;
    }

    /// <summary>Scaffolds Graph against the same host-key preparation for ordinary and optional executors.</summary>
    /// <param name="baseline">The applied host migration chain.</param>
    /// <param name="cancellationToken">Cancels host preparation and Graph scaffolding.</param>
    /// <returns>The unapplied Graph migration and its real preceding history.</returns>
    public async Task<GraphMigrationChain> ScaffoldGraphUpgradeAsync(
        GraphMigrationChain baseline,
        CancellationToken cancellationToken
    )
    {
        var parents = await PrepareHostParentKeysAsync(baseline, cancellationToken);
        var stage = Target is "sqlite" or "sqlite-memory"
            ? GraphMigrationStage.CurrentOnPreparedParents
            : GraphMigrationStage.Current;

        return await ScaffoldAsync(stage, "AddGraph", parents, cancellationToken);
    }

    /// <summary>Scaffolds and applies the complete Graph upgrade through the configured actual migrator.</summary>
    /// <param name="baseline">The applied host migration chain.</param>
    /// <param name="cancellationToken">Cancels preparation and actual migration execution.</param>
    /// <returns>The applied Graph migration chain.</returns>
    public async Task<GraphMigrationChain> PrepareGraphUpgradeAsync(
        GraphMigrationChain baseline,
        CancellationToken cancellationToken
    )
    {
        var upgraded = await ScaffoldGraphUpgradeAsync(baseline, cancellationToken);

        await MigrateAsync(upgraded, cancellationToken);

        return upgraded;
    }

    /// <summary>Populates actual adjacency through public rebuild and reads the seeded relationship.</summary>
    /// <param name="chain">The applied Graph migration chain.</param>
    /// <param name="cancellationToken">Cancels public Graph operations and the owned transaction.</param>
    /// <returns>The number of reached seeded target nodes.</returns>
    public Task<long> RebuildGraphAndReadAsync(
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    ) => ReadGraphAsync(chain, rebuild: true, cancellationToken);

    /// <summary>Reads the public seeded relationship without requiring optional adjacency storage.</summary>
    /// <param name="chain">The applied Graph migration chain.</param>
    /// <param name="cancellationToken">Cancels public Graph reads and the owned transaction.</param>
    /// <returns>The number of reached seeded target nodes.</returns>
    public Task<long> ReadGraphTargetCountAsync(
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    ) => ReadGraphAsync(chain, rebuild: false, cancellationToken);

    private async Task<long> ReadGraphAsync(
        GraphMigrationChain chain,
        bool rebuild,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(chain.Stage, chain.Assembly);
        var isolation = GraphMigrationTargets.IsMySql(Target)
            ? IsolationLevel.RepeatableRead
            : IsolationLevel.Serializable;

        await using var transaction = await context.Database.BeginTransactionAsync(isolation, cancellationToken);
        var graph = context
            .Graph<GraphMigrationAccess>()
            .InGraph(1L);

        if (rebuild)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var count = await graph
            .Structural()
            .ReachableFrom(10L)
            .Where(node => node.Key == 20L)
            .LongCountAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return count;
    }

    /// <summary>Reads actual private adjacency populations from the applied mapping.</summary>
    /// <param name="chain">The applied Graph migration chain.</param>
    /// <param name="cancellationToken">Cancels actual private table reads.</param>
    /// <returns>Sorted private-table counts, including empty tables.</returns>
    public async Task<(string Table, long Count)[]> ReadDerivedCountsAsync(
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(chain.Stage, chain.Assembly);
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        var tables = model.Tables.Where(table => table.Name.StartsWith("MigrationAdjacency", StringComparison.Ordinal));
        var rows = new List<(string Table, long Count)>();
        var sql = context.GetService<ISqlGenerationHelper>();
        await context.Database.OpenConnectionAsync(cancellationToken);

        foreach (var table in tables)
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;

            // WHY: The actual model supplies provider-delimited identifiers. Counts distinguish populated
            // derived state from an empty-schema retirement that cannot exercise the private FK cycle.
            command.CommandText = $"SELECT COUNT(*) FROM {sql.DelimitIdentifier(table.Name, table.Schema)}";
            var count = await command.ExecuteScalarAsync(cancellationToken);
            rows.Add((table.Name, Convert.ToInt64(count, CultureInfo.InvariantCulture)));
        }

        return rows
            .OrderBy(row => row.Table, StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Captures every actual private Graph value for precise failed-migration state comparisons.</summary>
    /// <param name="chain">The applied Graph migration chain.</param>
    /// <param name="cancellationToken">Cancels actual private table reads.</param>
    /// <returns>Sorted, length-prefixed row signatures without hash or delimiter ambiguity.</returns>
    public async Task<string[]> ReadPrivateRowsAsync(
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(chain.Stage, chain.Assembly);
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        // WHY: The fixture owns exactly three Host tables. Capture every other mapped table so proof,
        // workset and adjacency values remain covered together without a private-table naming whitelist.
        var tables = model.Tables.Where(table => table.Name is not
            ("MigrationInstances" or "MigrationNodes" or "MigrationEdges"));

        var rows = new List<string>();
        var sql = context.GetService<ISqlGenerationHelper>();
        await context.Database.OpenConnectionAsync(cancellationToken);

        foreach (var table in tables)
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;

            // WHY: Read every physical column from model-owned tables. Before/after equality must catch
            // changed private values as well as missing rows, without relying on a count or hash alone.
            command.CommandText = $"SELECT * FROM {sql.DelimitIdentifier(table.Name, table.Schema)}";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new StringBuilder();
                row
                    .Append(table.Name.Length)
                    .Append(':')
                    .Append(table.Name);

                // WHY: A reader exposes ordinal fields; retain every value's actual position and null/type tag.
                for (var ordinal = 0; ordinal < reader.FieldCount; ordinal++)
                {
                    var value = reader.GetValue(ordinal);
                    var text = value switch
                    {
                        DBNull => "null",
                        byte[] bytes => "bytes:" + Convert.ToHexString(bytes),
                        DateTime instant => "datetime:" + instant.ToString("O", CultureInfo.InvariantCulture),
                        DateTimeOffset instant => "offset:" + instant.ToString("O", CultureInfo.InvariantCulture),
                        _ => value.GetType()
                                .FullName
                            + ":"
                            + Convert.ToString(value, CultureInfo.InvariantCulture),
                    };

                    row
                        .Append('|')
                        .Append(text.Length)
                        .Append(':')
                        .Append(text);
                }

                rows.Add(row.ToString());
            }
        }

        return rows
            .Order(StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
