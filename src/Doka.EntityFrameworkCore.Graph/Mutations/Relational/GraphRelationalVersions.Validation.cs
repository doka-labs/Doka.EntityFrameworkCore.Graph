namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalVersions
{
    /// <summary>Reports every inspected semantic violation without hiding later selected proof owners.</summary>
    internal static async Task InspectAsync(
        GraphRelationalMutationStore store,
        Action<string> issue,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            await CheckAsync(
                    issue,
                    operationCancellationToken =>
                        RequirePrivateInitializedAsync(store, null, operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to inspect frozen source bindings in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.PrivateProofs is null
                && source.Roles.All(role =>
                    role.Kind is not (GraphRoleKind.Version or GraphRoleKind.Incarnation)))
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
                    ReportUninitialized(source, row, issue);

                    if (source.PrivateProofs is not null)
                    {
                        await CheckAsync(
                                issue,
                                operationCancellationToken =>
                                    RequirePrivateInitializedAsync(store, row, operationCancellationToken),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            if (source.PrivateProofs is not null)
            {
                var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, source);
                var physical = GraphRelationalMutationPhysicalSources.Get(
                    store.Binding.Descriptor,
                    binding.Source.Metadata);

                var graphAddress = binding.Source.GraphKey is { } graphKey
                    ? await store
                        .BindKeyAsync(physical, graphKey, store.GraphKey, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A configured private proof graph address cannot represent its owner.")
                    : null;

                await foreach (var proof in store
                    .ReadScanRowsAsync(physical, graphAddress, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (proof)
                    {
                        await CheckAsync(
                                issue,
                                async operationCancellationToken =>
                                {
                                    RequireComponents(binding, proof);

                                    if (!await HasOwnerAsync(store, source, binding, proof, operationCancellationToken)
                                        .ConfigureAwait(false))
                                    {
                                        issue("A private proof has no actual live owner in its configured source.");
                                    }
                                },
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private static async Task CheckAsync(
        Action<string> issue,
        Func<CancellationToken, Task> check,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await check(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GraphMutationRejectedException failure)
        {
            issue(failure.Message);
        }
    }

    private static void ReportUninitialized(
        GraphSourceDescriptor source,
        GraphRelationalMutationRow row,
        Action<string> issue
    )
    {
        // WHY: Keep ordered index access to inspect frozen source bindings in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
        {
            var role = source.Roles[roleIndex];

            if (role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation
                && row.Value(
                    role.Properties.Single()
                        .Metadata) is null)
            {
                issue("A configured Host version or incarnation is uninitialized.");
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask<bool> HasOwnerAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphPrivateProofSchema.Binding binding,
        GraphRelationalMutationRow proof,
        CancellationToken cancellationToken
    )
    {
        GraphKeyDescriptor? key = null;
        GraphKeyValue? value = null;
        IReadOnlyDictionary<IProperty, object?>? predicates = null;

        if (binding.OwnerCoordinates.Count != 0)
        {
            predicates = OwnerPredicates(binding, proof);
        }
        else if (source.Key is { } named
            && binding.Source.Key is { } stored)
        {
            key = named;
            value = await store
                .ReadKeyAsync(proof, stored, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (source.Kind is GraphSourceKind.Edge)
        {
            var from = await store
                .ReadKeyAsync(proof, binding.Source.SourceKey!, cancellationToken)
                .ConfigureAwait(false);

            var to = await store
                .ReadKeyAsync(proof, binding.Source.TargetKey!, cancellationToken)
                .ConfigureAwait(false);

            var kind = DeclaredKind(store);

            if (binding.Source.EdgeKind is { } property)
            {
                var directed = await MatchKindAsync(
                        store,
                        source,
                        proof,
                        property,
                        EdgeKind.Directed,
                        cancellationToken)
                    .ConfigureAwait(false);

                var undirected = await MatchKindAsync(
                        store,
                        source,
                        proof,
                        property,
                        EdgeKind.Undirected,
                        cancellationToken)
                    .ConfigureAwait(false);

                kind = UniqueKind(directed, undirected);
            }

            predicates = await GraphRelationalMutationRows
                .StructureAsync(
                    store,
                    source,
                    store.GraphKey,
                    null,
                    from,
                    to,
                    kind,
                    cancellationToken)
                .ConfigureAwait(false);

            if (predicates is null)
            {
                return false;
            }
        }

        await foreach (var owner in store
            .ReadRowsAsync(
                source,
                key,
                value,
                predicates,
                cancellationToken,
                maximumRows: 1)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            owner.Dispose();

            return true;
        }

        return false;
    }

    // WHY: Owner coordinates carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static Dictionary<IProperty, object?> OwnerPredicates(
        GraphPrivateProofSchema.Binding binding,
        GraphRelationalMutationRow proof
    ) => binding.OwnerCoordinates.ToDictionary(
        coordinate => coordinate.Owner,
        coordinate => proof.Value(coordinate.Stored));

    private static EdgeKind DeclaredKind(
        GraphRelationalMutationStore store
    ) => store.Binding.Descriptor.Kind is GraphKind.Undirected
        ? EdgeKind.Undirected
        : EdgeKind.Directed;

    private static EdgeKind UniqueKind(
        bool directed,
        bool undirected
    ) => directed != undirected
        ? directed
            ? EdgeKind.Directed
            : EdgeKind.Undirected
        : throw Invalid("A private simple-edge proof has no unique structural direction.");

    // WHY: A kind constant carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as object.
    private static ValueTask<bool> MatchKindAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationRow proof,
        GraphPropertyDescriptor property,
        EdgeKind expected,
        CancellationToken cancellationToken
    ) => store.MatchAsync(
        proof,
        new Dictionary<IProperty, object?>
        {
            [property.Metadata] = GraphRelationalOriginalIdentity.KindConstant(source, expected)
                .Value,
        },
        cancellationToken);
}
