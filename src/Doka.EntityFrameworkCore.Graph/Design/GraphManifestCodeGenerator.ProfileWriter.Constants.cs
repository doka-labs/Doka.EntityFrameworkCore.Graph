namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphManifestCodeGenerator
{
    private sealed partial class ProfileWriter
    {
        private object?[]? Native(
            GraphProviderModelFacts? facts
        ) => facts is null
            ? null
            :
            [
                facts.ProviderName, (int)facts.TimePrecision,
                facts
                    .Properties
                    .Select(property => new object?[]
                    {
                        property.EntityName,
                        property.PropertyName,
                        property.TableName,
                        property.Schema,
                        property.ColumnName,
                        property.ColumnType,
                        property.Collation,
                        property.ProviderClrType is null
                            ? null
                            : Type(property.ProviderClrType),
                        property.IsNullable,
                        property.MaxLength,
                        property.Precision,
                        property.Scale,
                        property.Unicode,
                        CharacterSet(property.CharacterSet),
                        property.ExpectedStagingDefaultSql,
                    })
                    .ToArray(),
                facts
                    .Indexes
                    .Select(index => new object?[]
                    {
                        index.EntityName,
                        index.Name,
                        index.SupportsLeftPrefix,
                        index.HasPrefixLengths,
                        index.HasUnsupportedOptions,
                        index.Reason,
                        index.IsPrincipalKey,
                        index.Properties.ToArray(),
                        index.Descending?.ToArray(),
                        index.PrefixLengths?.ToArray(),
                        index.Filter,
                        index.IsUnique,
                        index.FullText,
                        index.Spatial,
                        index.WithoutOverlaps,
                    })
                    .ToArray(),
                NativeValue(facts.FixedInstanceKey), facts.RequiresAccessPathQualification,
            ];

        private static object?[]? CharacterSet(
            GraphNativeCharacterSetFacts? facts
        ) => facts is null
            ? null
            : [facts.AnnotationName, facts.Value];

        private object?[]? NativeValue(
            GraphNativeValueFacts? facts,
            IProperty? nativeAnchor = null
        )
        {
            if (facts is null)
            {
                return null;
            }

            object?[]? anchor = nativeAnchor is null
                ? null
                : [nativeAnchor.DeclaringType.Name, nativeAnchor.Name];

            if (facts.Converter is { } converter)
            {
                if ((nativeAnchor ?? FixedAddressProperty()) is { } property
                    && property.ClrType == converter.ModelClrType
                    && facts.ProviderClrType == converter.ProviderClrType)
                {
                    GraphModelValidator.ValidateSelectedMapping(property);
                    GraphModelValidator.ValidateSelectedConverter(converter);
                    anchor = [property.DeclaringType.Name, property.Name];
                }

                if (anchor is null)
                {
                    Fail("The standalone native converter has no mapped generated-model property binding.");
                }
            }

            return
            [
                facts.ColumnType, Type(facts.ProviderClrType), facts.MaxLength, facts.Precision, facts.Scale,
                facts.Unicode, facts.Collation, anchor, facts.IsColumnTypeConfigured, CharacterSet(facts.CharacterSet),
            ];
        }

        private object?[]? Constant(
            GraphConstantValue? constant,
            IProperty? mappedProperty = null,
            ValueConverter? converter = null
        )
        {
            if (constant is null)
            {
                return null;
            }

            if (_descriptor.HostReadProofs.Count > 0
                && _descriptor.FixedInstanceKey is { } fixedKey
                && constant.ValueType == _descriptor.GraphKeyType
                && _descriptor
                    .FixedInstanceComparer()
                    .Equals(constant.Value, fixedKey.UntypedValue))
            {
                // WHY: Fixed dependency reads borrow the same mapped constant authority as the
                // definition; generated models must not require a second converter or invoke a host getter.
                mappedProperty ??= FixedAddressProperty();
                converter ??= _descriptor.NativeFacts?.FixedInstanceKey?.Converter;
            }

            var type = Type(constant.ValueType);
            var culture = CultureInfo.InvariantCulture;

            return constant.Value switch
            {
                null => [type, "null", null],
                string value => [type, "string", value],
                bool value => [type, "bool", value],
                char value => [type, "char", value.ToString()],
                byte or sbyte or short or ushort or int or uint or long or ulong =>
                    [type, "integer", Convert.ToString(constant.Value, culture)],
                decimal value => [type, "decimal", value.ToString(culture)],
                double value => [type, "double", value.ToString("R", culture)],
                float value => [type, "float", value.ToString("R", culture)],
                Guid value => [type, "guid", value.ToString("D")],
                TimeSpan value => [type, "duration", value.Ticks],
                DateTime value => [type, "datetime", new object?[] { value.Ticks, (int)value.Kind }],
                DateTimeOffset value => [type, "offset", new object?[] { value.Ticks, value.Offset.Ticks }],
                Enum value => [type, "enum", value.ToString("D")],
                byte[] value => [type, "bytes", Convert.ToBase64String(value)],
                Type value => [type, "type", Type(value)],
                Delegate value when _shape =>
                [
                    type, "opaque-delegate", 1,
                    value
                        .GetInvocationList()
                        .Select(item => new object?[]
                        {
                            Method(item.Method),
                            item.Target is null
                                ? null
                                : Type(item.Target.GetType()),
                        })
                        .ToArray(),
                ],
                DbContext when _shape => [type, "context-parameter", 1],
                _ when _shape => [type, "opaque-value", 1],
                _ => MappedConstant(constant, mappedProperty, converter),
            };
        }

        private IProperty? FixedAddressProperty()
        {
            return _descriptor.PrivateInstanceProofs is null
                ? null
                : _descriptor
                    .Sources[0]
                    .Metadata
                    .Model
                    .FindEntityType(GraphConstraintReconciler.ProofEntityName(_descriptor.Identity, null))
                    ?.FindProperty("GraphAddress0");
        }

        private object?[] MappedConstant(
            GraphConstantValue constant,
            IProperty? property,
            ValueConverter? converter
        )
        {
            if (property is null
                || converter is null
                || property.ClrType != constant.ValueType
                || converter.ModelClrType != constant.ValueType
                || _descriptor.NativeFacts?.FixedInstanceKey?.ProviderClrType != converter.ProviderClrType)
            {
                return Unsupported(
                    "Constant type '"
                    + constant.ValueType
                    + "' is outside the closed compiled profile.");
            }

            GraphModelValidator.ValidateSelectedMapping(property);
            GraphModelValidator.ValidateSelectedConverter(converter);
            var provider = converter.ConvertToProvider(constant.Value);

            if (provider is not null
                && (Nullable.GetUnderlyingType(converter.ProviderClrType) ?? converter.ProviderClrType)
                != provider.GetType())
            {
                return Unsupported("A mapped fixed constant changed its declared native provider value type.");
            }

            return
            [
                Type(constant.ValueType), "mapped",
                new object?[]
                {
                    property.DeclaringType.Name,
                    property.Name,
                    Constant(new GraphConstantValue(converter.ProviderClrType, provider)),
                },
            ];
        }
    }
}
