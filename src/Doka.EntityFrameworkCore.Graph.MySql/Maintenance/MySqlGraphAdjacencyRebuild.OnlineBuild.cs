namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphAdjacencyRebuild
{
    /// <summary>Copies a bounded current batch; target rows themselves are the durable completed-copy set.</summary>
    private static async ValueTask<bool> PopulateOnlineBatchAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var remaining = GraphAdjacencyMaintenance.OnlineBatchSize;
        var protection = scope.Protection;
        var adjacency = protection.Descriptor.Adjacency!;
        var compactNodes = adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode);

        // WHY: Complete the node-map pass before original rows. Each short phase rereads current
        // originals under the same header barrier as writers; no stale snapshot can resurrect a delete.
        for (var pass = 0; pass < 2; pass++)
        {
            var nodes = pass == 0;

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = protection.Descriptor.Sources[sourceIndex];

                if (!GraphAdjacencyMaintenance.ParticipatesInOnlinePass(source.Kind, compactNodes, pass))
                {
                    continue;
                }

                using var current = scope.OpenOnlineSource(
                    source,
                    MissingOnlineOriginal(protection, source, generation, nodes));

                using var page = await current
                    .ReadAsync(remaining, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    continue;
                }

                if (!nodes
                    && MySqlGraphSetPopulation.TryCreate(scope) is { } plan)
                {
                    await MySqlGraphSetPopulation
                        .PopulatePageAsync(scope, plan, page, generation, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await CopyRowsAsync(scope, page, nodes, generation, cancellationToken)
                        .ConfigureAwait(false);
                }

                remaining = GraphAdjacencyMaintenance.ConsumeOnlineBatch(remaining, page.Count);

                if (remaining == 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static async Task CopyRowsAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage page,
        bool nodes,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        for (var row = 0; row < page.Count; row++)
        {
            if (nodes)
            {
                _ = await MySqlGraphCompactReferences
                    .ResolveRebuildNodeAsync(
                        scope,
                        generation,
                        page,
                        page[row],
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await MySqlGraphAdjacencyStore
                    .PutRebuildOriginalAsync(
                        scope,
                        generation,
                        page,
                        page[row],
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>Uses complete copied native witnesses, including source-family and scope coordinates.</summary>
    private static LambdaExpression MissingOnlineOriginal(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        ulong generation,
        bool node
    )
    {
        var adjacency = protection.Descriptor.Adjacency!;
        var role = node switch
        {
            true => GraphAdjacencyTableRole.CompactNode,
            _ when adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactOriginal) =>
                GraphAdjacencyTableRole.CompactOriginal,
            _ when protection.Descriptor.IsMultigraph => GraphAdjacencyTableRole.MultiOwner,
            _ => GraphAdjacencyTableRole.SimpleArc,
        };

        var table = protection.Table(role);
        var root = MySqlGraphSourceQuery.Root(protection.Binding.Context, table.Metadata);
        var outer = Expression.Parameter(source.Metadata.ClrType, "onlineOriginal");
        var inner = Expression.Parameter(root.ElementType, "onlineCopied");
        var identity = protection.ScopeValues(table);
        identity.Add(table.Property("Generation"), generation);
        Expression predicate = Expression.Constant(true);

        foreach (var (property, value) in identity)
        {
            predicate = Expression.AndAlso(
                predicate,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(inner, property),
                    MySqlGraphProjection.Parameter(value, property.ClrType)));
        }

        IReadOnlyList<GraphPropertyDescriptor> principal;
        IReadOnlyList<GraphPropertyDescriptor> witness;

        if (node)
        {
            var decoder = MySqlGraphCompactReferences.EndpointDescriptor(
                protection,
                source,
                GraphAdjacencyEndpointSide.Node);

            principal = decoder.PrincipalTuple;
            witness = decoder.WitnessTuple;
        }
        else
        {
            var decoder = adjacency.Originals.Single(original => original.SourcePaths.Contains(source.Path));
            principal = decoder.ScopedPrincipalTuple;
            witness = decoder.WitnessTuple;
        }

        for (var index = 0; index < principal.Count; index++)
        {
            predicate = Expression.AndAlso(
                predicate,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(inner, table.Property(witness[index].Metadata.Name)),
                    MySqlGraphProjection.Property(outer, principal[index].Metadata)));
        }

        return Expression.Lambda(
            Expression.Not(
                MySqlGraphSourceQuery.Any(
                    root,
                    Expression.Lambda(predicate, inner))),
            outer);
    }
}
