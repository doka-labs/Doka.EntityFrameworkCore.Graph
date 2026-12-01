namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates permitted physical writes from the fields a graph operation must read and retain.</summary>
internal static class GraphRelationalMutationSelection
{
    private static readonly ConditionalWeakTable<GraphModelDescriptor, Selection> s_selections = new();

    /// <summary>Returns graph-consumed scalar fields without loading unrelated Host payloads.</summary>
    internal static IReadOnlyList<IProperty> Snapshot(
        GraphModelDescriptor definition,
        IEntityType metadata
    ) => s_selections
        .GetValue(definition, static value => new Selection(value))
        .Get(metadata);

    private sealed class Selection
    {
        private readonly GraphModelDescriptor _definition;
        private readonly Lock _gate = new();

        private readonly Dictionary<IEntityType, IReadOnlyList<IProperty>> _properties =
            new(ReferenceEqualityComparer.Instance);

        internal Selection(
            GraphModelDescriptor definition
        )
        {
            _definition = definition;
        }

        internal IReadOnlyList<IProperty> Get(
            IEntityType metadata
        )
        {
            lock (_gate)
            {
                if (_properties.TryGetValue(metadata, out var cached))
                {
                    return cached;
                }

                var selected = new HashSet<IReadOnlyProperty>(ReferenceEqualityComparer.Instance);
                var hostSource = AddHostSelection(metadata, selected);

                if (!hostSource)
                {
                    // WHY: Closed private proof/adjacency/workspace tables contain Graph's own state.
                    // Their finite schema is not an implicit projection of a Host entity.
                    selected.UnionWith(metadata.GetProperties());
                }

                selected.UnionWith(
                    metadata.FindPrimaryKey()
                        ?.Properties
                    ?? []);

                var store = StoreObjectIdentifier.Create(metadata, StoreObjectType.Table)
                    ?? throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "A mutation snapshot requires an actual mapped physical table.");

                var result = metadata
                    .GetProperties()
                    .Where(property => selected.Contains(property)
                        && property.GetColumnName(store) is not null)
                    .ToArray();

                _properties.Add(metadata, result);

                return result;
            }
        }

        /// <summary>
        /// Adds the declared source and dependency footprint of the metadata; reports whether one exists.
        /// </summary>
        private bool AddHostSelection(
            IEntityType metadata,
            HashSet<IReadOnlyProperty> selected
        )
        {
            var hostSource = false;

            // WHY: Search indexed source declarations for the exact metadata object admitted by this selection.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _definition.Sources.Count; index++)
            {
                var source = _definition.Sources[index];

                if (!ReferenceEquals(source.Metadata, metadata))
                {
                    continue;
                }

                hostSource = true;
                var roles = source
                    .Roles
                    .Where(role => role.Kind is not (GraphRoleKind.DataAssignment
                        or GraphRoleKind.EntityProjection
                        or GraphRoleKind.DefaultOrder))
                    .ToArray();

                var footprint = new GraphSourceDescriptor(
                    source.Path,
                    metadata,
                    source.Kind,
                    source.GraphOwned,
                    source.OwnerPath,
                    source.GraphKey,
                    source.Key,
                    source.SourceKey,
                    source.TargetKey,
                    source.EdgeKind,
                    [],
                    roles,
                    source.PrivateProofs,
                    []);

                selected.UnionWith(GraphModelFactSelection.SelectedProperties(footprint));
            }

            // WHY: Inspect indexed Host proof declarations before resolving their exact dependency object.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _definition.HostReadProofs.Count; index++)
            {
                var proof = _definition.HostReadProofs[index];

                // WHY: Search indexed proof dependencies for the exact requested metadata object.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var dependencyIndex = 0; dependencyIndex < proof.Dependencies.Count; dependencyIndex++)
                {
                    var dependency = proof.Dependencies[dependencyIndex];

                    if (!ReferenceEquals(dependency.Metadata, metadata))
                    {
                        continue;
                    }

                    hostSource = true;
                    selected.UnionWith(dependency.WriteProperties.Select(property => property.Metadata));
                    selected.UnionWith(dependency.PhysicalLocator.Select(property => property.Metadata));
                    selected.UnionWith(dependency.DomainKey.Properties.Select(property => property.Metadata));
                }
            }

            return hostSource;
        }
    }
}
