namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNodeWriter
{
    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Lends the existing protected native session only when an actual live-index input changed.</summary>
    private static async ValueTask PublishIndexesAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?>? values,
        CancellationToken cancellationToken
    )
    {
        var indexes = GraphNodeIndexImpact.Affected(binding.Descriptor, source, values);

        if (indexes.Count == 0)
        {
            return;
        }

        var session = await MySqlGraphNodeIndexReadSession
            .BorrowAsync(scope, binding, cancellationToken)
            .ConfigureAwait(false);

        await using var sessionDisposal = session.ConfigureAwait(false);

        await GraphNodeIndexDirectMutation
            .PublishAsync(binding, graphKey, session, indexes, cancellationToken)
            .ConfigureAwait(false);
    }
}
