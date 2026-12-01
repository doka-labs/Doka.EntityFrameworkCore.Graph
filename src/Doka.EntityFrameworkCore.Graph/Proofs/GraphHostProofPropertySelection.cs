namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains exact property identity and its actual snapshot comparer, never a sample value.</summary>
internal sealed class GraphHostProofPropertySelection
{
    internal GraphHostProofPropertySelection(
        IProperty metadata,
        GraphHostProofAddressRole outputRoles
    )
    {
        Metadata = metadata;
        OutputRoles = outputRoles;

        // WHY: Convention metadata can precede runtime comparer initialization; use its nullable read contract.
        SnapshotComparer = ((IReadOnlyProperty)metadata).GetValueComparer()
            ?? metadata.GetTypeMapping()
                .Comparer;
    }

    /// <summary>Gets the exact property reference used by update-entry capture and correlation.</summary>
    internal IProperty Metadata { get; }

    /// <summary>Gets why a potentially unknown value must be captured; None requires no generated output.</summary>
    internal GraphHostProofAddressRole OutputRoles { get; }

    /// <summary>Gets this actual property's model-value snapshot comparer, including mutable snapshots.</summary>
    internal ValueComparer SnapshotComparer { get; }
}
