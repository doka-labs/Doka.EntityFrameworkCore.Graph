namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        private GraphAdjacencyDescriptor? Adjacency(
            JsonElement value,
            IReadOnlyList<GraphSourceDescriptor> sources
        )
        {
            if (IsNull(value))
            {
                RequireNoTaggedFamily();

                return null;
            }

            RequireArray(value, 8);
            var declaration = new GraphAdjacencyDeclaration(
                Text(value[0]),
                NullableText(value[1]),
                value[2]
                    .GetBoolean(),
                value[3]
                    .GetBoolean())
            {
                OnlineRebuild = value[7]
                    .GetBoolean(),
            };

            var shapeFormat = ShapeFormat(value[4]);

            var tables = value[4][1]
                .EnumerateArray()
                .Select(table => AdjacencyTable(table, declaration))
                .ToArray();

            if (tables
                    .Select(table => table.Role)
                    .Distinct()
                    .Count()
                != tables.Length)
            {
                throw Invalid("Adjacency table roles cannot be duplicated.");
            }

            var shapeText = Text(value[4][3]);
            var digest = Text(value[4][4]);
            RequireDigest(shapeText, digest);

            using var shapeDocument = JsonDocument.Parse(
                shapeText,
                new JsonDocumentOptions { MaxDepth = 1024 });

            ValidateAdjacencyDocument(shapeDocument.RootElement, shapeFormat);

            var originals = value[5]
                .EnumerateArray()
                .Select(original => AdjacencyOriginal(original, sources))
                .ToArray();

            if (!originals
                .Select(original => original.Slot)
                .SequenceEqual(Enumerable.Range(1, originals.Length)))
            {
                throw Invalid("Original decoder slots must be complete and deterministically ordered.");
            }

            var endpoints = value[6]
                .EnumerateArray()
                .Select(endpoint => AdjacencyEndpoint(endpoint, sources))
                .ToArray();

            var checks = ReadStorageChecks(value[4][5], shapeDocument.RootElement);

            return new GraphAdjacencyDescriptor(
                declaration,
                tables,
                originals,
                endpoints,
                new GraphStorageShape(shapeFormat, shapeText, digest),
                checks).Rebind(
                _model,
                _native?.ProviderName ?? throw Invalid("An adjacency binding requires its native provider facts."));
        }

        private void RequireNoTaggedFamily()
        {
            if (_identity is not null
                && _model
                    .GetEntityTypes()
                    .Any(entity =>
                        Enum
                            .GetValues<GraphAdjacencyTableRole>()
                            .Any(role => entity.Name
                                == GraphAdjacencyModelConvention.EntityName(_identity, role))))
            {
                throw Invalid("A generated profile omitted its tagged adjacency family.");
            }
        }

        private static int ShapeFormat(
            JsonElement shape
        )
        {
            RequireArray(shape, 6);

            var shapeFormat = shape[2]
                .GetInt32();

            if (shape[0]
                    .GetInt32()
                != 1
                || shapeFormat != GraphManifest.StorageFormat)
            {
                throw Invalid("The adjacency table or storage shape format is unknown.");
            }

            return shapeFormat;
        }

        private static void RequireDigest(
            string shapeText,
            string digest
        )
        {
            var actualDigest = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(shapeText)));

            if (digest != actualDigest)
            {
                throw Invalid("The adjacency storage digest does not match its complete UTF8 document.");
            }
        }

        /// <summary>Validates the complete native document before any decoder consumes its storage records.</summary>
        private void ValidateAdjacencyDocument(
            JsonElement document,
            int shapeFormat
        )
        {
            RequireArray(document, 18);

            foreach (var table in document[13]
                .EnumerateArray())
            {
                RequireArray(table, 9);
            }

            if (document[0]
                    .GetInt32()
                != shapeFormat
                || document[1]
                    .GetString()
                != _identity)
            {
                throw Invalid("The complete storage document belongs to another format or definition.");
            }
        }

        /// <summary>Reads one role belonging to the exact declared adjacency table family.</summary>
        private GraphAdjacencyTableDescriptor AdjacencyTable(
            JsonElement table,
            GraphAdjacencyDeclaration declaration
        )
        {
            RequireArray(table, 4);
            var role = EnumValue<GraphAdjacencyTableRole>(table[0]);
            var name = Text(table[1]);

            if (_identity is null
                || name != GraphAdjacencyModelConvention.EntityName(_identity, role)
                || Text(table[2]) != declaration.TablePrefix + role
                || NullableText(table[3]) != declaration.Schema)
            {
                throw Invalid("An adjacency role does not belong to its declared complete table family.");
            }

            return new GraphAdjacencyTableDescriptor(role, name, Text(table[2]), NullableText(table[3]));
        }

        /// <summary>Reads one declared original witness against the actual source population.</summary>
        private GraphAdjacencyOriginalDescriptor AdjacencyOriginal(
            JsonElement original,
            IReadOnlyList<GraphSourceDescriptor> sources
        )
        {
            RequireArray(original, 9);
            var paths = original[1]
                .EnumerateArray()
                .Select(Text)
                .ToArray();

            if (paths.Length == 0
                || paths
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                != paths.Length
                || paths.Any(path => sources.All(source => !(source.Path == path
                    && source.Kind is GraphSourceKind.Edge))))
            {
                throw Invalid("An original decoder must identify actual declared original sources.");
            }

            return new GraphAdjacencyOriginalDescriptor(
                original[0]
                    .GetInt32(),
                paths,
                StoreObjectIdentifier.Table(Text(original[2]), NullableText(original[3])),
                Properties(original[4]),
                Properties(original[5]),
                Properties(original[6]),
                Properties(original[7]),
                Properties(original[8]));
        }

        /// <summary>Reads one declared endpoint witness against the actual source population.</summary>
        private GraphAdjacencyEndpointWitnessDescriptor AdjacencyEndpoint(
            JsonElement endpoint,
            IReadOnlyList<GraphSourceDescriptor> sources
        )
        {
            RequireArray(endpoint, 11);
            var source = sources.SingleOrDefault(source => source.Path == Text(endpoint[1])
                    && source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                ?? throw Invalid("An endpoint witness must select an actual node population.");

            if (source.Metadata.Name != Text(endpoint[2]))
            {
                throw Invalid(
                    "An endpoint witness cannot promote a host payload projection into participation.");
            }

            var canonical = Key(endpoint[5]) ?? throw Invalid("An endpoint canonical tuple is missing.");
            var selectedKind = Constant(endpoint[9]);

            if (source.Key is not { } sourceKey
                || canonical.CanonicalType != sourceKey.CanonicalType
                || canonical.Components.Count != sourceKey.Components.Count
                || canonical
                    .Components
                    .Where((component, index) =>
                        component.Literal != sourceKey.Components[index].Literal
                        || component.Property?.Metadata != sourceKey.Components[index].Property?.Metadata
                        || !component.Path.SequenceEqual(sourceKey.Components[index].Path))
                    .Any()
                || selectedKind
                != sourceKey.Components.FirstOrDefault(component => component.Path is ["Kind"])
                    ?.Literal)
            {
                throw Invalid("An endpoint decoder differs from its declared canonical node population.");
            }

            return new GraphAdjacencyEndpointWitnessDescriptor(
                endpoint[0]
                    .GetInt32(),
                source.Path,
                Text(endpoint[2]),
                StoreObjectIdentifier.Table(Text(endpoint[3]), NullableText(endpoint[4])),
                canonical,
                Properties(endpoint[6]),
                Properties(endpoint[7]),
                Properties(endpoint[8]),
                selectedKind,
                EnumValue<GraphAdjacencyEndpointSide>(endpoint[10]));
        }

        private ReadOnlyCollection<GraphPropertyDescriptor> Properties(
            JsonElement array
        ) => Array.AsReadOnly(
            array
                .EnumerateArray()
                .Select(Property)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }
}
