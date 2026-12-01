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
