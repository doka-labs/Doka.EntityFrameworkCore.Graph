namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        /// <summary>Restores only the closed coverage grammar against caller-known model identities.</summary>
        private ReadOnlyCollection<GraphHostReadProofDescriptor> Coverage(
            JsonElement value,
            out GraphStorageShape? shape,
            out IReadOnlyList<GraphStorageCheckFacts>? checks
        )
        {
            shape = null;
            checks = null;

            if (IsNull(value))
            {
                return [];
            }

            RequireArray(value, 3);

            if (value[0]
                    .GetInt32()
                != 1)
            {
                throw Invalid("The host-read coverage record version is unknown.");
            }

            var proofs = value[1]
                .EnumerateArray()
                .Select(proof =>
                {
                    RequireArray(proof, 6);
                    var dependencies = proof[5]
                        .EnumerateArray()
                        .Select(dependency =>
                        {
                            RequireArray(dependency, 4);
                            var entity = _model.FindEntityType(Text(dependency[0]))
                                ?? throw Invalid("A declared host-read dependency root is missing.");

                            return new GraphHostReadDependencyDescriptor(
                                entity,
                                Key(dependency[1], fixedDomain: _fixedInstance is not null)
                                ?? throw Invalid("A host-read domain key is missing."),
                                dependency[2]
                                    .EnumerateArray()
                                    .Select(Property)
                                    .ToArray(),
                                dependency[3]
                                    .EnumerateArray()
                                    .Select(Property)
                                    .ToArray());
                        })
                        .ToArray();

                    return new GraphHostReadProofDescriptor(
                        Text(proof[0]),
                        Resolve(proof[1]),
                        NullableText(proof[2]),
                        proof[3]
                            .GetBoolean(),
                        proof[4]
                            .EnumerateArray()
                            .Select(Text)
                            .ToArray(),
                        dependencies);
                })
                .ToArray();

            if (proofs.Length == 0)
            {
                throw Invalid("A present host-read coverage record cannot be empty.");
            }

            (shape, checks) = Storage(value[2]);

            return Array.AsReadOnly(proofs);
        }

        /// <summary>Validates native storage shared by creation, coverage and declared private proofs.</summary>
        private (GraphStorageShape Shape, IReadOnlyList<GraphStorageCheckFacts> Checks) Storage(
            JsonElement value
        )
        {
            RequireArray(value, 4);
            var format = value[0]
                .GetInt32();

            var document = Text(value[1]);
            var digest = Text(value[2]);

            if (format != GraphManifest.StorageFormat
                || digest
                != Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(document))))
            {
                throw Invalid("The native storage format or complete document digest is invalid.");
            }

            using var parsed = JsonDocument.Parse(
                document,
                new JsonDocumentOptions { MaxDepth = 1024 });

            RequireArray(parsed.RootElement, 18);

            if (parsed
                    .RootElement[0]
                    .GetInt32()
                != format
                || parsed
                    .RootElement[1]
                    .GetString()
                != _identity)
            {
                throw Invalid("The native storage document belongs to another format or definition.");
            }

            return (new GraphStorageShape(format, document, digest),
                ReadStorageChecks(value[3], parsed.RootElement));
        }

        /// <summary>Matches each retained CHECK owner and SQL list to its complete captured table document.</summary>
        private static ReadOnlyCollection<GraphStorageCheckFacts> ReadStorageChecks(
            JsonElement value,
            JsonElement shape
        )
        {
            var captured = value
                .EnumerateArray()
                .Select(check =>
                {
                    RequireArray(check, 2);

                    return new GraphStorageCheckFacts(
                        Text(check[0]),
                        check[1]
                            .EnumerateArray()
                            .Select(Text)
                            .ToArray());
                })
                .ToArray();

            var owners = new Dictionary<string, GraphStorageCheckFacts>(captured.Length, StringComparer.Ordinal);

            // WHY: Reject the first duplicate CHECK owner while building the actual owner map in document order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var check in captured)
            {
                if (!owners.TryAdd(check.EntityName, check))
                {
                    throw Invalid("Captured native CHECK owners cannot be duplicated.");
                }
            }

            // WHY: Runtime EF cannot supply CHECK SQL. Each retained copy must agree with
            // its own complete document, even when another valid storage slot is selected.
            foreach (var table in shape[13]
                .EnumerateArray())
            {
                RequireArray(table, 9);
                var name = Text(table[0]);

                if (!owners.Remove(name, out var checks)
                    || !checks.Sql.SequenceEqual(
                        table[6]
                            .EnumerateArray()
                            .Select(Text),
                        StringComparer.Ordinal))
                {
                    throw Invalid("Captured native CHECK facts differ from their complete storage table document.");
                }
            }

            return owners.Count != 0
                ? throw Invalid("Captured native CHECK facts contain a foreign storage table owner.")
                : Array.AsReadOnly(captured);
        }

        private static void ValidateNativeProperties(
            GraphModelDescriptor descriptor
        )
        {
            var model = descriptor.Sources[0].Metadata.Model;

            var nativeProperties = descriptor.NativeFacts?.Properties ?? [];

            // WHY: Use indexed traversal of the fact list to validate captured native property facts in their stored
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var factIndex = 0; factIndex < nativeProperties.Count; factIndex++)
            {
                var fact = nativeProperties[factIndex];

                var property = model
                        .FindEntityType(fact.EntityName)
                        ?.FindProperty(fact.PropertyName)
                    ?? throw Invalid("A captured native property is absent from the actual model.");

                var mapping = property.GetRelationalTypeMapping();
                var table = fact.TableName is { } name
                    ? StoreObjectIdentifier.Table(name, fact.Schema)
                    : throw Invalid("A captured native property requires its actual physical table.");

                var precision = property.GetPrecision() ?? mapping.Precision;

                if (property.GetColumnName(table) != fact.ColumnName
                    || !StringComparer.OrdinalIgnoreCase.Equals(
                        property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                            ?.Value as string
                        ?? mapping.StoreType,
                        fact.ColumnType)
                    || (mapping.Converter?.ProviderClrType ?? mapping.ClrType) != fact.ProviderClrType
                    || property.IsColumnNullable(table) != fact.IsNullable
                    || (property.GetMaxLength() ?? mapping.Size) != fact.MaxLength
                    || (precision is not null && precision != fact.Precision)
                    || (property.GetScale() ?? mapping.Scale) != fact.Scale
                    || (property.IsUnicode() ?? mapping.IsUnicode) != fact.Unicode)
                {
                    throw Invalid("Captured native facts differ from the actual runtime property representation.");
                }
            }
        }
    }
}
