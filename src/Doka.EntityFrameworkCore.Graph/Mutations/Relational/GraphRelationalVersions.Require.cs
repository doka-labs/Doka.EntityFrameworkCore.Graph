namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalVersions
{
    private static readonly ConditionalWeakTable<GraphRelationalMutationStore, Consumed> s_consumption = new();

    internal static async ValueTask RequireAsync(
        GraphRelationalMutationStore store,
        IReadOnlyList<GraphVersionState> expected,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    )
    {
        if (expected.Count == 0
            && store.Binding.Descriptor.PrivateInstanceProofs is null
            && store.Binding.Descriptor.Sources.All(source => !(source.PrivateProofs is not null
                || (source.Kind is GraphSourceKind.Instance
                    && source.Roles.Any(sourceRole =>
                        sourceRole.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)))))
        {
            return;
        }

        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            await RequirePrivateInitializedAsync(store, null, cancellationToken)
                .ConfigureAwait(false);
        }

        await PrepareInstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        using var instance = await InstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        if (instance?.Source.PrivateProofs is not null)
        {
            await RequirePrivateInitializedAsync(store, instance, cancellationToken)
                .ConfigureAwait(false);
        }

        using var owner = role switch
        {
            GraphVersionRole.Edge when ownerKey is not null => await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    GraphSourceKind.Edge,
                    ownerKey,
                    cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Node when ownerKey is not null => await GraphRelationalMutationRows
                .FindNodeAsync(
                    store,
                    store.GraphKey,
                    ownerKey,
                    cancellationToken)
                .ConfigureAwait(false),
            _ => null,
        };

        if (owner?.Source.PrivateProofs is not null)
        {
            await RequirePrivateInitializedAsync(store, owner, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to validate transported requirements in their supplied order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < expected.Count; index++)
        {
            var requirement = expected[index];

            if (requirement.Role is not GraphVersionRole.Instance
                && requirement.Role != role)
            {
                throw Conflict("The supplied optimistic proof addresses another logical owner role.");
            }

            if (!store.Binding.ReferenceDomain.Equals(requirement.Domain))
            {
                throw Conflict("The supplied optimistic proof belongs to another captured graph store or definition.");
            }

            if (requirement.Role is GraphVersionRole.Instance
                && s_consumption.TryGetValue(store, out var consumed)
                && consumed.Values.ContainsKey(requirement))
            {
                continue;
            }

            GraphVersionState actual;

            try
            {
                actual = await CaptureAsync(
                        store,
                        requirement.Role,
                        requirement.Role is GraphVersionRole.Instance
                            ? null
                            : ownerKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (GraphReferenceException)
            {
                throw Conflict("The supplied optimistic proof's addressed owner is no longer present.");
            }

            if (requirement.Source != actual.Source
                || requirement.Kind != actual.Kind
                || requirement.Graph.Count != actual.Graph.Count
                || requirement.LogicalIdentity.Count != actual.LogicalIdentity.Count)
            {
                throw Conflict("The supplied proof has another complete logical owner identity.");
            }

            await RequireProofAsync(store, requirement.Version, actual.Version, cancellationToken)
                .ConfigureAwait(false);

            await RequireProofAsync(store, requirement.Incarnation, actual.Incarnation, cancellationToken)
                .ConfigureAwait(false);

            if (requirement.InstanceIncarnation is null != actual.InstanceIncarnation is null)
            {
                throw Conflict("The supplied proof has another graph-instance incarnation requirement.");
            }

            if (requirement.InstanceIncarnation is { } supplied
                && actual.InstanceIncarnation is { } observed)
            {
                await RequireProofAsync(store, supplied, observed, cancellationToken)
                    .ConfigureAwait(false);
            }

            for (var identity = 0; identity < actual.LogicalIdentity.Count; identity++)
            {
                await RequireIdentityAsync(
                        store,
                        requirement.LogicalIdentity[identity],
                        actual.LogicalIdentity[identity],
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await RequireGraphAsync(store, requirement, actual, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Native graph equality and the exact transported coordinate layout are separate checks.
            // WHY: Compare aligned transported graph coordinates directly before accepting the version proof.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var field = 0; field < actual.Graph.Count; field++)
            {
                if (requirement.Graph[field].Property != actual.Graph[field].Property)
                {
                    throw Conflict("The transported graph key has another canonical coordinate layout.");
                }
            }

            if (requirement.Role is GraphVersionRole.Instance)
            {
                var state = s_consumption.GetValue(store, static _ => new Consumed());
                store.Execution.Retain(1);

                try
                {
                    if (!state.Values.TryAdd(requirement, store.Execution))
                    {
                        store.Execution.Release(1);
                    }
                }
                catch
                {
                    store.Execution.Release(1);

                    throw;
                }
            }
        }
    }

    internal static void Close(
        GraphRelationalMutationStore store
    )
    {
        if (s_consumption.TryGetValue(store, out var state))
        {
            s_consumption.Remove(store);
            state.InstanceBefore?.Dispose();
            state.InstanceBefore = null;

            foreach (var execution in state.Values.Values)
            {
                execution.Release(1);
            }

            state.Values.Clear();
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask RequireProofAsync(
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
    private static async ValueTask RequireIdentityAsync(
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

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask RequireGraphAsync(
        GraphRelationalMutationStore store,
        GraphVersionState supplied,
        GraphVersionState actual,
        CancellationToken cancellationToken
    )
    {
        var shape = store
            .Binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        if (shape is null)
        {
            if (supplied.Graph.Count != 0)
            {
                throw Conflict("A fixed-instance proof cannot carry another mapped graph identity.");
            }

            return;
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

        var requested = GraphInstanceKey.FromTracked(
            shape.CanonicalType,
            GraphRelationalProjection.Compose(shape, values));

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

    private static GraphMutationRejectedException Conflict(
        string message
    ) => new(GraphMutationRejectionReason.VersionConflict, message);

    private sealed class Consumed
    {
        internal GraphRelationalMutationRow? InstanceBefore { get; set; }
        internal bool Ending { get; set; }

        internal Dictionary<GraphVersionState, GraphExecutionScope> Values { get; } =
            new(ReferenceEqualityComparer.Instance);
    }
}
