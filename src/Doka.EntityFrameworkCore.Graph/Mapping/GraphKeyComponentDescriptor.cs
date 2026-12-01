namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one mapped or immutable virtual coordinate, never a fabricated source property.</summary>
internal sealed class GraphKeyComponentDescriptor
{
    internal GraphKeyComponentDescriptor(
        int index,
        IReadOnlyList<string> path,
        Type clrType,
        GraphPropertyDescriptor? property,
        GraphConstantValue? literal,
        GraphNativeValueFacts? nativeValue = null,
        GraphKeyComparisonDescriptor? comparison = null
    )
    {
        if (property is null == literal is null
            || index < 0
            || (property is not null && property.ClrType != clrType)
            || (literal is not null && (literal.ValueType != clrType || literal.Value is null))
            || (comparison is not null && property is null))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A canonical component requires exactly one correctly typed mapped property or literal.");
        }

        Index = index;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Path = Array.AsReadOnly(path.ToArray());
        ClrType = clrType;
        Property = property;
        Literal = literal;
        NativeValue = nativeValue;
        Comparison = comparison;
        comparison?.Validate(property!.Metadata);
    }

    internal int Index { get; }
    internal IReadOnlyList<string> Path { get; }
    internal Type ClrType { get; }
    internal GraphPropertyDescriptor? Property { get; }
    internal GraphConstantValue? Literal { get; }
    internal GraphNativeValueFacts? NativeValue { get; }
    internal GraphKeyComparisonDescriptor? Comparison { get; }

    internal ValueConverter? Converter => Property?.Metadata.GetTypeMapping()
            .Converter
        ?? NativeValue?.Converter;

    internal RelationalTypeMapping? NativeMapping => Property?.Metadata.GetRelationalTypeMapping()
        ?? NativeValue?.Mapping;

    internal GraphKeyComponentDescriptor Rebind(
        IModel model
    )
    {
        var property = Property?.Rebind(model);

        return new GraphKeyComponentDescriptor(
            Index,
            Path,
            ClrType,
            property,
            Literal,
            NativeValue,
            Comparison?.Rebind(model));
    }
}
