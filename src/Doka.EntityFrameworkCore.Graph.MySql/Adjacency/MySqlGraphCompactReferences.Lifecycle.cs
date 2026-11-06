namespace Doka.EntityFrameworkCore.Graph.MySql;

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
