namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Requires this complete instance's current version and incarnation before any terminal.</summary>
    /// <param name="version">The explicitly read or imported instance proof.</param>
    /// <returns>A new immutable instance description carrying the precondition.</returns>
    public GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey> IfVersion(
        GraphInstanceVersion<TGraphKey> version
    )
    {
        ArgumentNullException.ThrowIfNull(version);

        return new GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey>(
            GraphVersionOperations.Bind(
                Binding,
                version.State,
                GraphVersionRole.Instance));
    }

    /// <summary>Reads the current complete instance proof under the actual qualified Host scope.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>An owned instance proof without an outer-commit claim.</returns>
    public async Task<GraphInstanceVersion<TGraphKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    ) => GraphVersionOperations.Instance<TGraphKey, TNodeKey, TEdgeKey>(
        Binding,
        await GraphVersionOperations
            .ReadAsync<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                GraphVersionRole.Instance,
                null,
                cancellationToken)
            .ConfigureAwait(false));
}
