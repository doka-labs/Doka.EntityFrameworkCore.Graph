namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyRebuild
{
    /// <summary>Collects each consumed maintenance column once with its captured native declaration.</summary>
    private readonly struct DeclaredColumns
    {
        private readonly GraphBinding _binding;
        private readonly Dictionary<MySqlGraphNativeColumnFacts.Address, int> _positions;
        private readonly List<int> _requiredPositions;
        private readonly List<(IProperty Property, GraphNativePropertyFacts Facts)> _requirements;
        private readonly HashSet<IProperty> _selected;

        private DeclaredColumns(
            GraphBinding binding
        )
        {
            _binding = binding;
            _positions = [];
            _requiredPositions = [];
            _requirements = [];
            _selected = [];
            Addresses = [];
        }

        internal List<MySqlGraphNativeColumnFacts.Address> Addresses { get; }

        internal static DeclaredColumns Collect(
            GraphBinding binding,
            IReadOnlyList<GraphSourceDescriptor> requiredSources
        )
        {
            var declared = new DeclaredColumns(binding);

            // WHY: Collect declared source columns before reading the native inventory for rebuild qualification.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources[sourceIndex];

                if (source.Kind is not (GraphSourceKind.Instance
                        or GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                        or GraphSourceKind.Edge)
                    && !requiredSources.Contains(source))
                {
                    continue;
                }

                var properties = MySqlGraphWriteProtection
                    .MaintenanceScope
                    .RequiredProperties(source)
                    .Concat(MySqlGraphSourceQuery.Locator(source))
                    .Concat(
                        requiredSources.Contains(source)
                            ? source
                                .Roles
                                .SelectMany(role => role.Properties)
                                .Select(property => property.Metadata)
                            : []);

                foreach (var property in properties)
                {
                    declared.Add(property);
                }
            }

            if (binding.Descriptor.Adjacency is { } adjacency)
            {
                // WHY: Collect adjacency.Tables in stored order and stop at the first invalid coordinate.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var roleIndex = 0; roleIndex < adjacency.Tables.Count; roleIndex++)
                {
                    var metadata = binding.Context.Model.FindEntityType(adjacency.Tables[roleIndex].EntityName)
                        ?? throw Invalid("An actual derived role is absent from its captured model.");

                    foreach (var property in metadata.GetProperties())
                    {
                        declared.Add(property);
                    }
                }
            }

            return declared;
        }

        internal void RequireMatches(
            MySqlGraphNativeColumnFacts.Column[] columns
        )
        {
            // WHY: Check requirements in stored order and stop at the first invalid coordinate.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < _requirements.Count; index++)
            {
                var requirement = _requirements[index];

                if (!MySqlGraphNativeColumnFacts.MatchesDeclaredColumn(
                    columns[_requiredPositions[index]],
                    requirement.Property,
                    requirement.Facts))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "A consumed maintenance column differs from its own declared native representation.");
                }
            }
        }

        private void Add(
            IProperty property
        )
        {
            if (!_selected.Add(property))
            {
                return;
            }

            var entity = (IEntityType)property.DeclaringType;
            var store = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var column = property.GetColumnName(store)
                ?? throw Invalid("A consumed maintenance property lost its actual column mapping.");

            var facts = _binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(candidate =>
                    candidate.EntityName == entity.Name
                    && candidate.PropertyName == property.Name
                    && candidate.TableName == store.Name
                    && candidate.Schema == store.Schema
                    && candidate.ColumnName == column)
                ?? throw Invalid("A consumed maintenance column has no captured native declaration.");

            var address = new MySqlGraphNativeColumnFacts.Address(store.Schema, store.Name, column);

            if (!_positions.TryGetValue(address, out var position))
            {
                position = Addresses.Count;
                _positions.Add(address, position);
                Addresses.Add(address);
            }

            _requiredPositions.Add(position);
            _requirements.Add((property, facts));
        }
    }
}
