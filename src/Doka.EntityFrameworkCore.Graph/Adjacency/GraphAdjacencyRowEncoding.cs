namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves actual target columns without requiring source-row access.</summary>
internal interface IGraphAdjacencyColumnValues
{
    /// <summary>Requires a mapped coordinate using the backend's existing failure contract.</summary>
    IProperty Property(
        string name
    );
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Reads selected physical witnesses without requiring canonical-key extraction.</summary>
internal interface IGraphAdjacencyWitnessValues
{
    /// <summary>Resolves a selected witness to this target role without inventing absent columns.</summary>
    IProperty? WitnessColumn(
        IProperty selected
    );

    /// <summary>Reads a physical principal through its already qualified native representation.</summary>
    object? PrincipalValue(
        IProperty property,
        StoreObjectIdentifier table
    );
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Reads captured row coordinates while retaining backend codec and mapping authority.</summary>
internal interface IGraphAdjacencyRowValues : IGraphAdjacencyColumnValues, IGraphAdjacencyWitnessValues
{
    /// <summary>Finds an optional coordinate in the actual target role.</summary>
    IProperty? FindProperty(
        string name
    );

    /// <summary>Extracts canonical components only when logical or missing witness coordinates require them.</summary>
    object?[] CanonicalValues();
}

/// <summary>Selects the physical endpoint decoder independently of shared row composition.</summary>
internal interface IGraphAdjacencyEndpointValues : IGraphAdjacencyRowValues
{
    /// <summary>Gets the backend-qualified decoder for this node and the requested endpoint side.</summary>
    GraphAdjacencyEndpointWitnessDescriptor Endpoint(
        GraphAdjacencyEndpointSide side
    );
}

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns equivalent logical, witness and orientation row composition for every relational backend.</summary>
internal static class GraphAdjacencyRowEncoding
{
    /// <summary>Adds canonical coordinates once, preserving already supplied scope or anchor columns.</summary>
    internal static void AddCanonical<TValues>(
        Dictionary<IProperty, object?> values,
        string prefix,
        object?[] parts,
        TValues reader
    )
        where TValues : struct, IGraphAdjacencyColumnValues => AddCanonical(
        values,
        prefix,
        parts,
        parts.Length,
        reader,
        strict: false);

    /// <summary>Requires fresh compact-map coordinates in the declared key-component order.</summary>
    internal static void AddCanonicalExact<TValues>(
        Dictionary<IProperty, object?> values,
        string prefix,
        int componentCount,
        object?[] parts,
        TValues reader
    )
        where TValues : struct, IGraphAdjacencyColumnValues => AddCanonical(
        values,
        prefix,
        parts,
        componentCount,
        reader,
        strict: true);

    private static void AddCanonical<TValues>(
        Dictionary<IProperty, object?> values,
        string prefix,
        object?[] parts,
        int componentCount,
        TValues reader,
        bool strict
    )
        where TValues : struct, IGraphAdjacencyColumnValues
    {
        for (var index = 0; index < componentCount; index++)
        {
            Add(values, reader.Property(prefix + index.ToString(CultureInfo.InvariantCulture)), parts[index], strict);
        }
    }

    /// <summary>Adds the logical owner and selected source/reference header without copying source witnesses.</summary>
    internal static void AddOriginalHeader<TValues>(
        Dictionary<IProperty, object?> values,
        bool named,
        ulong? reference,
        IProperty? referenceColumn,
        GraphAdjacencyOriginalDescriptor? decoder,
        TValues reader
    )
        where TValues : struct, IGraphAdjacencyRowValues
    {
        if (named)
        {
            AddCanonical(values, "L", reader.CanonicalValues(), reader);
        }

        if (reference is { } number)
        {
            if (referenceColumn is not null)
            {
                values.Add(referenceColumn, number);
            }

            return;
        }

        if (reader.FindProperty("Source") is { } selector)
        {
            values.TryAdd(selector, decoder!.Slot);
        }
    }

    /// <summary>Copies actual principal coordinates while preserving shared scope and canonical anchor
    /// values.</summary>
    internal static void AddOriginalWitness<TValues>(
        Dictionary<IProperty, object?> values,
        GraphAdjacencyOriginalDescriptor decoder,
        TValues reader
    )
        where TValues : struct, IGraphAdjacencyRowValues
    {
        AddWitness(
            values,
            decoder.ScopedPrincipalTuple,
            decoder.WitnessTuple,
            decoder.PrincipalTable,
            reader,
            strict: false);
    }

