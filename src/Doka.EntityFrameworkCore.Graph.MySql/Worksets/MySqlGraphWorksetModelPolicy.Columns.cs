namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWorksetModelPolicy
{
    private static async Task RequireColumnsAsync(
        MySqlGraphSession session,
        IReadOnlyList<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        var plan = new InstalledColumnPlan(session.Descriptor);

        // WHY: RequireColumnsAsync checks entities in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entityIndex = 0; entityIndex < entities.Count; entityIndex++)
        {
            plan.Add(entities[entityIndex]);
        }

        var columns = await MySqlGraphNativeColumnFacts
            .ReadAsync(session, plan.Addresses, cancellationToken)
            .ConfigureAwait(false);

        RequireMappedColumns(columns, plan.Mappings);
        RequireInstalledColumns(columns, plan.Installed);
    }

    private static void RequireMappedColumns(
        MySqlGraphNativeColumnFacts.Column[] columns,
        List<(int Position, IProperty Property, bool Nullable)> mappings
    )
    {
        // WHY: RequireColumnsAsync checks mappings in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < mappings.Count; index++)
        {
            var (position, property, nullable) = mappings[index];

            if (!MySqlGraphNativeColumnFacts.MatchesMappedColumn(columns[position], property, nullable))
            {
                throw Unsupported("An installed identity column differs from its mapped native representation.");
            }
        }
    }

    private static void RequireInstalledColumns(
        MySqlGraphNativeColumnFacts.Column[] columns,
        List<InstalledColumn> installed
    )
    {
        var operational = new Dictionary<string, MySqlGraphNativeColumnFacts.Column>(StringComparer.Ordinal);

        // WHY: RequireColumnsAsync checks installed in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < installed.Count; index++)
        {
            var expected = installed[index];
            var column = columns[expected.Position];

            if (expected.SourcePositions.Count == 0)
            {
                if (operational.TryGetValue(expected.Name, out var previous)
                    && !MySqlGraphNativeColumnFacts.SameRepresentation(previous, column))
                {
                    throw Unsupported("Installed operational columns have incompatible native representations.");
                }

                operational[expected.Name] = column;
            }

            // WHY: RequireColumnsAsync checks expected.SourcePositions in stored order and stops at the first invalid
            // coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var sourceIndex = 0; sourceIndex < expected.SourcePositions.Count; sourceIndex++)
            {
                // WHY: PK/FK shape alone does not preserve equality when only a node column's collation drifts.
                if (!MySqlGraphNativeColumnFacts.SameRepresentation(
                    column,
                    columns[expected.SourcePositions[sourceIndex]]))
                {
                    throw Unsupported("An installed identity column differs from its physical native source.");
                }
            }
        }
    }

    /// <summary>Collects the installed columns, their native source columns and the deduplicated addresses.</summary>
    private sealed class InstalledColumnPlan
    {
        private readonly Dictionary<MySqlGraphNativeColumnFacts.Address, int> _positions = [];
        private readonly Dictionary<string, GraphPropertyDescriptor> _sources = new(StringComparer.Ordinal);

        internal InstalledColumnPlan(
            GraphModelDescriptor descriptor
        )
        {
            AddKey("G", GraphKey(descriptor));
            AddKey("K", NodeKey(descriptor));
            AddKey("O", NodeKey(descriptor));
            AddKey("S", NodeKey(descriptor));
            AddKey("T", NodeKey(descriptor));
            AddKey(
                "E",
                descriptor.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                    ?.Key);
        }

        internal List<MySqlGraphNativeColumnFacts.Address> Addresses { get; } = [];

        internal List<InstalledColumn> Installed { get; } = [];

        internal List<(int Position, IProperty Property, bool Nullable)> Mappings { get; } = [];

        internal void Add(
            IEntityType entity
        )
        {
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());

            foreach (var property in entity.GetProperties())
            {
                var position = Address(
                    new MySqlGraphNativeColumnFacts.Address(
                        table.Schema,
                        table.Name,
                        property.GetColumnName(table)!));

                Mappings.Add((position, property, property.IsColumnNullable(table)));
                List<int> sourcePositions = [];

                if (_sources.TryGetValue(property.Name, out var source))
                {
                    AddSource(source, sourcePositions);
                }

                Installed.Add(new InstalledColumn(property.Name, position, sourcePositions.ToArray()));
            }
        }

        private void AddSource(
            GraphPropertyDescriptor source,
            List<int> sourcePositions
        )
        {
            // WHY: RequireColumnsAsync checks source.NativeFacts in stored order and stops at the first
            // invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < source.NativeFacts.Count; sourceIndex++)
            {
                var facts = source.NativeFacts[sourceIndex];
                var sourcePosition = Address(
                    new MySqlGraphNativeColumnFacts.Address(
                        facts.Schema,
                        facts.TableName ?? throw Unsupported("An installed identity has no source table."),
                        facts.ColumnName ?? throw Unsupported("An installed identity has no source column.")));

                Mappings.Add((sourcePosition, source.Metadata, facts.IsNullable));
                sourcePositions.Add(sourcePosition);
            }
        }

        private void AddKey(
            string prefix,
            GraphKeyDescriptor? key
        )
        {
            if (key is null)
            {
                return;
            }

            for (var index = 0; index < key.Components.Count; index++)
            {
                if (key.Components[index].Property is { } property)
                {
                    _sources.Add(prefix + index.ToString(CultureInfo.InvariantCulture), property);
                }
            }
        }

        private int Address(
            MySqlGraphNativeColumnFacts.Address address
        )
        {
            if (_positions.TryGetValue(address, out var position))
            {
                return position;
            }

            position = Addresses.Count;
            _positions.Add(address, position);
            Addresses.Add(address);

            return position;
        }
    }

    private sealed record InstalledColumn(
        string Name,
        int Position,
        IReadOnlyList<int> SourcePositions
    );
}
