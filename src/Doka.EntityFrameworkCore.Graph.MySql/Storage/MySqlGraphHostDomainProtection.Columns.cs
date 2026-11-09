namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Collects and validates the declared native columns consumed by closed Host proof domains.</summary>
internal sealed partial class MySqlGraphHostDomainProtection
{
    private static async ValueTask RequireColumnsAsync(
        MySqlGraphMutationScope frame,
        IReadOnlyList<PreparedDomain> domains,
        CancellationToken cancellationToken,
        bool ownersOnly = false
    )
    {
        var requirements = new ColumnRequirements();
        var proofs = new HashSet<GraphHostReadProofDescriptor>(ReferenceEqualityComparer.Instance);

        // WHY: Check proof domains in declaration order and retain the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < domains.Count; index++)
        {
            var domain = domains[index];

            if (proofs.Add(domain.Request.Proof))
            {
                requirements.AddDomain(domain, ownersOnly);
            }
        }

        var actual = await MySqlGraphNativeColumnFacts
            .ReadAsync(
                frame,
                requirements.Addresses,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: RequireColumnsAsync checks requirements in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < requirements.Items.Count; index++)
        {
            var requirement = requirements.Items[index];

            if (!MySqlGraphNativeColumnFacts.MatchesDeclaredColumn(
                actual[requirement.Position],
                requirement.Property,
                requirement.Facts))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "A consumed Host or private-family column differs from its own declared native representation.");
            }
        }

        frame.Validate(cancellationToken);
    }

    /// <summary>Collects ordered native column requirements with explicit per-domain binding inputs.</summary>
    private readonly struct ColumnRequirements
    {
        private readonly Dictionary<MySqlGraphNativeColumnFacts.Address, int> _positions = [];
        private readonly HashSet<(IProperty Property, GraphNativePropertyFacts Facts)> _selected = [];

        /// <summary>Starts one ordered native column requirement collection.</summary>
        public ColumnRequirements() { }

        internal List<MySqlGraphNativeColumnFacts.Address> Addresses { get; } = [];

        internal List<(int Position, IProperty Property, GraphNativePropertyFacts Facts)> Items { get; } = [];

        /// <summary>Collects owner, source and enum/set dependency declarations in their original order.</summary>
        internal void AddDomain(
            PreparedDomain domain,
            bool ownersOnly
        )
        {
            var binding = domain.Request.Binding;
            AddOwner(binding, domain.Version);
            AddOwner(binding, domain.Incarnation);

            if (ownersOnly)
            {
                return;
            }

            // WHY: Range declaration order defines the native column inventory consumed by validation.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var range = 0; range < domain.Ranges.Count; range++)
            {
                AddRange(binding, domain.Ranges[range]);
            }

            for (var sourceIndex = 0; sourceIndex < domain.Request.Proof.SourcePaths.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources.Single(source =>
                    source.Path == domain.Request.Proof.SourcePaths[sourceIndex]);

                AddSource(binding, source, domain.Ranges[sourceIndex]);

                if (GraphSourceScope.IsAuxiliary(source.Kind))
                {
                    var chain = GraphSourceScope.Resolve(binding.Descriptor, source);

                    for (var level = 1; level < chain.Count; level++)
                    {
                        AddSource(
                            binding,
                            chain[level],
                            MySqlGraphHostProofStore.Range.ForSource(domain.Request.Storage, chain[level]));
                    }
                }
            }

            for (var dependency = 0; dependency < domain.Request.Proof.Dependencies.Count; dependency++)
            {
                var declaration = domain.Request.Proof.Dependencies[dependency];
                var range = domain.Ranges[domain.Request.Proof.SourcePaths.Count + dependency];

                // WHY: Enum/set write properties need their own declared native representation.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var property = 0; property < declaration.WriteProperties.Count; property++)
                {
                    var selectedProperty = declaration.WriteProperties[property].Metadata;

                    if (MySqlGraphIdentityFacts.ScalarTypeNameBase(selectedProperty.GetRelationalTypeMapping())
                        is "enum" or "set")
                    {
                        Add(binding, range, selectedProperty);
                    }
                }
            }
        }

        private void AddOwner(
            GraphBinding binding,
            MySqlGraphHostProofStore.Component owner
        )
        {
            AddRange(binding, owner.Range);
            Add(binding, owner.Range, owner.Property);
        }

        private void AddSource(
            GraphBinding binding,
            GraphSourceDescriptor source,
            MySqlGraphHostProofStore.Range range
        )
        {
            AddRange(binding, range);

            foreach (var property in GraphModelFactSelection.ImplicitPresenceProperties(source.Metadata))
            {
                Add(binding, range, (IProperty)property);
            }

            foreach (var key in new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                .Concat(source.Roles.Select(role => role.KeyBinding))
                .OfType<GraphKeyDescriptor>())
            {
                foreach (var property in key.Properties.Concat(key.DependentForeignKey))
                {
                    if (source
                        .Metadata
                        .GetProperties()
                        .Contains(property.Metadata))
                    {
                        Add(binding, range, property.Metadata);
                    }
                }
            }
        }

        private void AddRange(
            GraphBinding binding,
            MySqlGraphHostProofStore.Range range
        )
        {
            // WHY: Scope coordinates precede locator coordinates in the captured native inventory.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < range.ScopeProperties.Count; propertyIndex++)
            {
                Add(binding, range, range.ScopeProperties[propertyIndex]);
            }

            // WHY: Preserve physical primary-key order when adding the remaining range coordinates.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var locator = 0; locator < range.Locator.Count; locator++)
            {
                Add(binding, range, range.Locator[locator]);
            }
        }

        private void Add(
            GraphBinding binding,
            MySqlGraphHostProofStore.Range range,
            IProperty property
        )
        {
            var store = range.Table.Store;
            var column = property.GetColumnName(store);
            var facts = binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                    fact.EntityName == property.DeclaringType.Name
                    && fact.PropertyName == property.Name
                    && fact.TableName == store.Name
                    && fact.Schema == store.Schema
                    && fact.ColumnName == column)
                ?? throw Invariant("A consumed Host column has no captured native declaration.");

            if (!_selected.Add((property, facts)))
            {
                return;
            }

            var address = new MySqlGraphNativeColumnFacts.Address(
                store.Schema,
                store.Name,
                column ?? throw Invariant("A consumed Host column lost its actual physical address."));

            if (!_positions.TryGetValue(address, out var position))
            {
                position = Addresses.Count;
                _positions.Add(address, position);
                Addresses.Add(address);
            }

            Items.Add((position, property, facts));
        }
    }
}