    /// <summary>Copies a complete compact-map witness while rejecting duplicate selected coordinates.</summary>
    internal static void AddWitnessExact<TValues>(
        Dictionary<IProperty, object?> values,
        IReadOnlyList<GraphPropertyDescriptor> principal,
        IReadOnlyList<GraphPropertyDescriptor> witness,
        StoreObjectIdentifier table,
        TValues reader
    )
        where TValues : struct, IGraphAdjacencyWitnessValues => AddWitness(
        values,
        principal,
        witness,
        table,
        reader,
        strict: true);

    private static void AddWitness<TValues>(
        Dictionary<IProperty, object?> values,
        IReadOnlyList<GraphPropertyDescriptor> principal,
        IReadOnlyList<GraphPropertyDescriptor> witness,
        StoreObjectIdentifier table,
        TValues reader,
        bool strict
    )
        where TValues : struct, IGraphAdjacencyWitnessValues
    {
        for (var index = 0; index < principal.Count; index++)
        {
            var target = reader.WitnessColumn(witness[index].Metadata);

            if (target is not null)
            {
                Add(values, target, reader.PrincipalValue(principal[index].Metadata, table), strict);
            }
        }
    }

    private static void Add(
        Dictionary<IProperty, object?> values,
        IProperty column,
        object? value,
        bool strict
    )
    {
        if (strict)
        {
            // WHY: Compact-map tuples require one distinct mapped coordinate per component.
            // Preserve Dictionary.Add's duplicate rejection rather than hiding a malformed decoder.
            values.Add(column, value);
        }
        else
        {
            values.TryAdd(column, value);
        }
    }

    /// <summary>Fills missing canonical coordinates only after actual principal witness columns are copied.</summary>
    internal static void AddEndpoint<TValues>(
        Dictionary<IProperty, object?> values,
        GraphAdjacencyEndpointWitnessDescriptor decoder,
        TValues reader
    )
        where TValues : struct, IGraphAdjacencyRowValues
    {
        AddWitness(
            values,
            decoder.PrincipalTuple,
            decoder.WitnessTuple,
            decoder.PrincipalTable,
            new EndpointWitnessValues<TValues>(reader),
            strict: false);

        object?[]? canonical = null;

        for (var index = 0; index < decoder.CanonicalEqualityTuple.Count; index++)
        {
            var column = decoder.CanonicalEqualityTuple[index].Metadata;

            if (values.ContainsKey(column))
            {
                continue;
            }

            // WHY: A narrow physical anchor can already cover some canonical coordinates.
            // Extract the complete logical key only for coordinates not supplied by that anchor.
            canonical ??= reader.CanonicalValues();
            values.Add(column, canonical[index]);
        }
    }

    /// <summary>Encodes direction once for compact endpoints and physical endpoint witnesses.</summary>
    internal static void AddArc<TValues>(
        Dictionary<IProperty, object?> values,
        EdgeKind kind,
        GraphArcSet arcs,
        int orientation,
        bool compactNodes,
        ulong? from,
        ulong? to,
        TValues fromValues,
        TValues toValues
    )
        where TValues : struct, IGraphAdjacencyEndpointValues
    {
        var reverse = arcs.IsReversed(orientation);
        values.Add(fromValues.Property("Kind"), (byte)kind);
        values.Add(fromValues.Property("Orientation"), (byte)orientation);

        if (compactNodes)
        {
            values.Add(
                fromValues.Property("FromNode"),
                reverse
                    ? to
                    : from);

            values.Add(
                fromValues.Property("ToNode"),
                reverse
                    ? from
                    : to);

            return;
        }

        var first = reverse
            ? toValues
            : fromValues;

        var second = reverse
            ? fromValues
            : toValues;

        AddEndpoint(values, first.Endpoint(GraphAdjacencyEndpointSide.From), first);
        AddEndpoint(values, second.Endpoint(GraphAdjacencyEndpointSide.To), second);
    }

    /// <summary>Keeps endpoint-side column selection separate from original-role alias rebinding.</summary>
    private struct EndpointWitnessValues<TValues> : IGraphAdjacencyWitnessValues
        where TValues : struct, IGraphAdjacencyWitnessValues
    {
        // WHY: This adapter owns its reader value; the concrete readers preserve their struct state.
        // A writable receiver avoids per-column defensive copies at the constrained interface call.
        private TValues _reader;

        public EndpointWitnessValues(
            TValues reader
        )
        {
            _reader = reader;
        }

        /// <inheritdoc />
        public readonly IProperty WitnessColumn(
            IProperty selected
        ) => selected;

        /// <inheritdoc />
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier table
        ) => _reader.PrincipalValue(property, table);
    }
}
