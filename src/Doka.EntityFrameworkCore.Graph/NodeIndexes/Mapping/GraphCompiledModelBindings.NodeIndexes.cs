namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        /// <summary>Restores optional index roles only against the actual caller-known model sources.</summary>
        private GraphNodeIndexDescriptor[] NodeIndexes(
            JsonElement values,
            IReadOnlyList<GraphSourceDescriptor> sources
        )
        {
            if (values.ValueKind is not JsonValueKind.Array
                || values.GetArrayLength() == 0)
            {
                throw Invalid("A present node-index record requires its nonempty declaration inventory.");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            List<GraphNodeIndexDescriptor> result = [];

            foreach (var value in values.EnumerateArray())
            {
                RequireArray(value, 11);
                var name = Text(value[0]);
                var kind = EnumValue<GraphNodeIndexKind>(value[1]);
                var storage = EnumValue<GraphNodeIndexStorage>(value[2]);
                var visibility = EnumValue<GraphNodeIndexVisibility>(value[3]);
                var dimensions = value[4]
                    .GetInt32();

                var sortKeyType = IsNull(value[5])
                    ? null
                    : Resolve(value[5]);

                var descending = value[6]
                    .GetBoolean();

                var nullOrder = EnumValue<GraphNodeIndexNullOrder>(value[7]);

                if (string.IsNullOrWhiteSpace(name)
                    || !names.Add(name)
                    || (kind is GraphNodeIndexKind.Kd && (dimensions <= 0 || sortKeyType is not null))
                    || (kind is GraphNodeIndexKind.Ordered && (dimensions != 0 || sortKeyType is null)))
                {
                    throw Invalid("A node-index name or algorithm shape is invalid or duplicated.");
                }

                List<GraphNodeIndexSourceDescriptor> contributions = [];
                var sourceNames = new HashSet<string>(StringComparer.Ordinal);

                foreach (var entry in value[8]
                    .EnumerateArray())
                {
                    contributions.Add(NodeIndexSource(entry, sources, kind, dimensions, sortKeyType, sourceNames));
                }

                if (contributions.Count == 0)
                {
                    throw Invalid("A node index requires at least one declared source.");
                }

                var tables = NodeIndexTables(value[9], name);
                var owner = NodeIndexRevisionOwner(value[10], name);

                if (storage is GraphNodeIndexStorage.Database != tables is not null)
                {
                    throw Invalid("Node-index storage differs from its declared persistent table inventory.");
                }

                if ((storage is GraphNodeIndexStorage.Process && visibility is GraphNodeIndexVisibility.Synchronous)
                    != owner is not null)
                {
                    throw Invalid("Node-index freshness ownership differs from its selected visibility contract.");
                }

                result.Add(
                    new GraphNodeIndexDescriptor(
                        name,
                        kind,
                        storage,
                        visibility,
                        dimensions,
                        sortKeyType,
                        descending,
                        nullOrder,
                        contributions.AsReadOnly(),
                        tables,
                        owner));
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            return result.ToArray();
        }

        private GraphNodeIndexSourceDescriptor NodeIndexSource(
            JsonElement entry,
            IReadOnlyList<GraphSourceDescriptor> sources,
            GraphNodeIndexKind kind,
            int dimensions,
            Type? sortKeyType,
            HashSet<string> sourceNames
        )
        {
            RequireArray(entry, 5);
            var path = Text(entry[0]);
            var source = sources.SingleOrDefault(candidate => candidate.Path == path);
            var membership = Lambda(entry[1]);
            var coordinates = entry[2]
                .EnumerateArray()
                .Select(item => Lambda(item)
                    ?? throw Invalid("An index coordinate expression is missing."))
                .ToArray();

            var key = Key(entry[3]);
            var properties = entry[4]
                .EnumerateArray()
                .Select(Property)
                .ToArray();

            if (source is null
                || source.Key is null
                || source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || !sourceNames.Add(path)
                || coordinates.Length != dimensions
                || coordinates.Any(axis => axis.ReturnType != typeof(double)
                    || axis.Parameters.Count != 1
                    || axis.Parameters[0].Type != source.Metadata.ClrType)
                || (membership is not null
                    && (membership.ReturnType != typeof(bool)
                        || membership.Parameters.Count != 1
                        || membership.Parameters[0].Type != source.Metadata.ClrType))
                || (kind is GraphNodeIndexKind.Ordered && key?.CanonicalType != sortKeyType)
                || (kind is GraphNodeIndexKind.Kd && key is not null))
            {
                throw Invalid("A node-index contribution differs from its qualified source shape.");
            }

            return new GraphNodeIndexSourceDescriptor(
                path,
                membership,
                Array.AsReadOnly(coordinates),
                key,
                Array.AsReadOnly(properties));
        }

        /// <summary>Restores the actual mapped owner for transactional process-index freshness.</summary>
        private GraphNodeIndexRevisionOwnerDescriptor? NodeIndexRevisionOwner(
            JsonElement value,
            string name
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 2);
            var entityName = Text(value[0]);
            var columns = value[1]
                .EnumerateArray()
                .Select(Text)
                .ToArray();

            var entity = _model.FindEntityType(entityName);

            if (entityName != "Doka:Graph:NodeIndex:" + _identity + ":" + name + ":Header"
                || entity?.FindProperty("IndexSlot")
                    ?.ClrType
                != typeof(int)
                || entity.FindProperty("Revision")
                    ?.ClrType
                != typeof(Guid)
                || columns
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                != columns.Length
                || columns.Any(column => entity.FindProperty(column) is null))
            {
                throw Invalid("A node-index freshness owner differs from its actual private mapped columns.");
            }

            return new GraphNodeIndexRevisionOwnerDescriptor(entityName, Array.AsReadOnly(columns));
        }

        // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
        // that type.
        // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
        /// <summary>Requires exact private entity names and genuine typed ownership columns.</summary>
        private GraphNodeIndexTables? NodeIndexTables(
            JsonElement value,
            string name
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 6);
            var prefix = "Doka:Graph:NodeIndex:" + _identity + ":" + name;
            var tables = new GraphNodeIndexTables(
                Text(value[0]),
                Text(value[1]),
                Text(value[2]),
                Array.AsReadOnly(
                    value[3]
                        .EnumerateArray()
                        .Select(Text)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()),
                Array.AsReadOnly(
                    value[4]
                        .EnumerateArray()
                        .Select(Text)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()),
                Array.AsReadOnly(
                    value[5]
                        .EnumerateArray()
                        .Select(Text)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()));

            if (tables.HeaderEntityName != prefix + ":Header"
                || tables.GenerationEntityName != prefix + ":Generation"
                || tables.NodeEntityName != prefix + ":Node")
            {
                throw Invalid("Node-index tables do not belong to their declared definition and name.");
            }

            var entities = tables
                .Entities(_model)
                .ToArray();

            if (entities.Any(entity => entity.ClrType != typeof(Dictionary<string, object>)
                    || entity.FindPrimaryKey() is null
                    || entity.GetTableName() is null)
                || entities[0]
                    .FindProperty("IndexSlot")
                    ?.ClrType
                != typeof(int)
                || entities[0]
                    .FindProperty("ActiveGeneration")
                    ?.ClrType
                != typeof(Guid?)
                || entities[1]
                    .FindProperty("Generation")
                    ?.ClrType
                != typeof(Guid)
                || entities[2]
                    .FindProperty("Generation")
                    ?.ClrType
                != typeof(Guid)
                || entities[2]
                    .FindProperty("Ordinal")
                    ?.ClrType
                != typeof(long)
                || entities[2]
                    .FindProperty("NodeRank")
                    ?.ClrType
                != typeof(long)
                || entities[2]
                    .FindProperty("MinimumNodeRank")
                    ?.ClrType
                != typeof(long)
                || tables.GraphColumns.Any(column => entities.Any(entity => entity.FindProperty(column) is null))
                || tables
                    .NodeKeyColumns
                    .Concat(tables.SortColumns)
                    .Any(column => entities[2]
                        .FindProperty(column) is null))
            {
                throw Invalid("The actual node-index storage does not contain its complete typed ownership layout.");
            }

            return tables;
        }
    }
}
