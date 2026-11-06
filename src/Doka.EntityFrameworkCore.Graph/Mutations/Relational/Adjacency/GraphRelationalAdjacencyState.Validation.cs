namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>
    /// Checks both authoritative-to-derived and derived-to-authoritative coverage in bounded native pages.
    /// </summary>
    internal static ValueTask RequirePopulationAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        CancellationToken token
    ) => InspectPopulationAsync(store, generation, null, token);

    /// <summary>Completes every selected row check while a report retains only its bounded issue sample.</summary>
    internal static async ValueTask InspectPopulationAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        Action<string>? issue,
        CancellationToken token
    )
    {
        if (await store
            .TryValidateAdjacencyPopulationAsync(generation, token)
            .ConfigureAwait(false))
        {
            return;
        }

        var sources = store.Binding.Descriptor.Sources;

        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (!Structural(source))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, store.GraphKey, null, token)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    try
                    {
                        if (source.Kind is GraphSourceKind.Edge)
                        {
                            await RequireOriginalAsync(store, generation, row, token)
                                .ConfigureAwait(false);
                        }
                        else if (Has(store, GraphAdjacencyTableRole.CompactNode))
                        {
                            _ = await NodeAsync(store, generation, row, false, token)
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

        foreach (var role in store.Binding.Descriptor.Adjacency!.Tables)
        {
            if (role.Role is GraphAdjacencyTableRole.Scope or GraphAdjacencyTableRole.Generation)
            {
                continue;
            }

            var table = Table(store, role.Role);

            await foreach (var stored in store
                .ReadScanRowsAsync(
                    table,
                    store.GraphKey,
                    Scope(store, table, generation),
                    token)
                .ConfigureAwait(false))
            {
                using (stored)
                {
                    try
                    {
                        await RequireStoredAsync(store, role.Role, stored, token)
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

    /// <summary>
    /// Resolves each persisted witness back to a current participating original, not merely an FK parent.
    /// </summary>
    internal static async ValueTask RequireStoredAsync(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role,
        GraphRelationalMutationRow stored,
        CancellationToken token
    )
    {
        var generation = Number(stored, "Generation");
        var table = Table(store, GraphAdjacencyTableRole.Generation);
        using var retained = await FindAsync(store, table, Scope(store, table, generation), token)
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

            using var node = await FindNodeAsync(store, GraphRelationalProjection.Compose(key, parts), token)
                    .ConfigureAwait(false)
                ?? throw Invalid(
                    "A compact node has no participating canonical population owner.");

            var reference = await NodeAsync(store, generation, node, false, token)
                .ConfigureAwait(false);

            if (reference != Number(stored, "Node"))
            {
                throw Invalid("A compact node reference differs from its actual population witness.");
            }

            return;
        }

        using var original = await OriginalFromStoredAsync(store, role, stored, token)
                .ConfigureAwait(false)
            ?? throw Invalid("A persisted derived row has no participating authoritative original.");

        await RequireOriginalAsync(store, generation, original, token)
            .ConfigureAwait(false);
    }

    private static async ValueTask<GraphRelationalMutationRow?> OriginalFromStoredAsync(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role,
        GraphRelationalMutationRow stored,
        CancellationToken token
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
                    using var retainedOwner = await FindAsync(store, owner, ownerIdentity, token)
                            .ConfigureAwait(false)
                        ?? throw Invalid("A multigraph arc has no complete logical derived owner.");

                    identity.Add(Property(map, "Original"), Number(retainedOwner, "Original"));
                }
                else
                {
                    identity.Add(Property(map, "Original"), Number(stored, "Original"));
                }

                witness = await FindAsync(store, map, identity, token)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A derived original reference has no complete compact witness.");

                address = witness;
            }
            else if (role is GraphAdjacencyTableRole.MultiArc)
            {
                var owner = Table(store, GraphAdjacencyTableRole.MultiOwner);
                var identity = Scope(store, owner, Number(stored, "Generation"));
                CopyLogical(identity, owner, stored);
                witness = await FindAsync(store, owner, identity, token)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A multigraph arc has no complete logical derived owner.");

                address = witness;
            }

            var selector = address.Source.Metadata.FindProperty("Source");
            var slot = selector is null
                ? null
                : (int?)address.Value(selector);

            foreach (var decoder in store.Binding.Descriptor.Adjacency!.Originals)
            {
                if (slot is not null
                    && slot != decoder.Slot)
                {
                    continue;
                }

                foreach (var path in decoder.SourcePaths)
                {
                    var source = store.Binding.Descriptor.Sources.Single(candidate => candidate.Path == path);
                    var predicates = new Dictionary<IProperty, object?>();

                    for (var index = 0; index < decoder.ScopedPrincipalTuple.Count; index++)
                    {
                        var property = address.Source.Metadata.FindProperty(decoder.WitnessTuple[index].Name)
                            ?? throw Invalid("A stored original omitted its selected complete witness coordinate.");

                        predicates.Add(decoder.ScopedPrincipalTuple[index].Metadata, address.Value(property));
                    }

                    await foreach (var original in store
                        .ReadRowsAsync(
                            source,
                            store.GraphKey,
                            null,
                            null,
                            predicates,
                            token,
                            maximumRows: 1)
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
