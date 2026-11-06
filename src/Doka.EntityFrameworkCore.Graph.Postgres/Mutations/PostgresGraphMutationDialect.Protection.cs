using System.Data.Common;

namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Separates shared local lifecycle admission from exclusive maintenance boundaries.</summary>
internal sealed partial class PostgresGraphMutationDialect
{
    internal override ValueTask ProtectLocalDefinitionAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        object graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    ) =>
        ProtectLifecycleAsync(lease, definition, graphKey, false, domains, cancellationToken);

    internal override ValueTask ProtectDatabaseImagesAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        object graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    ) =>
        ProtectLifecycleAsync(lease, definition, graphKey, true, domains, cancellationToken);

    internal override ValueTask ProtectReadRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    ) =>
        ProtectPhysicalRowAsync(lease, row, "KEY SHARE", cancellationToken);

    internal override ValueTask ProtectRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        bool deleting,
        CancellationToken cancellationToken
    ) =>
        ProtectPhysicalRowAsync(
            lease,
            row,
            deleting
                ? "UPDATE"
                : "NO KEY UPDATE",
            cancellationToken);

    internal override async ValueTask<bool> ProtectReconciledRowAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        bool expectedPresent,
        CancellationToken cleanupToken
    )
    {
        var table = Table(lease, source.Metadata);
        await using var command = lease.CreateCleanupCommand(string.Empty, cleanupToken);
        command.CommandText = "SELECT 1 FROM "
            + table.Address
            + " WHERE "
            + table.Match(command, locator)
            + " FOR UPDATE";

        await using var reader = await command
            .ExecuteReaderAsync(cleanupToken)
            .ConfigureAwait(false);

        var present = await reader
            .ReadAsync(cleanupToken)
            .ConfigureAwait(false);

        lease.ValidateWitness(cleanupToken);

        // WHY: Savepoint rollback can release later row locks. Reacquisition on the original
        // serializable frame must precede comparison; a concurrently changed version raises a
        // native serialization error, never a false proof of the old prefix. Absent rows retain
        // the original serializable predicate and pre-marker lifecycle protection contract.
        return present == expectedPresent;
    }

    private static async ValueTask ProtectLifecycleAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        object graphKey,
        bool exclusive,
        GraphRelationalNativeGraphDomains? domains,
        CancellationToken token
    )
    {
        var mode = exclusive
            ? "UPDATE"
            : "KEY SHARE";

        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            var table = Table(lease, source.Metadata);
            await using var command = GraphRelationalMutationProtection.LocatorCommand(
                lease,
                source,
                graphKey,
                domains);

            var columns = new string[table.Locator.Count];

            for (var keyIndex = 0; keyIndex < columns.Length; keyIndex++)
            {
                columns[keyIndex] = table.Column(table.Locator[keyIndex], "dg_anchor");
            }

            // WHY: The outer physical relation confines row locking to the selected owner. Filters
            // may join nullable dependencies, which cannot themselves receive FOR KEY SHARE locks.
            command.CommandText = "SELECT 1 FROM "
                + table.Address
                + " AS \"dg_anchor\" WHERE ("
                + string.Join(", ", columns)
                + ") IN ("
                + command.CommandText
                + ") FOR "
                + mode
                + " OF \"dg_anchor\"";

            if (await AnyLockedAsync(lease, command, token)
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
            await using var command = lease.CreateCommand(string.Empty, token);
            command.CommandText = "SELECT 1 FROM "
                + table.Address
                + " WHERE "
                + table.Match(command, values)
                + " FOR "
                + mode;

            if (await AnyLockedAsync(lease, command, token)
                .ConfigureAwait(false))
            {
                return;
            }
        }

        // WHY: An absent lifecycle anchor cannot carry a row lock. Native EXCLUSIVE relation locks
        // serialize bootstrap or anchorless mappings against every admitted local ROW SHARE holder.
        // Serializable remains required for absent owners and graph-wide predicate invariants.
        var sources = GraphRelationalMutationPhysicalSources
            .All(definition)
            .Select(source => Table(lease, source.Metadata))
            .DistinctBy(table => table.Store)
            .OrderBy(table => table.Store.Schema, StringComparer.Ordinal)
            .ThenBy(table => table.Store.Name, StringComparer.Ordinal)
            .ToArray();

        for (var index = 0; index < sources.Length; index++)
        {
            await using var command = lease.CreateCommand(
                "LOCK TABLE "
                + sources[index].Address
                + " IN EXCLUSIVE MODE",
                token);

            await command
                .ExecuteNonQueryAsync(token)
                .ConfigureAwait(false);

            lease.Validate(lease.Execution, token);
        }
    }

    private static async ValueTask ProtectPhysicalRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        string mode,
        CancellationToken token
    )
    {
        var table = Table(lease, row.Source.Metadata);
        await using var command = lease.CreateCommand(string.Empty, token);
        command.CommandText = "SELECT 1 FROM "
            + table.Address
            + " WHERE "
            + table.Match(command, table.AddressValues(row))
            + " FOR "
            + mode;

        if (!await AnyLockedAsync(lease, command, token)
            .ConfigureAwait(false))
        {
            throw GraphRelationalAdjacencyState.Invalid("A selected physical owner vanished before protection.");
        }
    }

    private static async ValueTask<bool> AnyLockedAsync(
        GraphRelationalSessionLease lease,
        DbCommand command,
        CancellationToken token
    )
    {
        lease.Validate(lease.Execution, token);
        command.Transaction = lease.NativeTransaction;
        await using var reader = await command
            .ExecuteReaderAsync(token)
            .ConfigureAwait(false);

        var any = false;

        while (await reader
            .ReadAsync(token)
            .ConfigureAwait(false))
        {
            any = true;
            lease.Validate(lease.Execution, token);
        }

        lease.Validate(lease.Execution, token);

        return any;
    }

    private static GraphRelationalMutationTable Table(
        GraphRelationalSessionLease lease,
        IEntityType metadata
    ) =>
        new(metadata, lease.Context.GetService<ISqlGenerationHelper>());
}
