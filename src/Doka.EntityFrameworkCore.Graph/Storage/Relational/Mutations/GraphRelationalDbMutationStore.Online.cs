namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override ValueTask ProtectOnlinePhaseAsync(
        CancellationToken cancellationToken
    ) => _dialect.ProtectDatabaseImagesAsync(Lease, Binding.Descriptor, GraphKey, cancellationToken, _nativeDomains);

    /// <inheritdoc />
    internal override async IAsyncEnumerable<GraphRelationalMutationRow> ReadOnlineMissingRowsAsync(
        GraphSourceDescriptor source,
        ulong generation,
        int maximumRows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);
        Validate(cancellationToken);
        RequireProtection();
        RequireSource(source);
        await EnsureNativeDomainsAsync(source, cancellationToken)
            .ConfigureAwait(false);

        var adjacency = Binding.Descriptor.Adjacency
            ?? throw Invariant("Online population requires its selected adjacency layout.");

        GraphAdjacencyTableRole role;
        IReadOnlyList<GraphPropertyDescriptor> principal;
        IReadOnlyList<GraphPropertyDescriptor> witness;
        int? selector = null;

        if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
        {
            role = GraphAdjacencyTableRole.CompactNode;
            var endpoint = adjacency.Endpoints.FirstOrDefault(item => item.Side is GraphAdjacencyEndpointSide.Node
                    && item.NodeSourcePath == source.Path)
                ?? adjacency.Endpoints.Single(item => item.Side is
                        GraphAdjacencyEndpointSide.Node
                    && GraphRelationalAdjacencyIdentity.SameCanonicalShape(
                        source,
                        Binding.Descriptor.Sources.Single(candidate => candidate.Path == item.NodeSourcePath)));

            principal = endpoint.PrincipalTuple;
            witness = endpoint.WitnessTuple;
        }
        else if (source.Kind is GraphSourceKind.Edge)
        {
            role = true switch
            {
                _ when adjacency.Tables.Any(item => item.Role is GraphAdjacencyTableRole.CompactOriginal) =>
                    GraphAdjacencyTableRole.CompactOriginal,
                _ when Binding.Descriptor.IsMultigraph => GraphAdjacencyTableRole.MultiOwner,
                _ => GraphAdjacencyTableRole.SimpleArc,
            };

            var original = adjacency.Originals.Single(item => item.SourcePaths.Contains(source.Path));
            principal = original.ScopedPrincipalTuple;
            witness = original.WitnessTuple;
            selector = original.Slot;
        }
        else
        {
            throw Invariant("Online population requires an authoritative node or original source.");
        }

        var table = GraphRelationalAdjacencyState.Table(this, role);
        await EnsureNativeDomainsAsync(table, cancellationToken)
            .ConfigureAwait(false);

        var root = Root(source, GraphKey);
        var row = Expression.Parameter(root.ElementType, "onlineCurrentOwner");
        var captured = Where(Root(table, GraphKey), GraphRelationalAdjacencyState.Scope(this, table, generation));
        var candidate = Expression.Parameter(captured.ElementType, "onlineCapturedOwner");
        Expression match = Expression.Constant(true);

        for (var index = 0; index < principal.Count; index++)
        {
            var destination = table.Metadata.FindProperty(witness[index].Name)
                ?? throw Invariant("The online target lost a complete physical witness component.");

            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(candidate, destination),
                    GraphRelationalProjection.Property(row, principal[index].Metadata)));
        }

        if (selector is { } slot
            && table.Metadata.FindProperty("Source") is { } sourceSelector)
        {
            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(candidate, sourceSelector),
                    GraphRelationalProjection.Parameter(slot, sourceSelector.ClrType)));
        }

        var missing = Expression.Not(GraphRelationalSourceQuery.Any(captured, Expression.Lambda(match, candidate)));
        root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(missing, row));

        // WHY: The complete native anti-join is the durable progress marker. Offsets and managed
        // key comparisons can skip rows after intervening committed inserts, deletes or key changes.
        await foreach (var current in ReadRootAsync(
                source,
                root,
                cancellationToken,
                chargeWork: true,
                maximumRows: maximumRows)

            // WHY: ReadRootAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return current;
        }
    }
}
