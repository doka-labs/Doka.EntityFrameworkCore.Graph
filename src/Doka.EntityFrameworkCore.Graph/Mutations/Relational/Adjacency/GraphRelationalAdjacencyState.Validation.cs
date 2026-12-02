namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>
    /// Checks both authoritative-to-derived and derived-to-authoritative coverage in bounded native pages.
    /// </summary>
    private static Task RequirePopulationAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        CancellationToken cancellationToken
    ) => InspectPopulationAsync(store, generation, null, cancellationToken);

    /// <summary>Completes every selected row check while a report retains only its bounded issue sample.</summary>
    internal static async Task InspectPopulationAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        Action<string>? issue,
        CancellationToken cancellationToken
    )
    {
        if (await store
            .TryValidateAdjacencyPopulationAsync(generation, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        var sources = store.Binding.Descriptor.Sources;

        // WHY: Keep ordered index access to validate stored populations in their frozen source and table order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (!Structural(source))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    try
                    {
                        if (source.Kind is GraphSourceKind.Edge)
                        {
                            await RequireOriginalAsync(store, generation, row, cancellationToken)
                                .ConfigureAwait(false);
                        }
                        else if (Has(store, GraphAdjacencyTableRole.CompactNode))
                        {
                            _ = await NodeAsync(store, generation, row, false, cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }
                    catch (GraphException failure) when (issue is not null && IsStoredViolation(failure))
                    {
                        issue("An authoritative original is not represented by its complete derived native witness.");
                    }
                }
            }
        }

        // WHY: Use indexed traversal of the role list to validate stored populations in their frozen source and table
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < store.Binding.Descriptor.Adjacency!.Tables.Count; roleIndex++)
        {
            var role = store.Binding.Descriptor.Adjacency!.Tables[roleIndex];

            if (role.Role is GraphAdjacencyTableRole.Scope or GraphAdjacencyTableRole.Generation)
            {
                continue;
            }

            var table = Table(store, role.Role);

            await foreach (var stored in store
                .ReadScanRowsAsync(
                    table,
                    Scope(store, table, generation),
                    cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (stored)
                {
                    try
                    {
                        await RequireStoredAsync(store, role.Role, stored, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (GraphException failure) when (issue is not null && IsStoredViolation(failure))
                    {
                        issue("A derived native witness has no exact participating authoritative owner.");
                    }
                }
            }
        }
    }

    private static bool IsStoredViolation(
        GraphException failure
    ) => failure is
            GraphMutationRejectedException { Reason: GraphMutationRejectionReason.StateInvariantViolation }
            or GraphReferenceException
        || (failure.GetType() == typeof(GraphException)
            && failure.Code is GraphErrorCode.InvalidData);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>
    /// Resolves each persisted witness back to a current participating original, not merely an FK parent.
    /// </summary>
    private static async Task RequireStoredAsync(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role,
        GraphRelationalMutationRow stored,
        CancellationToken cancellationToken
    )
    {
        var generation = Number(stored, "Generation");
        var table = Table(store, GraphAdjacencyTableRole.Generation);
        using var retained = await FindAsync(store, table, Scope(store, table, generation), cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("A derived row references a generation absent from its retained scope.");

        RequireShape(store, retained, false);

        if (role is GraphAdjacencyTableRole.CompactNode)
        {
            var key = store.Binding.Descriptor.Sources.First(source =>
                    source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                .Key!;

            var parts = new object?[key.Components.Count];

            for (var index = 0; index < parts.Length; index++)
            {
                var name = "N" + index.ToString(CultureInfo.InvariantCulture);
                parts[index] = stored.Value(Property(stored.Source, name));
            }

            using var node =
                await FindNodeAsync(
                        store,
                        GraphSourceKey.FromTracked(key.CanonicalType, GraphRelationalProjection.Compose(key, parts)),
                        cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid(
                    "A compact node has no participating canonical population owner.");

            var reference = await NodeAsync(store, generation, node, false, cancellationToken)
                .ConfigureAwait(false);

            if (reference != Number(stored, "Node"))
            {
                throw Invalid("A compact node reference differs from its actual population witness.");
            }

            return;
        }

        using var original = await OriginalFromStoredAsync(store, role, stored, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("A persisted derived row has no participating authoritative original.");

        await RequireOriginalAsync(store, generation, original, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask<GraphRelationalMutationRow?> OriginalFromStoredAsync(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role,
        GraphRelationalMutationRow stored,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? witness = null;

        try
        {
            var address = stored;

            if (role is not GraphAdjacencyTableRole.CompactOriginal
                && Has(store, GraphAdjacencyTableRole.CompactOriginal))
            {
                var map = Table(store, GraphAdjacencyTableRole.CompactOriginal);
                var identity = Scope(store, map, Number(stored, "Generation"));
                var reference = stored.Source.Metadata.FindProperty("Original");

                if (reference is null)
                {
                    var owner = Table(store, GraphAdjacencyTableRole.MultiOwner);
                    var ownerIdentity = Scope(store, owner, Number(stored, "Generation"));
                    CopyLogical(ownerIdentity, owner, stored);
                    using var retainedOwner = await FindAsync(store, owner, ownerIdentity, cancellationToken)
                            .ConfigureAwait(false)
                        ?? throw Invalid("A multigraph arc has no complete logical derived owner.");

                    identity.Add(Property(map, "Original"), Number(retainedOwner, "Original"));
                }
                else
                {
                    identity.Add(Property(map, "Original"), Number(stored, "Original"));
                }

                witness = await FindAsync(store, map, identity, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A derived original reference has no complete compact witness.");

                address = witness;
            }
            else if (role is GraphAdjacencyTableRole.MultiArc)
            {
                var owner = Table(store, GraphAdjacencyTableRole.MultiOwner);
                var identity = Scope(store, owner, Number(stored, "Generation"));
                CopyLogical(identity, owner, stored);
                witness = await FindAsync(store, owner, identity, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A multigraph arc has no complete logical derived owner.");

                address = witness;
            }

            var selector = address.Source.Metadata.FindProperty("Source");
            var slot = selector is null
                ? null
                : (int?)address.Value(selector);

            var originals = store.Binding.Descriptor.Adjacency!.Originals;

            // WHY: Use indexed traversal of the decoder list to resolve original witnesses in decoder and source-path
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var decoderIndex = 0; decoderIndex < originals.Count; decoderIndex++)
            {
                var decoder = originals[decoderIndex];

                if (slot is not null
                    && slot != decoder.Slot)
                {
                    continue;
                }

                // WHY: Use indexed traversal of the path list to resolve original witnesses in decoder and source-path
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var pathIndex = 0; pathIndex < decoder.SourcePaths.Count; pathIndex++)
                {
                    var path = decoder.SourcePaths[pathIndex];

                    var source = store.Binding.Descriptor.Sources.Single(candidate => candidate.Path == path);
                    var predicates = WitnessPredicates(decoder, address);

                    await foreach (var original in store
                        .ReadRowsAsync(
                            source,
                            null,
                            null,
                            predicates,
                            cancellationToken,
                            maximumRows: 1)

                        // WHY: ReadRowsAsync already receives the same token;
                        // keep the enumeration cancellation contract explicit.
                        // ReSharper disable once RedundantWithCancellation
                        .WithCancellation(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        return original;
                    }
                }
            }

            return null;
        }
        finally
        {
            witness?.Dispose();
        }
    }

    // WHY: Witness values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static Dictionary<IProperty, object?> WitnessPredicates(
        GraphAdjacencyOriginalDescriptor decoder,
        GraphRelationalMutationRow address
    )
    {
        var predicates = new Dictionary<IProperty, object?>();

        for (var index = 0; index < decoder.ScopedPrincipalTuple.Count; index++)
        {
            var property = address.Source.Metadata.FindProperty(decoder.WitnessTuple[index].Name)
                ?? throw Invalid("A stored original omitted its selected complete witness coordinate.");

            predicates.Add(decoder.ScopedPrincipalTuple[index].Metadata, address.Value(property));
        }

        return predicates;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private static void CopyLogical(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor target,
        GraphRelationalMutationRow source
    )
    {
        foreach (var property in target.Metadata.GetProperties())
        {
            if (property.Name.Length > 1
                && property.Name[0] == 'L'
                && char.IsAsciiDigit(property.Name[1]))
            {
                values.Add(property, source.Value(Property(source.Source, property.Name)));
            }
        }
    }
}
