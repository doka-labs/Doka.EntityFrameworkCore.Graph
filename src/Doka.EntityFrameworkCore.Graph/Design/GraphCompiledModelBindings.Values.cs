namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        private GraphPropertyDescriptor? OptionalProperty(
            JsonElement value
        ) => IsNull(value)
            ? null
            : Property(value);

        private GraphPropertyDescriptor Property(
            JsonElement value
        ) => Property(value, true);

        private GraphPropertyDescriptor Property(
            JsonElement value,
            bool selected
        )
        {
            RequireArray(value, 2);
            var entityName = Text(value[0]);
            var name = Text(value[1]);
            var property = _model
                    .FindEntityType(entityName)
                    ?.FindProperty(name)
                ?? throw Invalid($"Generated graph property '{entityName}.{name}' is missing.");

            if (selected)
            {
                GraphModelValidator.ValidateSelectedMapping(property, property.GetTypeMapping());
            }

            return new GraphPropertyDescriptor(
                property,
                _native
                    ?.Properties
                    .Where(fact => fact.EntityName == entityName
                        && fact.PropertyName == name)
                    .ToArray()
                ?? []);
        }

        private static GraphPrivateProofDescriptor? Proof(
            JsonElement value
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 4);

            return new GraphPrivateProofDescriptor(
                Text(value[0]),
                NullableText(value[1]),
                value[2]
                    .GetBoolean(),
                value[3]
                    .GetBoolean());
        }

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
                .Select(property =>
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
                })
                .ToArray();

            var indexes = value[3]
                .EnumerateArray()
                .Select(index =>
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
                })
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

        private GraphConstantValue? Constant(
            JsonElement value
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 3);
            var type = Resolve(value[0]);
            var effectiveType = Nullable.GetUnderlyingType(type) ?? type;
            var data = value[2];
            var culture = CultureInfo.InvariantCulture;
            var kind = Text(value[1]);
            var result = kind switch
            {
                "null" => null,
                "string" => Text(data),
                "bool" => data.GetBoolean(),
                "char" when Text(data)
                        .Length
                    == 1 => Text(data)[0],
                "integer" => Integer(Text(data), effectiveType),
                "decimal" => decimal.Parse(Text(data), culture),
                "double" => double.Parse(Text(data), culture),
                "float" => float.Parse(Text(data), culture),
                "guid" => Guid.ParseExact(Text(data), "D"),
                "duration" => TimeSpan.FromTicks(data.GetInt64()),
                "datetime" => new DateTime(
                    data[0]
                        .GetInt64(),
                    EnumValue<DateTimeKind>(data[1])),
                "offset" => new DateTimeOffset(
                    data[0]
                        .GetInt64(),
                    TimeSpan.FromTicks(
                        data[1]
                            .GetInt64())),
                "enum" when effectiveType.IsEnum => Enum.Parse(effectiveType, Text(data)),
                "bytes" => Convert.FromBase64String(Text(data)),
                "type" => Resolve(data),
                "mapped" => MappedConstant(data, type),
                _ => throw Invalid("A constant uses an unknown primitive token."),
            };

            if (result is null
                ? type.IsValueType && Nullable.GetUnderlyingType(type) is null
                : effectiveType != result.GetType() && !(effectiveType == typeof(Type) && result is Type))
            {
                throw Invalid("A primitive constant does not match its declared known type.");
            }

            return new GraphConstantValue(type, result);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object? MappedConstant(
            JsonElement value,
            Type modelType
        )
        {
            RequireArray(value, 3);
            var property = FixedAddress(value[0], value[1]);
            var mapping = property.GetTypeMapping();
            GraphModelValidator.ValidateSelectedMapping(property, mapping);
            var converter = mapping.Converter
                ?? property.GetValueConverter()
                ?? throw Invalid("A converted fixed constant requires its actual mapped converter.");

            if (property.ClrType != modelType
                || converter.ModelClrType != modelType
                || _native?.FixedInstanceKey?.ProviderClrType != converter.ProviderClrType)
            {
                throw Invalid("A converted fixed constant changed its actual model or provider type.");
            }

            RequireArray(value[2], 3);

            if (Text(value[2][1]) == "mapped")
            {
                throw Invalid("A converted fixed constant requires one closed primitive provider value.");
            }

            var provider = Constant(value[2])
                ?? throw Invalid("A converted fixed constant is missing its provider value.");

            if (provider.ValueType != converter.ProviderClrType)
            {
                throw Invalid("A converted fixed constant has a different provider value type.");
            }

            var result = converter.ConvertFromProvider(provider.Value);
            GraphModelValidator.ValidateCapture(result);

            return result;
        }

        private IProperty NativeAnchor(
            JsonElement entityName,
            JsonElement propertyName
        )
        {
            var name = Text(entityName);
            var entity = _model.FindEntityType(name);

            if (_identity is not null
                && _privateDeclarations is { } declarations
                && declarations.TryGetValue(name, out var declaration))
            {
                // WHY: Early parsing can establish only the real declared address coordinate.
                // The complete key-origin obligation is checked before the descriptor is published.
                return GraphPrivateProofSchema.NativeAnchor(
                    _model,
                    _identity,
                    declaration.SourcePath,
                    declaration.Storage,
                    Text(propertyName));
            }

            if (_identity is not null
                && entity is not null
                && ((name.StartsWith(GraphWorksetDescriptor.Name(_identity) + ":", StringComparison.Ordinal)
                        && entity.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                            ?.Value is true)
                    || (Enum
                            .GetValues<GraphAdjacencyTableRole>()
                            .Any(role =>
                                name == GraphAdjacencyModelConvention.EntityName(_identity, role))
                        && entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName)
                            ?.Value is string marker
                        && marker == name)))
            {
                return entity.FindProperty(Text(propertyName)) ?? throw Invalid("A native scalar anchor is missing.");
            }

            return FixedAddress(entityName, propertyName);
        }

        private IProperty FixedAddress(
            JsonElement entityName,
            JsonElement propertyName
        )
        {
            if (_identity is null
                || Text(entityName) != GraphConstraintReconciler.ProofEntityName(_identity, null)
                || Text(propertyName) != "GraphAddress0")
            {
                throw Invalid("A converted fixed constant requires its declared proof-address property.");
            }

            return _model
                    .FindEntityType(Text(entityName))
                    ?.FindProperty(Text(propertyName))
                ?? throw Invalid("The generated fixed-address property is missing.");
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private static object Integer(
            string value,
            Type type
        )
        {
            var culture = CultureInfo.InvariantCulture;

            // WHY: Box each declared primitive before combining arms so numeric inference cannot promote its type.
            return type switch
            {
                _ when type == typeof(long) => long.Parse(value, culture),
                _ when type == typeof(int) => int.Parse(value, culture),
                _ when type == typeof(short) => short.Parse(value, culture),
                _ when type == typeof(byte) => byte.Parse(value, culture),
                _ when type == typeof(ulong) => ulong.Parse(value, culture),
                _ when type == typeof(uint) => uint.Parse(value, culture),
                _ when type == typeof(ushort) => ushort.Parse(value, culture),
                _ when type == typeof(sbyte) => sbyte.Parse(value, culture),
                _ => throw Invalid("An integer constant has no declared primitive integer type."),
            };
        }

        private Type Resolve(
            JsonElement value
        ) => TryResolveType(Text(value), _knownTypes, out var type)
            ? type
            : throw Invalid("A type token is not among the actual model and declared known types.");

        private static T EnumValue<T>(
            JsonElement value
        )
            where T : struct, Enum
        {
            var result = (T)Enum.ToObject(typeof(T), value.GetInt32());

            return Enum.IsDefined(result)
                ? result
                : throw Invalid("A graph manifest enum value is unknown.");
        }

        internal static string Text(
            JsonElement value
        ) => value.GetString()
            ?? throw Invalid("A required graph manifest string is null.");

        private static string? NullableText(
            JsonElement value
        ) => IsNull(value)
            ? null
            : Text(value);

        private static int? NullableInt(
            JsonElement value
        ) => IsNull(value)
            ? null
            : value.GetInt32();

        private static bool? NullableBool(
            JsonElement value
        ) => IsNull(value)
            ? null
            : value.GetBoolean();

        private static bool IsNull(
            JsonElement value
        ) => value.ValueKind is JsonValueKind.Null;

        private sealed record PrivateAnchorDeclaration(
            string? SourcePath,
            GraphPrivateProofDescriptor Storage
        );
    }
}
