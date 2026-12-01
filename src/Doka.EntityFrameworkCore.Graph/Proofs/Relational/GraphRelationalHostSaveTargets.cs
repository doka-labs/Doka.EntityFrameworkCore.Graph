namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves finite frozen Host coordinates while preserving native equality and graph identity.</summary>
internal sealed partial class GraphRelationalHostSaveTargets : IDisposable
{
    private readonly Dictionary<GraphModelDescriptor, GraphBinding> _bindings;

    private readonly Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphRelationalMutationStoreBinding>>
        _entries;

    private readonly GraphHostMutationPlan _plan;
    private readonly List<GraphRelationalMutationStoreBinding> _targets;
    private long _reserved;

    public GraphRelationalHostSaveTargets(
        GraphHostMutationPlan plan
    )
    {
        _plan = plan;
        _bindings = new Dictionary<GraphModelDescriptor, GraphBinding>(ReferenceEqualityComparer.Instance);
        _targets = [];
        _entries =
            new Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphRelationalMutationStoreBinding>>(
                ReferenceEqualityComparer.Instance);
    }

    internal IReadOnlyList<GraphRelationalMutationStoreBinding> Targets => _targets;

    public void Dispose()
    {
        _targets.Clear();
        _entries.Clear();
        _bindings.Clear();
        _plan.Execution.Release(_reserved);
        _reserved = 0;
    }

    internal GraphBinding Binding(
        GraphModelDescriptor definition
    )
    {
        if (!_bindings.TryGetValue(definition, out var binding))
        {
            binding = GraphBinding.Create(_plan.Rental.Context, definition.AccessType);
            _bindings.Add(definition, binding);
        }

        return binding;
    }

