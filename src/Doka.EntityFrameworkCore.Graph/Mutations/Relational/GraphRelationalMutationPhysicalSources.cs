namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds only the closed set of actual internal tables declared by this immutable graph definition.</summary>
internal static class GraphRelationalMutationPhysicalSources
{
    private static readonly ConditionalWeakTable<GraphModelDescriptor, Captured> s_captures = new();

    /// <summary>Gets one authorized raw table without inventing graph membership or canonical identity roles.</summary>
    internal static GraphSourceDescriptor Get(
        GraphModelDescriptor definition,
        IEntityType metadata
    ) => s_captures
        .GetValue(definition, static value => new Captured(value))
        .Sources
        .TryGetValue(
            metadata,
            out var source)
        ? source
        : throw GraphRelationalMutationRows.Invariant(
            "An internal mutation table is outside this definition's captured physical closure.");

    /// <summary>Checks the actual cached wrapper, independently of caller-controlled names or paths.</summary>
    internal static bool IsCaptured(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => definition.Sources.Any(candidate => ReferenceEquals(candidate, source))
        || (s_captures
                .GetValue(definition, static value => new Captured(value))
                .Sources
                .TryGetValue(
                    source.Metadata,
                    out var captured)
            && ReferenceEquals(captured, source));

    /// <summary>Gets the finite internal table closure protected before a marker can admit effects.</summary>
    internal static IReadOnlyCollection<GraphSourceDescriptor> All(
        GraphModelDescriptor definition
    ) => s_captures.GetValue(definition, static value => new Captured(value))
        .AllSources;

    private sealed class Captured
    {
        internal Captured(
            GraphModelDescriptor definition
        )
        {
            var model = definition.Sources[0].Metadata.Model;

            // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their existing
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definition.Sources.Count; index++)
            {
                var source = definition.Sources[index];
                AllSources.Add(source);
                Add(source.Metadata);
            }

            AddHostAliases(definition, model);
            AddProofSources(definition);
            AddStorageEntities(definition, model);
        }

        internal List<GraphSourceDescriptor> AllSources { get; } = [];

        internal Dictionary<IEntityType, GraphSourceDescriptor> Sources { get; } =
            new(ReferenceEqualityComparer.Instance);

        private void AddHostAliases(
            GraphModelDescriptor definition,
            IModel model
        )
        {
            var hostIndex = GraphModelMapping.GetHostSaveIndex(model);

            // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their existing
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < hostIndex.Entities.Count; index++)
            {
                var selected = hostIndex.Entities[index];

                if (Sources.ContainsKey(selected.Metadata))
                {
                    continue;
                }

                // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their
                // existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var bindingIndex = 0; bindingIndex < selected.AdjacencyBindings.Count; bindingIndex++)
                {
                    var binding = selected.AdjacencyBindings[bindingIndex];

                    if (ReferenceEquals(binding.Definition, definition)
                        && CapturesAlias(binding, selected.Metadata))
                    {
                        // WHY: The model's Host-save index already selects shared-column aliases
                        // and validates their codecs. Capture only its complete same-table primary
                        // correspondence; this does not admit unrelated entities from the Host model.
                        Add(selected.Metadata);

                        break;
                    }
                }
            }
        }

        private void AddProofSources(
            GraphModelDescriptor definition
        )
        {
            // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their existing
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definition.HostReadProofs.Count; index++)
            {
                var proof = definition.HostReadProofs[index];

                // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their
                // existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var dependency = 0; dependency < proof.Dependencies.Count; dependency++)
                {
                    Add(proof.Dependencies[dependency].Metadata);
                }
            }

            if (definition.PrivateInstanceProofs is not null)
            {
                Add(
                    GraphPrivateProofSchema.Bind(definition, null)
                        .Source.Metadata);
            }

            // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their existing
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definition.Sources.Count; index++)
            {
                if (definition.Sources[index].PrivateProofs is not null)
                {
                    Add(
                        GraphPrivateProofSchema.Bind(definition, definition.Sources[index])
                            .Source.Metadata);
                }
            }
        }

        private void AddStorageEntities(
            GraphModelDescriptor definition,
            IModel model
        )
        {
            if (definition.Adjacency is { } adjacency)
            {
                // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their
                // existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < adjacency.Tables.Count; index++)
                {
                    Add(
                        model.FindEntityType(adjacency.Tables[index].EntityName)
                        ?? throw GraphRelationalMutationRows.Invariant("A declared adjacency table is absent."));
                }
            }

            foreach (var nodeIndex in definition.NodeIndexes)
            {
                // WHY: Payload tables and metadata-only live revision owners share the same protection
                // boundary, including explicit refreshes of fixed snapshots before publication writes.
                foreach (var entity in nodeIndex.StorageEntities(model))
                {
                    Add(entity);
                }
            }

            if (definition.Workset.IsInstalled)
            {
                foreach (var entity in definition.Workset.InstalledResultStorageEntities)
                {
                    Add(entity);
                }
            }
        }

        private static bool CapturesAlias(
            GraphHostAdjacencyBinding binding,
            IEntityType metadata
        )
        {
            if (binding
                    .Source
                    .Metadata
                    .GetTableMappings()
                    .Select(mapping => mapping.Table)
                    .Distinct()
                    .Take(2)
                    .Count()
                != 1
                || metadata
                    .GetTableMappings()
                    .Select(mapping => mapping.Table)
                    .Distinct()
                    .Take(2)
                    .Count()
                != 1
                || binding.Source.Metadata.FindPrimaryKey() is not { } sourceKey
                || metadata.FindPrimaryKey() is null)
            {
                return false;
            }

            var alias = Physical(metadata);
            var correspondence = GraphRelationalPhysicalIdentity.Correspondence(binding.Source, alias);

            if (correspondence is null
                || correspondence.Count != sourceKey.Properties.Count)
            {
                return false;
            }

            // WHY: Keep ordered index access to validate the exact physical coordinate correspondence in its stored
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < correspondence.Count; index++)
            {
                var pair = correspondence[index];

                if (!binding.Properties.TryGetValue(pair.First, out var mapped)
                    || mapped != pair.Second)
                {
                    return false;
                }
            }

            return true;
        }

        private void Add(
            IEntityType metadata
        )
        {
            if (Sources.ContainsKey(metadata))
            {
                return;
            }

            var source = Physical(metadata);
            Sources.Add(metadata, source);
            AllSources.Add(source);
        }

        private static GraphSourceDescriptor Physical(
            IEntityType metadata
        ) => new(
            "$physical:" + metadata.Name,
            metadata,
            GraphSourceKind.Instance,
            true,
            null,
            null,
            null,
            null,
            null,
            null,
            [],
            [],
            null,
            []);
    }
}
