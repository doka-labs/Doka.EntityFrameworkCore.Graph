namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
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
    }
}
