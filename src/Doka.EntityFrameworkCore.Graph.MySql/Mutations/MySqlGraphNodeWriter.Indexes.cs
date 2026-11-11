namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNodeWriter
{
    /// <summary>Lends the existing protected native session only when an actual live-index input changed.</summary>
    private static async ValueTask PublishIndexesAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        object graphKey,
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

        await using var session = await MySqlGraphNodeIndexReadSession
            .BorrowAsync(scope, binding, cancellationToken)
            .ConfigureAwait(false);

        await GraphNodeIndexDirectMutation
            .PublishAsync(binding, graphKey, session, indexes, cancellationToken)
            .ConfigureAwait(false);
    }
}
