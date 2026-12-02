namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads registered canonical key coordinates and closed fixed-instance literals.</summary>
internal static class GraphQueryKeyBinding
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal static IReadOnlyList<object?> Read<TKey>(
        GraphKeyDescriptor descriptor,
        TKey key
    )
        where TKey : notnull
    {
        var values = new object?[descriptor.Components.Count];

        for (var index = 0; index < descriptor.Components.Count; index++)
        {
            var component = descriptor.Components[index];
            var value = ReadPath(descriptor.CanonicalType, key, component.Path);
            values[index] = component.Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value;
        }

        return values;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal static IReadOnlyList<object?> ReadFixed<TKey>(
        GraphNativeValueFacts? native,
        TKey key
    )
        where TKey : notnull
    {
        // WHY: A proof-free fixed instance has a configured CLR literal without a native address codec.
        var value = native?.Converter is { } converter
            ? converter.ConvertToProvider(key)
            : key;

        return [GraphScalarValueCodec.Clone(value)];
    }

    // WHY: Component paths are read through PropertyInfo and FieldInfo, which take and return values as object.
    private static object? ReadPath(
        Type canonicalType,
        object key,
        IReadOnlyList<string> path
    )
    {
        var value = key;
        var type = canonicalType;

        for (var index = 0; index < path.Count && value is not null; index++)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            if (type.GetProperty(path[index], flags) is { } property)
            {
                try
                {
                    value = property.GetValue(value);
                }
                catch (TargetInvocationException failure) when (failure.InnerException is { } primary)
                {
                    GraphReadCleanup.Throw(primary);
                }

                type = property.PropertyType;
            }
            else if (type.GetField(path[index], flags) is { } field)
            {
                value = field.GetValue(value);
                type = field.FieldType;
            }
            else
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A registered canonical key coordinate has no matching member.");
            }
        }

        return value;
    }
}
