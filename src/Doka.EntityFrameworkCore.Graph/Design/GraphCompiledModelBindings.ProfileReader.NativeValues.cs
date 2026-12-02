namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        private GraphProviderModelFacts? Native(
            JsonElement value
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 6);
            var properties = value[2]
                .EnumerateArray()
                .Select(NativeProperty)
                .ToArray();

            var indexes = value[3]
                .EnumerateArray()
                .Select(NativeIndex)
                .ToArray();

            return new GraphProviderModelFacts(
                Text(value[0]),
                EnumValue<GraphTimePrecision>(value[1]),
                properties,
                indexes,
                NativeValue(value[4]),
                value[5]
                    .GetBoolean());
        }

        private GraphNativePropertyFacts NativeProperty(
            JsonElement property
        )
        {
            RequireArray(property, 15);

            return new GraphNativePropertyFacts(
                Text(property[0]),
                Text(property[1]),
                NullableText(property[2]),
                NullableText(property[3]),
                NullableText(property[4]),
                NullableText(property[5]),
                NullableText(property[6]),
                IsNull(property[7])
                    ? null
                    : Resolve(property[7]),
                property[8]
                    .GetBoolean(),
                NullableInt(property[9]),
                NullableInt(property[10]),
                NullableInt(property[11]),
                NullableBool(property[12]))
            {
                CharacterSet = CharacterSet(property[13]),
                ExpectedStagingDefaultSql = NullableText(property[14]),
            };
        }

        private GraphNativeIndexFacts NativeIndex(
            JsonElement index
        )
        {
            RequireArray(index, 15);

            return new GraphNativeIndexFacts(
                Text(index[0]),
                Text(index[1]),
                index[2]
                    .GetBoolean(),
                index[3]
                    .GetBoolean(),
                index[4]
                    .GetBoolean(),
                NullableText(index[5]))
            {
                IsPrincipalKey = index[6]
                    .GetBoolean(),
                Properties = Array.AsReadOnly(
                    index[7]
                        .EnumerateArray()
                        .Select(Text)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()),
                Descending = IsNull(index[8])
                    ? null
                    : Array.AsReadOnly(
                        index[8]
                            .EnumerateArray()
                            .Select(item => item.GetBoolean())

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()),
                PrefixLengths = IsNull(index[9])
                    ? null
                    : Array.AsReadOnly(
                        index[9]
                            .EnumerateArray()
                            .Select(item => item.GetInt32())

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()),
                Filter = NullableText(index[10]),
                IsUnique = index[11]
                    .GetBoolean(),
                FullText = index[12]
                    .GetBoolean(),
                Spatial = index[13]
                    .GetBoolean(),
                WithoutOverlaps = index[14]
                    .GetBoolean(),
            };
        }

        private GraphNativeValueFacts? NativeValue(
            JsonElement value
        ) => NativeValue(value, out _);

        private GraphNativeValueFacts? NativeValue(
            JsonElement value,
            out IProperty? privateAnchor
        )
        {
            privateAnchor = null;

            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 10);
            ValueConverter? converter = null;
            RelationalTypeMapping? nativeMapping = null;

            if (!IsNull(value[7]))
            {
                RequireArray(value[7], 2);
                var property = NativeAnchor(value[7][0], value[7][1]);
                var mapping = property.GetRelationalTypeMapping();
                nativeMapping = mapping;
                GraphModelValidator.ValidateSelectedMapping(property, mapping);
                converter = mapping.Converter ?? property.GetValueConverter();

                if (_privateDeclarations?.ContainsKey(property.DeclaringType.Name) is true
                    || (property.DeclaringType.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                            ?.Value is true
                        && property.DeclaringType.Name.Contains(":Literal:", StringComparison.Ordinal)))
                {
                    privateAnchor = property;
                }

                if ((converter is not null && converter.ModelClrType != property.ClrType)
                    || (converter?.ProviderClrType ?? mapping.ClrType) != Resolve(value[1]))
                {
                    throw Invalid("The generated standalone converter changed its actual model or provider type.");
                }
            }

            return new GraphNativeValueFacts(
                Text(value[0]),
                Resolve(value[1]),
                NullableInt(value[2]),
                NullableInt(value[3]),
                NullableInt(value[4]),
                NullableBool(value[5]),
                NullableText(value[6]),
                converter)
            {
                IsColumnTypeConfigured = value[8]
                    .GetBoolean(),
                CharacterSet = CharacterSet(value[9]),
                Mapping = nativeMapping,
            };
        }

        private static GraphNativeCharacterSetFacts? CharacterSet(
            JsonElement value
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 2);

            return new GraphNativeCharacterSetFacts(Text(value[0]), Text(value[1]));
        }
    }
}
