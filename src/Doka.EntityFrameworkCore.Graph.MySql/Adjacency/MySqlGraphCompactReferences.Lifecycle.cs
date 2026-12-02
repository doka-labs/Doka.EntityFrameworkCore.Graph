namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Allocates in a retained generation only for an actual protected source participation birth.</summary>
    internal static ValueTask<ulong> ResolveLifecycleNodeAsync(
        MySqlGraphWriteProtection.LifecycleEvidence.NodeBirth birth,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        birth.RequireCurrent();
        var row = birth.Row;

        return NodeAsync(
            birth.Owner,
            generation,
            row.Source,
            row.Root,
            row.Values,
            requireExisting: false,
            cancellationToken);
    }
}
