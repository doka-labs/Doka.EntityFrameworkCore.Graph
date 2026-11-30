namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects finite live-index write dependencies without reading a graph population.</summary>
internal static class GraphNodeIndexImpact
{
    internal static bool HasSynchronous(
        GraphModelDescriptor definition
    ) => definition.NodeIndexes.Any(index => index.Visibility is GraphNodeIndexVisibility.Synchronous);

    internal static bool Contributes(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => definition.NodeIndexes.Any(index => index.Visibility is GraphNodeIndexVisibility.Synchronous
        && (source.Kind is GraphSourceKind.Instance
            || index.Sources.Any(input => input.SourcePath == source.Path)));

    /// <summary>Excludes fixed index inputs while retaining the existing shared source semantics.</summary>
    internal static GraphSourceDescriptor LiveSource(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        bool indexOnly = false
    )
    {
        if (definition.NodeIndexes.Count == 0)
        {
            return source;
        }

        var roles = source
            .Roles
            .Where(role => (!IsIndexRole(role.Kind)
                    && (!indexOnly || role.Kind is GraphRoleKind.SourceFilter))
                || (IsIndexRole(role.Kind)
                    && definition.NodeIndexes.Any(index =>
                        index.Visibility is GraphNodeIndexVisibility.Synchronous
                        && index.Sources.Any(input => input.SourcePath == source.Path)
                        && Matches(index, role))))
            .ToArray();

        return new GraphSourceDescriptor(
            source.Path,
            source.Metadata,
            source.Kind,
            source.GraphOwned,
            source.OwnerPath,
            source.GraphKey,
            source.Key,
            source.SourceKey,
            source.TargetKey,
            source.EdgeKind,
            indexOnly
                ? []
                : source.Order,
            roles,
            source.PrivateProofs,
            source.CreationProperties);
    }

    /// <summary>Returns only changes to live coordinates, order, membership, or source participation.</summary>
    internal static IReadOnlyList<GraphNodeIndexChange> Capture(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding binding
    )
    {
        if (!HasSynchronous(binding.Definition))
        {
            return [];
        }

        var footprints = FootprintCache.Captures.GetValue(
            binding.Definition,
            static definition => new Footprints(definition));

        var inputs = footprints.Sources.GetValueOrDefault(binding.Source);

        if (inputs is null)
        {
            return [];
        }

        List<GraphNodeIndexChange>? changes = null;

        // WHY: Captured per-model input recipes avoid reparsing query filters or allocating metadata unions per row.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var affected = entry.State is EntityState.Added or EntityState.Deleted;

            // WHY: Inspect only this index's finite declared dependencies through the actual writer aliases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; !affected && propertyIndex < input.Properties.Count; propertyIndex++)
            {
                affected = binding.Properties.TryGetValue(input.Properties[propertyIndex], out var actual)
                    && entry.Properties.Contains(actual)
                    && entry.IsWritten(actual);
            }

            if (affected)
            {
                (changes ??= []).Add(new GraphNodeIndexChange(input.Index, binding, entry));
            }
        }

        return changes is null
            ? []
            : changes.AsReadOnly();
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Selects live indexes affected by a protected direct node write without reading source rows.</summary>
    internal static IReadOnlyList<GraphNodeIndexDescriptor> Affected(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?>? values
    )
    {
        if (!HasSynchronous(definition))
        {
            return [];
        }

        var inputs = FootprintCache
            .Captures
            .GetValue(definition, static model => new Footprints(model))
            .Sources
            .GetValueOrDefault(source);

        if (inputs is null)
        {
            return [];
        }

        List<GraphNodeIndexDescriptor>? affected = null;

        // WHY: Structural participation changes select every contribution; data writes select actual input columns.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];

            if (values is null
                || input.Properties.Any(values.ContainsKey))
            {
                (affected ??= []).Add(input.Index);
            }
        }

        return affected is null
            ? []
            : affected.AsReadOnly();
    }

    private static bool IsIndexRole(
        GraphRoleKind kind
    ) => kind is GraphRoleKind.NodeIndexCoordinate
        or GraphRoleKind.NodeIndexSortKey
        or GraphRoleKind.NodeIndexMembership;

