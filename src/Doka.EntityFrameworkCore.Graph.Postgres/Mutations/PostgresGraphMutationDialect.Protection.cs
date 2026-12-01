namespace Doka.EntityFrameworkCore.Graph.Postgres;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Separates shared local lifecycle admission from exclusive maintenance boundaries.</summary>
internal sealed partial class PostgresGraphMutationDialect
{
    internal override Task ProtectLocalDefinitionAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    ) => ProtectLifecycleAsync(lease, definition, graphKey, false, domains, cancellationToken);

    internal override Task ProtectDatabaseImagesAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    ) => ProtectLifecycleAsync(lease, definition, graphKey, true, domains, cancellationToken);

    internal override Task ProtectReadRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    ) => ProtectPhysicalRowAsync(lease, row, "KEY SHARE", cancellationToken);

    internal override Task ProtectRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        bool deleting,
        CancellationToken cancellationToken
    ) => ProtectPhysicalRowAsync(
        lease,
        row,
        deleting
            ? "UPDATE"
            : "NO KEY UPDATE",
        cancellationToken);

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal override async ValueTask<bool> ProtectReconciledRowAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        bool expectedPresent,
        CancellationToken cleanupCancellationToken
    )
    {
        var table = Table(lease, source.Metadata);
        var command = lease.CreateCleanupCommand(string.Empty, cleanupCancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = $$"""
            SELECT 1 FROM {{table.Address}}
            WHERE {{table.Match(command, locator)}} FOR UPDATE
            """;

        var reader = await command
            .ExecuteReaderAsync(cleanupCancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        var present = await reader
            .ReadAsync(cleanupCancellationToken)
            .ConfigureAwait(false);

        lease.ValidateWitness(cleanupCancellationToken);

        // WHY: Savepoint rollback can release later row locks. Reacquisition on the original
        // serializable frame must precede comparison; a concurrently changed version raises a
        // native serialization error, never a false proof of the old prefix. Absent rows retain
        // the original serializable predicate and pre-marker lifecycle protection contract.
        return present == expectedPresent;
    }

    private static async Task ProtectLifecycleAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        bool exclusive,
        GraphRelationalNativeGraphDomains? domains,
        CancellationToken cancellationToken
    )
    {
        var mode = exclusive
            ? "UPDATE"
            : "KEY SHARE";

        // WHY: Visit the bound source slots directly while acquiring each applicable lifecycle anchor lock.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            var table = Table(lease, source.Metadata);
            var command = GraphRelationalMutationProtection.LocatorCommand(
                lease,
                source,
                graphKey,
                domains);

            await using var commandDisposal = command.ConfigureAwait(false);

            command.CommandText = AnchorSql(table, command.CommandText, mode);

            if (await AnyLockedAsync(lease, command, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }
        }

        if (definition.Adjacency is { } adjacency)
        {
            var role = adjacency.Tables.Single(item => item.Role is GraphAdjacencyTableRole.Scope);
            var metadata = lease.Context.Model.FindEntityType(role.EntityName)
                ?? throw GraphRelationalAdjacencyState.Invalid("The lifecycle scope table is absent.");

            var table = Table(lease, metadata);
            var source = GraphRelationalMutationPhysicalSources.Get(definition, metadata);
            var values = GraphRelationalAdjacencyState.Scope(definition, graphKey, source);
            var command = lease.CreateCommand(string.Empty, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            command.CommandText = $$"""
                SELECT 1 FROM {{table.Address}}
                WHERE {{table.Match(command, values)}} FOR {{mode}}
                """;

            if (await AnyLockedAsync(lease, command, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }
        }

        // WHY: An absent lifecycle anchor cannot carry a row lock. Native EXCLUSIVE relation locks
        // serialize bootstrap or anchorless mappings against every admitted local ROW SHARE holder.
        // Serializable remains required for absent owners and graph-wide predicate invariants.
        var sources = LockOrder(lease, definition);

        foreach (var source in sources)
        {
            var command = lease.CreateCommand(
                $$"""LOCK TABLE {{source.Address}} IN EXCLUSIVE MODE""",
                cancellationToken);

            await using var commandDisposal = command.ConfigureAwait(false);

            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            lease.Validate(lease.Execution, cancellationToken);
        }
    }

    private static string AnchorSql(
        GraphRelationalMutationTable table,
        string locators,
        string mode
    )
    {
        var columns = new string[table.Locator.Count];

        for (var keyIndex = 0; keyIndex < columns.Length; keyIndex++)
        {
            columns[keyIndex] = table.Column(table.Locator[keyIndex], "dg_anchor");
        }

        // WHY: The outer physical relation confines row locking to the selected owner. Filters
        // may join nullable dependencies, which cannot themselves receive FOR KEY SHARE locks.
        return $$"""
            SELECT 1 FROM {{table.Address}} AS "dg_anchor"
            WHERE ({{string.Join(", ", columns)}}) IN ({{locators}}) FOR {{mode}} OF "dg_anchor"
            """;
    }

    private static GraphRelationalMutationTable[] LockOrder(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition
    ) => GraphRelationalMutationPhysicalSources
        .All(definition)
        .Select(source => Table(lease, source.Metadata))
        .DistinctBy(table => table.Store)
        .OrderBy(table => table.Store.Schema, StringComparer.Ordinal)
        .ThenBy(table => table.Store.Name, StringComparer.Ordinal)
        .ToArray();

    private static async Task ProtectPhysicalRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        string mode,
        CancellationToken cancellationToken
    )
    {
        var table = Table(lease, row.Source.Metadata);
        var command = lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = $$"""
            SELECT 1 FROM {{table.Address}}
            WHERE {{table.Match(command, table.AddressValues(row))}} FOR {{mode}}
            """;

        if (!await AnyLockedAsync(lease, command, cancellationToken)
            .ConfigureAwait(false))
        {
            throw GraphRelationalAdjacencyState.Invalid("A selected physical owner vanished before protection.");
        }
    }

    private static async ValueTask<bool> AnyLockedAsync(
        GraphRelationalSessionLease lease,
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);
        command.Transaction = lease.NativeTransaction;
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        var any = false;

        while (await reader
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            any = true;
            lease.Validate(lease.Execution, cancellationToken);
        }

        lease.Validate(lease.Execution, cancellationToken);

        return any;
    }

    private static GraphRelationalMutationTable Table(
        GraphRelationalSessionLease lease,
        IEntityType metadata
    ) => new(metadata, lease.Context.GetService<ISqlGenerationHelper>());
}
