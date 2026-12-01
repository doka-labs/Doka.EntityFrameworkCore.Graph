namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalVersions
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async Task RequireProofAsync(
        GraphRelationalMutationStore store,
        GraphVersionProof supplied,
        GraphVersionProof actual,
        CancellationToken cancellationToken
    )
    {
        if (supplied.Entity != actual.Entity
            || supplied.Property != actual.Property
            || supplied.Address.Count != actual.Address.Count
            || supplied.Value is null
            || actual.Value is null)
        {
            throw Conflict("The supplied optimistic component has another actual storage owner.");
        }

        var metadata = store.Binding.Context.Model.FindEntityType(actual.Entity)
            ?? throw Invalid("The actual optimistic proof metadata is absent.");

        var address = new Dictionary<IProperty, object?>(actual.Address.Count);
        var expected = new Dictionary<IProperty, object?>(actual.Address.Count + 1);

        for (var index = 0; index < actual.Address.Count; index++)
        {
            var observed = actual.Address[index];
            var requested = supplied.Address[index];

            if (observed.Property != requested.Property)
            {
                throw Conflict("The supplied component has another complete physical address projection.");
            }

            var property = metadata.FindProperty(observed.Property)
                ?? throw Invalid("The actual proof address component is absent.");

            address.Add(property, Model(property, observed.Value));
            expected.Add(property, Model(property, requested.Value));
        }

        var stamp = metadata.FindProperty(actual.Property)
            ?? throw Invalid("The actual proof stamp component is absent.");

        if (expected.ContainsKey(stamp))
        {
            throw Invalid("A proof stamp cannot replace a physical address coordinate.");
        }

        expected.Add(stamp, Model(stamp, supplied.Value));
        using var current = await store
            .ReadPhysicalRowAsync(metadata, address, cancellationToken)
            .ConfigureAwait(false);

        if (current is null
            || !await store
                .MatchAsync(current, expected, cancellationToken)
                .ConfigureAwait(false))
        {
            throw Conflict("The supplied version or incarnation no longer matches its protected native owner.");
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async Task RequireIdentityAsync(
        GraphRelationalMutationStore store,
        GraphVersionIdentity supplied,
        GraphVersionIdentity actual,
        CancellationToken cancellationToken
    )
    {
        if (supplied.Source != actual.Source
            || supplied.Values.Count != actual.Values.Count)
        {
            throw Conflict("The supplied canonical identity has another declared source shape.");
        }

        var source = store.Binding.Descriptor.Sources.SingleOrDefault(candidate => candidate.Path == actual.Source)
            ?? throw Invalid("The actual canonical proof source is absent.");

        var key = source.Key ?? throw Invalid("The actual canonical proof key is absent.");
        var values = new object?[key.Components.Count];
        var observed = new object?[values.Length];
        var mappings = store.Binding.Context.GetService<IRelationalTypeMappingSource>();

        for (var index = 0; index < values.Length; index++)
        {
            var component = key.Components[index];

            if (supplied.Values[index].Property != actual.Values[index].Property
                || actual.Values[index].Property != GraphMutationVersionIdentity.CoordinateName(component, index))
            {
                throw Conflict("The transported canonical identity has another coordinate declaration.");
            }

            var mapping = component.Property?.Metadata.GetRelationalTypeMapping()
                ?? GraphRelationalProjection.NativeMapping(component, mappings);

            values[index] = Model(mapping, supplied.Values[index].Value);
            observed[index] = Model(mapping, actual.Values[index].Value);
        }

        var currentKey = GraphRelationalProjection.Compose(key, observed);
        var suppliedKey = GraphRelationalProjection.Compose(key, values);
        using var owner = await GraphRelationalMutationRows
            .FindAsync(
                store,
                store.GraphKey,
                source.Kind,
                GraphSourceKey.FromTracked(key.CanonicalType, currentKey),
                cancellationToken)
            .ConfigureAwait(false);

        if (owner is null
            || !await GraphRelationalMutationRows
                .KeyMatchesAsync(
                    store,
                    owner,
                    key,
                    GraphSourceKey.FromTracked(key.CanonicalType, suppliedKey),
                    cancellationToken)
                .ConfigureAwait(false))
        {
            throw Conflict("The supplied canonical identity differs from its actual native owner.");
        }
    }

    // WHY: Graph coordinates carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Validates the transported graph layout; null when the binding has one fixed instance.</summary>
    private static GraphInstanceKey? RequestedGraph(
        GraphRelationalMutationStore store,
        GraphVersionState supplied,
        GraphVersionState actual
    )
    {
        var shape = GraphShape(store);

        if (shape is null)
        {
            if (supplied.Graph.Count != 0)
            {
                throw Conflict("A fixed-instance proof cannot carry another mapped graph identity.");
            }

            return null;
        }

        if (shape.Components.Count != supplied.Graph.Count
            || actual.Graph.Count != supplied.Graph.Count)
        {
            throw Conflict("The supplied graph identity has another complete coordinate layout.");
        }

        var mappings = store.Binding.Context.GetService<IRelationalTypeMappingSource>();
        var values = new object?[shape.Components.Count];

        for (var index = 0; index < values.Length; index++)
        {
            var component = shape.Components[index];

            if (supplied.Graph[index].Property != GraphMutationVersionIdentity.CoordinateName(component, index))
            {
                throw Conflict("The transported graph key has another canonical coordinate layout.");
            }

            var mapping = component.Property?.Metadata.GetRelationalTypeMapping()
                ?? GraphRelationalProjection.NativeMapping(component, mappings);

            values[index] = Model(mapping, supplied.Graph[index].Value);
        }

        return GraphInstanceKey.FromTracked(
            shape.CanonicalType,
            GraphRelationalProjection.Compose(shape, values));
    }

    private static async Task RequireGraphAsync(
        GraphRelationalMutationStore store,
        GraphVersionState supplied,
        GraphVersionState actual,
        CancellationToken cancellationToken
    )
    {
        if (RequestedGraph(store, supplied, actual) is not { } requested)
        {
            return;
        }

        // WHY: Keep ordered index access to validate graph membership before accepting the read.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < store.Binding.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = store.Binding.Descriptor.Sources[sourceIndex];

            if (source.GraphKey is not { } graph)
            {
                continue;
            }

            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    null,
                    cancellationToken,
                    maximumRows: 1)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (!await GraphRelationalMutationRows
                        .KeyMatchesAsync(store, row, graph, requested, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Conflict("The supplied proof belongs to another actual native graph instance.");
                    }

                    return;
                }
            }
        }

        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, null);
            using var current = await PrivateAsync(store, null, cancellationToken)
                .ConfigureAwait(false);

            if (current is not null
                && await GraphRelationalMutationRows
                    .KeyMatchesAsync(
                        store,
                        current,
                        binding.Source.GraphKey!,
                        requested,
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                return;
            }
        }

        throw Conflict("The supplied graph identity has no current protected native witness.");
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static object? Model(
        IProperty property,
        object? provider
    ) => Model(property.GetRelationalTypeMapping(), provider);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static object? Model(
        RelationalTypeMapping mapping,
        object? provider
    )
    {
        var type = Nullable.GetUnderlyingType(mapping.Converter?.ProviderClrType ?? mapping.ClrType)
            ?? mapping.Converter?.ProviderClrType ?? mapping.ClrType;

        if (provider is not null
            && !type.IsInstanceOfType(provider))
        {
            throw Conflict("A transported proof scalar has another actual native representation.");
        }

        return mapping.Converter is { } converter
            ? converter.ConvertFromProvider(provider)
            : GraphScalarValueCodec.Clone(provider);
    }
}
