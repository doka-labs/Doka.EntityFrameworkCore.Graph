namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads registered canonical key coordinates and closed fixed-instance literals.</summary>
internal static class GraphQueryKeyBinding
{
    internal static IReadOnlyList<object?> Read(
        GraphKeyDescriptor descriptor,
        object key
    )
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

    internal static IReadOnlyList<object?> ReadFixed(
        GraphNativeValueFacts? native,
        object key
    )
    {
        // WHY: A proof-free fixed instance has a configured CLR literal without a native address codec.
        var value = native?.Converter is { } converter
            ? converter.ConvertToProvider(key)
            : key;

        return [GraphScalarValueCodec.Clone(value)];
    }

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
