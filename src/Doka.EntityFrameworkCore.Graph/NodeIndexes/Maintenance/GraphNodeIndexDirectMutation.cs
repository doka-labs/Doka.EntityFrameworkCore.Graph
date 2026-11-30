namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Routes protected direct node and lifetime writes through the shared live-index publication owner.</summary>
internal static class GraphNodeIndexDirectMutation
{
    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal static async ValueTask PublishAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?>? values,
        CancellationToken cancellationToken
    )
    {
        if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            return;
        }

        var indexes = GraphNodeIndexImpact.Affected(binding.Descriptor, source, values);
        await PublishAsync(binding, graphKey, session, indexes, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Consumes the captured input selection after a provider lends its protected native session.</summary>
    internal static async ValueTask PublishAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session,
        IReadOnlyList<GraphNodeIndexDescriptor> indexes,
        CancellationToken cancellationToken
    )
    {
        // WHY: Only relevant live-index declarations participate; edge-only and unrelated data writes do no index IO.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < indexes.Count; index++)
        {
            await GraphNodeIndexMaintenance
                .PublishAsync(
                    binding,
                    indexes[index],
                    graphKey,
                    session,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    internal static async ValueTask EndAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        // WHY: Explicit graph termination removes every owned index, including fixed publication metadata,
        // once after node withdrawal. Ordinary node changes still leave fixed generations untouched.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.Descriptor.NodeIndexes.Count; index++)
        {
            var descriptor = binding.Descriptor.NodeIndexes[index];

            await GraphNodeIndexMaintenance
                .EndAsync(
                    binding,
                    descriptor,
                    graphKey,
                    session,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