    internal async Task ResolveAsync(
        GraphRelationalReadPlatform platform,
        GraphRelationalMutationStore? active,
        CancellationToken cancellationToken
    )
    {
        if (active is not null)
        {
            Add(active.Binding, active.GraphKey.UntypedValue);
        }

        GraphRelationalReadSession? owner = null;

        try
        {
            // WHY: Keep ordered index access to resolve admitted entry and domain targets in their retained order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _plan.Domains.Count; index++)
            {
                var domain = _plan.Domains[index];
                var binding = Binding(domain.Binding.Definition);

                if (!domain.Binding.RequiresOwnerResolution)
                {
                    Add(
                        binding,
                        GraphRelationalProjection.Compose(domain.Binding.InputKey, domain.Components),
                        domain.Entry);

                    continue;
                }

                var session = active?.ReadSession
                    ?? (owner ??= await platform
                        .OpenSessionAsync(
                            binding,
                            _plan.Execution,
                            cancellationToken)
                        .ConfigureAwait(false));

                await ResolveParentAsync(session, platform, domain, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: Keep ordered index access to resolve admitted entry and domain targets in their retained order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _plan.Entries.Count; index++)
            {
                var entry = _plan.Entries[index];

                // WHY: Keep ordered index access to resolve admitted entry and domain targets in their retained order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var selected = 0; selected < entry.AdjacencyBindings.Count; selected++)
                {
                    var mapped = entry.AdjacencyBindings[selected];
                    var binding = Binding(mapped.Definition);

                    if (!TryAddDirect(binding, mapped, entry))
                    {
                        // WHY: Inherited graph scopes are resolved by their declared proof-domain links.
                        // Auxiliary feature/adjacency owners are resolved from their actual parent below.
                        var session = active?.ReadSession
                            ?? (owner ??= await platform
                                .OpenSessionAsync(
                                    binding,
                                    _plan.Execution,
                                    cancellationToken)
                                .ConfigureAwait(false));

                        await ResolveInheritedEntryAsync(session, platform, binding, mapped, entry, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            if (owner is not null)
            {
                await owner
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>Adds the fixed or directly keyed graph targets; false when the scope is inherited.</summary>
    private bool TryAddDirect(
        GraphBinding binding,
        GraphHostAdjacencyBinding mapped,
        GraphHostMutationPlan.EntrySnapshot entry
    )
    {
        if (binding.Descriptor.FixedInstanceKey is { } fixedKey)
        {
            Add(binding, fixedKey.UntypedValue, entry);

            return true;
        }

        var key = mapped.Source.GraphKey
            ?? (mapped.Source.Kind is GraphSourceKind.Instance
                ? mapped.Source.Key
                : null);

        if (key is null)
        {
            return false;
        }

        if (entry.State is not EntityState.Added)
        {
            Add(binding, Compose(entry, mapped.Properties, key, original: true), entry);
        }

        if (entry.State is not EntityState.Deleted)
        {
            Add(binding, Compose(entry, mapped.Properties, key, original: false), entry);
        }

        return true;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private async Task ResolveAsync(
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        GraphBinding binding,
        IReadOnlyList<GraphSourceDescriptor> chain,
        IReadOnlyList<object?> input,
        GraphHostMutationPlan.EntrySnapshot entry,
        CancellationToken cancellationToken
    )
    {
        await session
            .RequireReadViewAsync(
                chain
                    .Select(source => source.Metadata)
                    .ToArray(),
                cancellationToken)
            .ConfigureAwait(false);

        var parent = chain[1];
        var graphKey = chain
                .Select(source => source.GraphKey)
                .FirstOrDefault(key => key is not null)
            ?? throw GraphHostProofSavePlan.Invalid("The inherited owner chain has no canonical graph scope.");

        var root = Unfiltered(_plan.Rental.Context, parent.Metadata);
        var row = Expression.Parameter(root.ElementType, "hostDomainOwner");
        var ownerRole = GraphSourceScope.OwnerRole(chain[0]);
        var match = GraphRelationalCanonicalIdentity.FeatureOwnerValue(
            binding.Descriptor,
            parent,
            row,
            ownerRole,
            GraphSourceKey.FromTracked(
                ownerRole.KeyBinding!.CanonicalType,
                GraphRelationalProjection.Compose(ownerRole.KeyBinding!, input)),
            source => Unfiltered(_plan.Rental.Context, source.Metadata));

        root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(match, row));
        var values = graphKey
            .Components
            .Select((_, index) => Expression.Convert(
                GraphComponent(binding.Descriptor, chain, 1, row, index),
                typeof(object)))
            .ToArray();

        var locator = GraphRelationalSourceQuery.Locator(parent);
        object?[]? after = null;

        while (true)
        {
            session.Validate(_plan.Execution, cancellationToken);
            var pageRoot = after is null
                ? root
                : platform.SeekAfter(_plan.Rental.Context, root, parent, locator, after);

            pageRoot = GraphRelationalSourceQuery.Ordered(pageRoot, locator);
            var projection = Expression.NewArrayInit(
                typeof(object),
                values.Concat(
                    locator.Select(property =>
                        Expression.Convert(GraphRelationalProjection.Property(row, property), typeof(object)))));

            using var page = await GraphRelationalRows<object?[]>
                .ReadAsync(
                    GraphRelationalSourceQuery.Select<object?[]>(pageRoot, Expression.Lambda(projection, row)),
                    _plan.Execution,
                    128,
                    cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count == 0)
            {
                return;
            }

            for (var index = 0; index < page.Count; index++)
            {
                Add(
                    binding,
                    GraphRelationalProjection.Compose(
                        graphKey,
                        page[index]
                            .AsSpan(0, graphKey.Components.Count)
                            .ToArray()),
                    entry);
            }

            after = page[^1]
                .AsSpan(graphKey.Components.Count)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private void Add(
        GraphBinding binding,
        object key,
        GraphHostMutationPlan.EntrySnapshot? entry = null
    )
    {
        // WHY: Native aliases are deduplicated by the store's qualified SQL, never by CLR key hashing.
        _plan.Execution.Retain(2);

        try
        {
            var target = new GraphRelationalMutationStoreBinding(
                binding,
                GraphInstanceKey.FromTracked(binding.Descriptor.GraphKeyType, key));

            _targets.Add(target);
            _reserved += 2;

            if (entry is not null)
            {
                if (!_entries.TryGetValue(entry, out var targets))
                {
                    targets = [];
                    _entries.Add(entry, targets);
                }

                targets.Add(target);
            }
        }
        catch
        {
            _plan.Execution.Release(2);

            throw;
        }
    }
}