    private static bool Matches(
        GraphNodeIndexDescriptor index,
        GraphRoleDescriptor role
    )
    {
        if (role.Kind is not GraphRoleKind.NodeIndexCoordinate)
        {
            return role.Name == index.Name;
        }

        // WHY: Index names may share prefixes; only the complete axis role name establishes ownership.
        for (var axis = 0; axis < index.Dimensions; axis++)
        {
            if (role.Name == index.Name + ":" + axis.ToString(CultureInfo.InvariantCulture))
            {
                return true;
            }
        }

        return false;
    }

    private static class FootprintCache
    {
        // WHY: The optional metadata cache is initialized only after an actual synchronous-index capture.
        internal static readonly ConditionalWeakTable<GraphModelDescriptor, Footprints> Captures = new();
    }

    private sealed class Footprints
    {
        internal Footprints(
            GraphModelDescriptor definition
        )
        {
            // WHY: Bind immutable source recipes once in their declared order without interface enumerators.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
            {
                var source = definition.Sources[sourceIndex];
                List<Input> inputs = [];
                var participation = GraphModelFactSelection.ParticipationProperties(source);

                // WHY: The definition supplies an indexed immutable index declaration collection.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var indexOrdinal = 0; indexOrdinal < definition.NodeIndexes.Count; indexOrdinal++)
                {
                    var index = definition.NodeIndexes[indexOrdinal];

                    if (index.Visibility is not GraphNodeIndexVisibility.Synchronous)
                    {
                        continue;
                    }

                    // WHY: Preserve contribution order while sharing one captured participation footprint.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var inputOrdinal = 0; inputOrdinal < index.Sources.Count; inputOrdinal++)
                    {
                        var input = index.Sources[inputOrdinal];

                        if (input.SourcePath != source.Path
                            && source.Kind is not GraphSourceKind.Instance)
                        {
                            continue;
                        }

                        var properties = participation
                            .Cast<IProperty>()
                            .ToHashSet();

                        if (source.Kind is not GraphSourceKind.Instance)
                        {
                            properties.UnionWith(input.Properties.Select(property => property.Metadata));
                        }

                        inputs.Add(new Input(index, properties.ToArray()));
                    }
                }

                if (inputs.Count != 0)
                {
                    Sources.Add(source, inputs.AsReadOnly());
                }
            }
        }

        internal Dictionary<GraphSourceDescriptor, IReadOnlyList<Input>> Sources { get; } = [];
    }

    private sealed record Input(
        GraphNodeIndexDescriptor Index,
        IReadOnlyList<IProperty> Properties
    );
}

/// <summary>Retains one finite impact and resolves domain values from frozen inputs or captured Host outputs.</summary>
internal sealed record GraphNodeIndexChange(
    GraphNodeIndexDescriptor Index,
    GraphHostAdjacencyBinding Binding,
    GraphHostMutationPlan.EntrySnapshot Entry
)
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal object?[] ReadDomain(
        bool original,
        GraphHostProofSaveAttempt? attempt = null
    )
    {
        var key = Binding.Source.GraphKey
            ?? (Binding.Source.Kind is GraphSourceKind.Instance
                ? Binding.Source.Key
                : null);

        if (key is null)
        {
            return Binding.Definition.FixedInstanceKey is { } fixedKey
                ? [fixedKey.UntypedValue]
                : throw GraphHostProofSavePlan.Invalid(
                    "An inherited live index domain requires its existing native owner resolution.");
        }

        var values = new object?[key.Components.Count];

        // WHY: Canonical domain components must retain their declared order and actual writer aliases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (component.Property is not { } property)
            {
                values[index] = component.Literal!.Value;

                continue;
            }

            var actual = Binding.Properties[property.Metadata];

            if (!original
                && Entry.IsUnknown(actual)
                && attempt is null)
            {
                throw GraphHostProofSavePlan.Invalid("A live index domain requires captured generated Host outputs.");
            }

            values[index] = !original && attempt is not null
                ? Entry.FinalValue(actual, attempt)
                : Entry.Value(actual, original);
        }

        return values;
    }
}
