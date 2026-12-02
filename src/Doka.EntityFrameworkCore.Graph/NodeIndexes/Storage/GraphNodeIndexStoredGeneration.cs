namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a complete stored generation within the store's bound graph and named index.</summary>
internal sealed class GraphNodeIndexStoredGeneration
{
    internal GraphNodeIndexStoredGeneration(
        Guid generation,
        long? root,
        long count
    )
    {
        Generation = generation;
        Root = root;
        Count = count;
    }

    internal Guid Generation { get; }
    internal long? Root { get; }
    internal long Count { get; }
}
