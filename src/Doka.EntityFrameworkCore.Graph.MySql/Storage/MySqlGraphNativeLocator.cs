namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains verified native locator identity under the original read and metadata lifetime.</summary>
internal sealed class MySqlGraphNativeLocator
{
    private readonly MySqlGraphNativeProtectionRead _read;
    private readonly MySqlGraphMutationScope _scope;
    private readonly MySqlGraphMutationTable _table;

    private MySqlGraphNativeLocator(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        MySqlGraphNativeProtectionRead read
    )
    {
        _scope = scope;
        _table = table;
        _read = read;
    }

    /// <summary>Constructs the certificate after the actual closed producer passes raw index qualification.</summary>
    internal static async ValueTask<MySqlGraphNativeLocator> QualifyAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix,
        string index,
        MySqlGraphNativeProtectionRead actualRead,
        CancellationToken cancellationToken
    )
    {
        actualRead.RequireClosedTable(scope, table);
        await MySqlGraphNativeIndexQualification
            .RequireLocatorIndicesAsync(
                scope,
                table,
                prefix,
                index,
                actualRead,
                cancellationToken)
            .ConfigureAwait(false);

        actualRead.RequireClosedTable(scope, table);

        return new MySqlGraphNativeLocator(scope, table, actualRead);
    }

    /// <summary>Requires the completed original read and its unchanged native frame and table.</summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ReferenceEquals(_table.Metadata, table.Metadata)
            || !_table.Store.Equals(table.Store))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native locator certificate belongs to another actual frame or table.");
        }

        RequireCurrent(scope, table.Metadata);
    }

    /// <summary>Requires the completed certificate for exact source metadata without allocating a table.</summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope scope,

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        IEntityType metadata
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ReferenceEquals(_table.Metadata, metadata))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native source locator belongs to another actual frame or entity metadata.");
        }

        // WHY: A certificate constructed while its owner is pending cannot authorize a page.
        // Only the same successful completion consumes the native receipt and seals its epoch.
        _read.RequireCompletedTable(scope, _table);
    }
}
