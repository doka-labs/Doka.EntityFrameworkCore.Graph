namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Binds the one complete native original-map identity and selected physical witness.</summary>
    private static async ValueTask<(MySqlGraphMutationTable Table, Dictionary<IProperty, object?> Identity,
        Dictionary<IProperty, object?> Witness)> BindOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        var bound = BindOriginal(protection, generation, source, root, row);
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
            .ConfigureAwait(false);

        return (bound.Table, bound.Identity, bound.Witness);
    }

    /// <summary>Shares actual original-map address construction without executing a read or allocating a map.</summary>
    private static MapAddress BindOriginal(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var table = protection.Table(GraphAdjacencyTableRole.CompactOriginal);
        var descriptor = protection.Descriptor.Adjacency!.Originals.SingleOrDefault(original =>
                original.SourcePaths.Contains(source.Path))
            ?? throw Invalid("The actual original source is absent from the selected compact decoder.");

        var identity = Scope(protection, table, generation);

        if (protection.Descriptor.IsMultigraph)
        {
            Canonical(identity, table, "L", source.Key!, root.Components(source.Key!, row));
        }

        if (table.Metadata.FindProperty("Source") is { } selector)
        {
            identity.Add(selector, descriptor.Slot);
        }

        var witness = ReadWitness(
            descriptor.ScopedPrincipalTuple,
            descriptor.WitnessTuple,
            descriptor.PrincipalTable,
            root,
            row);

        var unique = Scope(protection, table, generation);

        if (table.Metadata.FindProperty("Source") is { } sourceSelector)
        {
            unique.Add(sourceSelector, descriptor.Slot);
        }

        foreach (var pair in witness)
        {
            unique.TryAdd(pair.Key, pair.Value);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return new MapAddress(table, identity, witness, unique.Keys.ToArray(), "Original");
    }

    /// <summary>Binds only an actual maintenance current original for batched native comparison.</summary>
    internal static MapAddress BindCurrentOriginalAddress(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row
    )
    {
        page.RequireRow(scope, row);
        var protection = scope.Protection;
        Validate(protection, generation, page.Source, page.Root);
        var table = protection.Table(GraphAdjacencyTableRole.CompactOriginal);
        var decoder = table.RequireOriginalWitness(page, row);
        var identity = Scope(protection, table, generation);

        if (protection.Descriptor.IsMultigraph)
        {
            Canonical(identity, table, "L", page.Source.Key!, page.Root.Components(page.Source.Key!, row));
        }

        var qualification = Scope(protection, table, generation)
            .Keys
            .ToList();

        if (table.Metadata.FindProperty("Source") is { } selector)
        {
            identity.Add(selector, decoder.Slot);
            qualification.Add(selector);
        }

        qualification.AddRange(decoder.WitnessTuple.Select(property => property.Metadata));

        return MapAddress.FromCurrentOriginal(
            table,
            identity,
            qualification
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            scope,
            generation,
            page,
            row,
            decoder);
    }

    /// <summary>Shares complete node identity/witness binding between allocation and read-only consumers.</summary>
    private static async ValueTask<(MySqlGraphMutationTable Table, Dictionary<IProperty, object?> Identity,
        Dictionary<IProperty, object?> Witness)> BindNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        var bound = BindNode(protection, generation, source, root, row);
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
            .ConfigureAwait(false);

        return (bound.Table, bound.Identity, bound.Witness);
    }

    private static MapAddress BindNode(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        Validate(protection, generation, source, root);

        return BindNodeAddress(protection, generation, source, root, row);
    }

    /// <summary>Builds the shared address after the caller proves its distinct generation capability.</summary>
    private static MapAddress BindNodeAddress(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
            || source.Key is null)
        {
            throw Invalid("A compact node requires an actual declared node population.");
        }

        var table = protection.Table(GraphAdjacencyTableRole.CompactNode);
        var descriptor = EndpointDescriptor(protection, source, GraphAdjacencyEndpointSide.Node);

        // WHY: A compiler-deduplicated direct alias can have a different source path. Admission
        // follows its actual metadata/coordinate binding, never a newly invented path-equality rule.
        var identity = Scope(protection, table, generation);
        Canonical(identity, table, "N", source.Key, root.Components(source.Key, row));
        var witness = ReadWitness(
            descriptor.PrincipalTuple,
            descriptor.WitnessTuple,
            descriptor.PrincipalTable,
            root,
            row);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return new MapAddress(table, identity, witness, identity.Keys.ToArray(), "Node");
    }

    /// <summary>Binds only an actual maintenance current node for batched native comparison.</summary>
    internal static MapAddress BindCurrentNodeAddress(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row
    )
    {
        page.RequireRow(scope, row);

        return BindNode(scope.Protection, generation, page.Source, page.Root, row);
    }

    /// <summary>Selects the existing compiler-equivalent endpoint witness for one actual node population.</summary>
    internal static GraphAdjacencyEndpointWitnessDescriptor EndpointDescriptor(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        GraphAdjacencyEndpointSide side
    ) => protection.Descriptor.Adjacency!.Endpoints.SingleOrDefault(endpoint => endpoint.Side == side
            && endpoint.PrincipalEntityName == source.Metadata.Name
            && source.Key is { } key
            && SameDeclaredKey(
                endpoint.CanonicalKey,
                key,
                StoreObjectIdentifier.Table(source.Metadata.GetTableName()!, source.Metadata.GetSchema())))
        ?? throw Invalid("The actual node source has no matching complete endpoint decoder.");
}
