namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    private IEnumerable<DatabaseImageScope> DatabaseImageScopes()
    {
        var definition = Binding.Descriptor;
        var included = new HashSet<IEntityType>(ReferenceEqualityComparer.Instance);

        // WHY: Yield indexed declared sources while recording their metadata in the shared inclusion set.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];
            included.Add(source.Metadata);
            yield return new DatabaseImageScope(source, null);
        }

        if (definition.PrivateInstanceProofs is not null)
        {
            var proof = GraphPrivateProofSchema.Bind(definition, null);
            included.Add(proof.Source.Metadata);
            yield return PrivateDatabaseImageScope(proof);
        }

        // WHY: Inspect indexed source declarations for their private proof scopes after the original source pass.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            if (definition.Sources[index].PrivateProofs is null)
            {
                continue;
            }

            var proof = GraphPrivateProofSchema.Bind(definition, definition.Sources[index]);
            included.Add(proof.Source.Metadata);
            yield return PrivateDatabaseImageScope(proof);
        }

        if (definition.Adjacency is { } adjacency)
        {
            // WHY: Resolve indexed adjacency tables against the bound context before yielding their image scopes.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < adjacency.Tables.Count; index++)
            {
                var metadata = Binding.Context.Model.FindEntityType(adjacency.Tables[index].EntityName)
                    ?? throw Invariant("A database before-image lost its declared adjacency metadata.");

                var source = GraphRelationalMutationPhysicalSources.Get(definition, metadata);
                included.Add(metadata);
                yield return new DatabaseImageScope(source, GraphRelationalAdjacencyState.Scope(this, source));
            }
        }

        // WHY: Explicit Host dependency domains can have no graph coordinate. Their declared
        // finite physical closure is the authority; unrelated installed reader namespaces are not.
        // Inspect indexed Host proof declarations before processing each declaration's dependency inventory.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.HostReadProofs.Count; index++)
        {
            var dependencies = definition.HostReadProofs[index].Dependencies;

            // WHY: Yield indexed Host dependencies only when their metadata first enters the inclusion set.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var dependency = 0; dependency < dependencies.Count; dependency++)
            {
                var metadata = dependencies[dependency].Metadata;

                if (included.Add(metadata))
                {
                    yield return new DatabaseImageScope(
                        GraphRelationalMutationPhysicalSources.Get(definition, metadata),
                        null);
                }
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private DatabaseImageScope PrivateDatabaseImageScope(
        GraphPrivateProofSchema.Binding binding
    )
    {
        var values = new Dictionary<IProperty, object?>();

        // WHY: Bind indexed proof origins according to their declared coordinate use.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.Origins.Count; index++)
        {
            var coordinate = binding.Origins[index];

            switch (coordinate.Uses[0])
            {
                case GraphPrivateProofSchema.GraphOrigin graph:
                    values.Add(
                        coordinate.Stored,
                        graph.Key is null
                            ? GraphKey.UntypedValue
                            : GraphKey
                                .Split(graph.Key)[graph.Component!.Index]);

                    break;
                case GraphPrivateProofSchema.LiteralOrigin literal:
                    values.Add(coordinate.Stored, literal.Literal.Value);

                    break;
            }
        }

        // WHY: Private addresses may share graph and owner coordinates or use a fixed literal slot.
        // Their authoritative origin layout supplies scope; a fabricated inverse graph key does not.
        return new DatabaseImageScope(
            GraphRelationalMutationPhysicalSources.Get(
                Binding.Descriptor,
                binding.Source.Metadata),
            values);
    }

    private IQueryable DatabaseImageRoot(
        GraphSourceDescriptor source
    )
    {
        var root = GraphRelationalSourceQuery.Root(Binding.Context, source.Metadata);
        root = root.Provider.CreateQuery(
            Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters),
                [source.Metadata.ClrType],
                root.Expression));

        var row = Expression.Parameter(root.ElementType, "imagePhysicalScope");
        var predicate = true switch
        {
            _ when GraphRelationalNativeGraphDomains.Needs(source) => GraphRelationalNativeGraphDomains.ScopePredicate(
                source,
                row,
                GraphKey,
                _nativeDomains),
            _ when source.GraphKey is { } graph => GraphRelationalProjection.EqualComponents(
                graph,
                row,
                GraphKey.Split(graph)),
            _ => Expression.Constant(true),
        };

        if (source.GraphKey is null
            && GraphSourceScope.IsAuxiliary(source.Kind))
        {
            var parent = GraphSourceScope
                .Resolve(Binding.Descriptor, source)[1];

            var parentRow = Expression.Parameter(parent.Metadata.ClrType, "imagePhysicalParent");
            var match = GraphRelationalCanonicalIdentity.FeatureOwner(
                Binding.Descriptor,
                parent,
                parentRow,
                GraphSourceScope.OwnerRole(source),
                row,
                DatabaseImageRoot);

            predicate = Expression.AndAlso(
                predicate,
                GraphRelationalSourceQuery.Any(
                    DatabaseImageRoot(parent),
                    Expression.Lambda(match, parentRow)));
        }

        return GraphRelationalSourceQuery.Where(root, Expression.Lambda(predicate, row));
    }

    private async IAsyncEnumerable<IQueryable> DatabaseImageRootsAsync(
        DatabaseImageScope scope,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await EnsureNativeDomainsAsync(scope.Source, cancellationToken)
            .ConfigureAwait(false);

        if (Binding.Descriptor.Sources.Any(source => ReferenceEquals(source, scope.Source))
            && GraphSourceScope.RequiresOwnerImage(Binding.Descriptor, scope.Source))
        {
            var parent = GraphSourceScope
                .Resolve(Binding.Descriptor, scope.Source)[1];

            var role = GraphSourceScope.OwnerRole(scope.Source);

            await foreach (var parentRoot in DatabaseImageRootsAsync(
                    new DatabaseImageScope(parent, null),
                    cancellationToken)

                // WHY: DatabaseImageRootsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                await foreach (var parentRow in ReadRootAsync(parent, parentRoot, cancellationToken)

                    // WHY: ReadRootAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using var owner = parentRow;
                    var key = await OwnerKeyAsync(owner, cancellationToken)
                        .ConfigureAwait(false);

                    var raw = GraphRelationalSourceQuery.Root(Binding.Context, scope.Source.Metadata);
                    raw = raw.Provider.CreateQuery(
                        Expression.Call(
                            typeof(EntityFrameworkQueryableExtensions),
                            nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters),
                            [scope.Source.Metadata.ClrType],
                            raw.Expression));

                    var selected = await KeyRootAsync(raw, scope.Source, role.KeyBinding!, key, cancellationToken)
                        .ConfigureAwait(false);

                    if (selected is not null)
                    {
                        yield return selected;
                    }
                }
            }

            yield break;
        }

        var root = DatabaseImageRoot(scope.Source);

        if (scope.Predicates is not null)
        {
            root = Where(root, scope.Predicates);
        }

        yield return root;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private sealed record DatabaseImageScope(
        GraphSourceDescriptor Source,
        IReadOnlyDictionary<IProperty, object?>? Predicates
    );
}
