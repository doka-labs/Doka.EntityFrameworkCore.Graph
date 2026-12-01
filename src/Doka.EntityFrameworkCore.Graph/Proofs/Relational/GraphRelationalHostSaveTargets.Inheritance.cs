namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveTargets
{
    private async Task ResolveParentAsync(
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        GraphHostMutationPlan.DomainSnapshot domain,
        CancellationToken cancellationToken
    )
    {
        var selected = domain.Binding;
        var chain = selected.SourceScope;

        if (chain.Count < 2)
        {
            throw GraphHostProofSavePlan.Invalid("An inherited Host domain has no declared complete owner chain.");
        }

        await ResolveAsync(
                session,
                platform,
                Binding(selected.Definition),
                chain,
                domain.Components,
                domain.Entry,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ResolveInheritedEntryAsync(
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        GraphBinding binding,
        GraphHostAdjacencyBinding mapped,
        GraphHostMutationPlan.EntrySnapshot entry,
        CancellationToken cancellationToken
    )
    {
        var chain = GraphSourceScope.Resolve(binding.Descriptor, mapped.Source);
        var input = GraphSourceScope.OwnerRole(mapped.Source)
                .KeyBinding
            ?? throw GraphHostProofSavePlan.Invalid("An inherited Host source omits its canonical owner key.");

        if (entry.State is not EntityState.Added)
        {
            await ResolveAsync(
                    session,
                    platform,
                    binding,
                    chain,
                    GraphRelationalProjection.Split(input, Compose(entry, mapped.Properties, input, original: true)),
                    entry,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (entry.State is not EntityState.Deleted)
        {
            await ResolveAsync(
                    session,
                    platform,
                    binding,
                    chain,
                    GraphRelationalProjection.Split(input, Compose(entry, mapped.Properties, input, original: false)),
                    entry,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private Expression GraphComponent(
        GraphModelDescriptor definition,
        IReadOnlyList<GraphSourceDescriptor> chain,
        int position,
        Expression row,
        int component
    )
    {
        var source = chain[position];

        if (source.GraphKey is { } graphKey)
        {
            return GraphRelationalProjection.Component(graphKey, component, row);
        }

        if (position + 1 == chain.Count)
        {
            throw GraphHostProofSavePlan.Invalid("A Host owner chain ended without its graph coordinate.");
        }

        var parent = chain[position + 1];
        var root = Unfiltered(_plan.Rental.Context, parent.Metadata);
        var candidate = Expression.Parameter(root.ElementType, "hostDomainPrincipal");
        var match = GraphRelationalCanonicalIdentity.FeatureOwner(
            definition,
            parent,
            candidate,
            GraphSourceScope.OwnerRole(source),
            row,
            selected => Unfiltered(_plan.Rental.Context, selected.Metadata));

        root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(match, candidate));

        return GraphRelationalSourceQuery.First(
            root,
            Expression.Lambda(GraphComponent(definition, chain, position + 1, candidate, component), candidate));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static object Compose(
        GraphHostMutationPlan.EntrySnapshot entry,
        IReadOnlyDictionary<IProperty, IProperty> aliases,
        GraphKeyDescriptor key,
        bool original
    )
    {
        var values = new object?[key.Components.Count];

        for (var index = 0; index < values.Length; index++)
        {
            var component = key.Components[index];
            values[index] = component.Property is { } property
                ? entry.Value(aliases[property.Metadata], original)
                : component.Literal!.Value;
        }

        return GraphRelationalProjection.Compose(key, values);
    }

    private static IQueryable Unfiltered(
        DbContext context,
        IEntityType metadata
    )
    {
        var root = GraphRelationalSourceQuery.Root(context, metadata);

        return root.Provider.CreateQuery(
            Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters),
                [metadata.ClrType],
                root.Expression));
    }

    internal IReadOnlyList<GraphRelationalMutationStoreBinding> ForEntry(
        GraphHostMutationPlan.EntrySnapshot entry
    ) => _entries.TryGetValue(entry, out var targets)
        ? targets
        : Array.Empty<GraphRelationalMutationStoreBinding>();
}
