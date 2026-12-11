namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    /// <summary>Validates generated known types against the same closed manifest before any typed access.</summary>
    internal static IReadOnlyList<Type> ReadAccessTypes(
        IModel model
    )
    {
        var annotation = model.FindAnnotation(AccessTypesAnnotationName);
        var manifestAnnotation = model.FindAnnotation(GraphManifest.AnnotationName);
        var entries = model
            .GetAnnotations()
            .Where(item => item.Name.StartsWith(
                AccessTypesAnnotationName + ":",
                StringComparison.Ordinal))
            .ToArray();

        if (manifestAnnotation is null)
        {
            if (annotation is not null
                || entries.Length != 0
                || model
                    .GetAnnotations()
                    .Any(item =>
                        item.Name.StartsWith(HostReadProofInventoryAnnotationName + ":", StringComparison.Ordinal)))
            {
                throw Invalid("Known graph access types require the actual generated manifest.");
            }

            return Array.Empty<Type>();
        }

        if (manifestAnnotation.Value is not string manifest)
        {
            throw Invalid("A present graph manifest requires its closed string representation.");
        }

        if (annotation?.Value is not int count
            || count < 0)
        {
            throw Invalid("The generated manifest requires its closed known-access count.");
        }

        return ReadManifest(
            manifest,
            definitions => ReadKnownAccessTypes(model, definitions, count, entries));
    }

    /// <summary>Resolves every generated definition to its unique known access type in document order.</summary>
    private static ReadOnlyCollection<Type> ReadKnownAccessTypes(
        IModel model,
        JsonElement definitions,
        int count,
        IAnnotation[] entries
    )
    {
        ValidateCoverageInventory(model, definitions);
        ValidateNodeIndexInventory(model, definitions);

        if (definitions.GetArrayLength() != count
            || entries.Length != count)
        {
            throw Invalid("The generated known-access inventory has a different closed definition count.");
        }

        var known = new Dictionary<string, Type>(StringComparer.Ordinal);

        for (var index = 0; index < count; index++)
        {
            // WHY: Exact canonical names plus equal cardinality reject holes, extras and ordinal
            // aliases such as 01. No integer parser or dynamically discovered type can fill a slot.
            if (model.FindAnnotation(AccessTypeAnnotationName(index))
                        ?.Value switch
                    {
                        string token => LoadType(token),
                        Type actual => actual,
                        _ => null,
                    } is not { } type
                || type.IsAbstract
                || type.ContainsGenericParameters
                || !typeof(GraphAccess).IsAssignableFrom(type)
                || !known.TryAdd(TypeToken(type), type))
            {
                throw Invalid("The generated known-access inventory contains an invalid or duplicate type.");
            }
        }

        var ordered = new Type[count];
        var position = 0;

        // WHY: Validate JSON tokens and write each resolved type into its document ordinal in the same pass.
        // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
        foreach (var definition in definitions.EnumerateArray())
        {
            var token = definition[0]
                .GetString();

            if (token is null
                || !known.Remove(token, out var type))
            {
                throw Invalid("A generated definition has no unique actual known access type.");
            }

            ordered[position++] = type;
        }

        return Array.AsReadOnly(ordered);
    }

    /// <summary>Reads one generated known-access token; release candidate 1 models stored the actual Type.</summary>
    private static string? AccessTypeToken(
        IModel model,
        int index
    ) => model.FindAnnotation(AccessTypeAnnotationName(index))
            ?.Value switch
        {
            string token => token,
            Type type => TypeToken(type),
            _ => null,
        };

    /// <summary>Loads the one CLR type whose token is exactly the given generated token.</summary>
    internal static Type? LoadType(
        string token
    )
    {
        try
        {
            var parts = token.Split('|');
            Type? type = null;

            if (parts.Length == 2
                && parts[0]
                    .StartsWith('A')
                && int.TryParse(
                    parts[0]
                        .AsSpan(1),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var rank)
                && LoadType(Decode(parts[1])) is { } element)
            {
                type = rank == 1
                    ? element.MakeArrayType()
                    : element.MakeArrayType(rank);
            }
            else if (parts is ["G", _, _, ..]
                && LoadType(Decode(parts[1])) is { IsGenericTypeDefinition: true } generic)
            {
                var arguments = new Type[parts.Length - 2];

                for (var index = 0; index < arguments.Length; index++)
                {
                    if (LoadType(Decode(parts[index + 2])) is not { } argument)
                    {
                        return null;
                    }

                    arguments[index] = argument;
                }

                type = generic.MakeGenericType(arguments);
            }
            else if (parts.Length == 1
                && token.IndexOf(':') is > 0 and var separator)
            {
                // WHY: The token names the declaring assembly, so the type loads without the namespace imports of
                // generated sources and a same-name type of another assembly cannot take its place.
                type = Assembly
                    .Load(new AssemblyName(token[..separator]))
                    .GetType(token[(separator + 1)..], false, false);
            }

            return type is not null && StringComparer.Ordinal.Equals(TypeToken(type), token)
                ? type
                : null;
        }
        catch (Exception exception) when (exception is ArgumentException
            or FormatException
            or OverflowException
            or IOException
            or BadImageFormatException)
        {
            return null;
        }
    }

    internal static string TypeToken(
        Type type
    )
    {
        if (type.IsArray)
        {
            return "A"
                + type
                    .GetArrayRank()
                    .ToString(CultureInfo.InvariantCulture)
                + "|"
                + Encode(TypeToken(type.GetElementType()!));
        }

        if (type is { IsGenericType: true, IsGenericTypeDefinition: false })
        {
            return "G|"
                + Encode(TypeToken(type.GetGenericTypeDefinition()))
                + "|"
                + string.Join(
                    "|",
                    type
                        .GetGenericArguments()
                        .Select(argument => Encode(TypeToken(argument))));
        }

        // WHY: Generated source can be recompiled after an application version bump. Only
        // explicitly known CLR types resolve this token; assembly versions are not model shape.
        return (type.Assembly.GetName()
                    .Name
                ?? string.Empty)
            + ":"
            + (type.FullName ?? type.Name);
    }

    internal static bool TryResolveType(
        string token,
        Dictionary<string, Type> known,
        [NotNullWhen(true)] out Type? type
    )
    {
        if (known.TryGetValue(token, out type))
        {
            return true;
        }

        try
        {
            var parts = token.Split('|');

            if (parts.Length == 2
                && parts[0]
                    .StartsWith('A')
                && int.TryParse(
                    parts[0]
                        .AsSpan(1),
                    out var rank)
                && TryResolveType(Decode(parts[1]), known, out var element))
            {
                type = rank == 1
                    ? element.MakeArrayType()
                    : element.MakeArrayType(rank);
            }
            else if (parts is ["G", _, _, ..]
                && known.TryGetValue(Decode(parts[1]), out var generic)
                && generic.IsGenericTypeDefinition)
            {
                var arguments = new Type[parts.Length - 2];

                for (var index = 0; index < arguments.Length; index++)
                {
                    if (!TryResolveType(Decode(parts[index + 2]), known, out var argument))
                    {
                        type = null;

                        return false;
                    }

                    arguments[index] = argument;
                }

                type = generic.MakeGenericType(arguments);
            }

            if (type is not null)
            {
                known[token] = type;

                return true;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            type = null;
        }

        return false;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static Dictionary<string, Type> CreateKnownTypes(
        IModel model,
        Type accessType
    )
    {
        var inventory = new KnownTypeInventory(model, accessType);

        foreach (var type in s_coreKnownTypes)
        {
            inventory.Add(type);
        }

        foreach (var type in s_expandedKnownTypes)
        {
            inventory.Add(type, true);
        }

        inventory.Add(accessType);

        foreach (var annotation in model.GetAnnotations())
        {
            if (annotation.Name.StartsWith(GraphNodeIndexModelAnnotations.TypePrefix, StringComparison.Ordinal))
            {
                // WHY: The generated key-type inventory authorizes these keys before profile reading.
                inventory.Add(
                    annotation.Value switch
                    {
                        string token => LoadType(token),
                        Type actual => actual,
                        _ => null,
                    }
                    ?? throw Invalid("A generated node-index key type cannot be loaded."));
            }
        }

        foreach (var entity in model.GetEntityTypes())
        {
            inventory.Add(entity.ClrType);

            foreach (var property in entity.GetProperties())
            {
                inventory.Add(property.ClrType);

                if (property.GetValueConverter() is { } converter)
                {
                    inventory.Add(converter.ProviderClrType);
                }
            }
        }

        return inventory.Known;
    }
}
