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
        await using var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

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

    /// <summary>Creates a native scalar projection retaining actual scope, source and Host query filters.</summary>
    internal static DbCommand SourceCommand(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        object graphKey,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        var root = GraphRelationalSourceQuery.Root(lease.Context, source, graphKey, domains);
        var row = Expression.Parameter(root.ElementType, "nativeProtectionRow");
        var selected = GraphRelationalSourceQuery.Select<int>(
            root,
            Expression.Lambda(Expression.Constant(1), row));

        return selected.CreateDbCommand();
    }

    /// <summary>Projects complete physical locators while retaining native source and scope predicates.</summary>
    internal static DbCommand LocatorCommand(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        object graphKey,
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
