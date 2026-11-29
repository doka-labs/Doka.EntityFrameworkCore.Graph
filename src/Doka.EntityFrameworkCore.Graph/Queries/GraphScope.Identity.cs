namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Extracts a node key after checking the reference's complete graph identity.</summary>
    /// <param name="reference">A node reference in this definition, store and graph instance.</param>
    /// <returns>The complete node key for explicit local use.</returns>
    /// <remarks>This operation performs no existence check, authorization check or database IO.</remarks>
    /// <exception cref="GraphException">
    /// The original context rental has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    /// <exception cref="InvalidOperationException">The reference is invalid or the host route changed.</exception>
    /// <exception cref="ArgumentException">The reference is relative or belongs to another complete graph.</exception>
    /// <exception cref="GraphQueryException">
    /// The route or a nonexact graph-instance comparison has no qualified pure reference profile.
    /// </exception>
    public TNodeKey NodeKey(
        NodeReference<TGraphKey, TNodeKey> reference
    )
    {
        Binding.ValidateReferenceAddress();
        reference.EnsureValid();
        _identity.RequireCompatible(reference.Graph, nameof(reference));

        return reference.Key;
    }
}
