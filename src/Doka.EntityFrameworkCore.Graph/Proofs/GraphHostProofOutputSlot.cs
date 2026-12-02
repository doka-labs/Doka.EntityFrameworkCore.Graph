namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one required generated/propagated value without a CLR default-value heuristic.</summary>
internal sealed class GraphHostProofOutputSlot
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Copies known availability and validates any actual EF principal/dependent correlation.</summary>
    internal GraphHostProofOutputSlot(
        IUpdateEntry entry,
        GraphHostProofPropertySelection selection,
        GraphValue<object?> initialValue = default,
        IUpdateEntry? principal = null,
        IProperty? principalProperty = null
    )
    {
        if (principal is null != principalProperty is null)
        {
            throw GraphHostProofSavePlan.Invalid("A propagated output requires its complete principal correlation.");
        }

        if (principal is not null
            && !HasCorrelation(entry, selection.Metadata, principal, principalProperty))
        {
            throw GraphHostProofSavePlan.Invalid("Output propagation must use an actual declared EF foreign key.");
        }

        Entry = entry;
        Selection = selection;
        InitialValue = initialValue.IsSpecified
            ? GraphValue.Specified(
                GraphHostProofValueSnapshots.Snapshot(
                    selection.SnapshotComparer,
                    initialValue.Value))
            : default;

        Principal = principal;
        PrincipalProperty = principalProperty;
    }

    /// <summary>Gets the exact admitted entry receiving this value.</summary>
    internal IUpdateEntry Entry { get; }

    /// <summary>Gets the actual immutable output selection and snapshot comparer.</summary>
    internal GraphHostProofPropertySelection Selection { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Gets preflight availability, distinguishing explicit null and zero from unknown.</summary>
    internal GraphValue<object?> InitialValue { get; }

    /// <summary>Gets the actual correlated principal entry when this is a propagated value.</summary>
    internal IUpdateEntry? Principal { get; }

    /// <summary>Gets the exact declared principal property paired with the dependent slot.</summary>
    internal IProperty? PrincipalProperty { get; }

    private static bool HasCorrelation(
        IUpdateEntry entry,
        IProperty property,
        IUpdateEntry principal,
        IProperty? principalProperty
    )
    {
        foreach (var foreignKey in entry.EntityType.GetForeignKeys())
        {
            if (!foreignKey.PrincipalEntityType.IsAssignableFrom(principal.EntityType))
            {
                continue;
            }

            // WHY: Match dependent and principal property identities at the same foreign-key position.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < foreignKey.Properties.Count; index++)
            {
                if (ReferenceEquals(foreignKey.Properties[index], property)
                    && ReferenceEquals(foreignKey.PrincipalKey.Properties[index], principalProperty))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
