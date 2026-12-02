namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns complete compact map correlation and positive unsigned readback on an existing protection.</summary>
internal static partial class MySqlGraphCompactReferences
{
    private static void Validate(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root
    )
    {
        protection.GenerationState.RequireGeneration(generation);

        if (protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invalid("The compact decoder source does not belong to this actual graph definition.");
        }

        root.ValidateOwner(protection.Frame, source, protection.GraphKey, protection);
    }

    private static Dictionary<IProperty, object?> Scope(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation
    )
    {
        var values = protection.ScopeValues(table);
        values.Add(table.Property("Generation"), generation);

        return values;
    }

    private static void Canonical(
        Dictionary<IProperty, object?> values,
        MySqlGraphMutationTable table,
        string prefix,
        GraphKeyDescriptor key,
        object?[] parts
    )
    {
        GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            prefix,
            key.Components.Count,
            parts,
            new CompactColumns(table));
    }

    private static Dictionary<IProperty, object?> ReadWitness(
        IReadOnlyList<GraphPropertyDescriptor> principal,
        IReadOnlyList<GraphPropertyDescriptor> witness,
        StoreObjectIdentifier table,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var values = new Dictionary<IProperty, object?>(principal.Count);
        GraphAdjacencyRowEncoding.AddWitnessExact(values, principal, witness, table, new CompactWitness(root, row));

        return values;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
