namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares bounded native protection preparation without defining provider lock semantics.</summary>
internal static class GraphRelationalMutationProtection
{
    /// <summary>Drains a native protection reader without retaining rows or mapped Host entities.</summary>
    internal static async ValueTask DrainAsync(
        DbCommand command,
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (!ReferenceEquals(command.Connection, lease.NativeConnection))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "Native protection must use the original graph connection.");
        }

        command.Transaction = lease.NativeTransaction;
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        do
        {
            while (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                lease.Validate(lease.Execution, cancellationToken);
            }
        } while (await reader
            .NextResultAsync(cancellationToken)
            .ConfigureAwait(false));

        lease.Validate(lease.Execution, cancellationToken);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Projects complete physical locators while retaining native source and scope predicates.</summary>
    internal static DbCommand LocatorCommand(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        var root = GraphRelationalSourceQuery.Root(lease.Context, source, graphKey, domains);
        var row = Expression.Parameter(root.ElementType, "nativeProtectionLocator");
        var locator = GraphRelationalSourceQuery.Locator(source);
        var values = new Expression[locator.Count];

        for (var index = 0; index < locator.Count; index++)
        {
            values[index] = Expression.Convert(
                GraphRelationalProjection.Property(row, locator[index]),
                typeof(object));
        }

        return GraphRelationalSourceQuery
            .Select<object[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row))
            .CreateDbCommand();
    }
}
