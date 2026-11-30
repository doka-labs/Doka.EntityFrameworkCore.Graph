namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconstructs the closed declarative profile against a caller-known access and actual EF model.</summary>
internal static partial class GraphCompiledModelBindings
{
    internal const string AccessTypesAnnotationName = "Doka:Graph:KnownAccessTypes";
    internal const string HostReadProofInventoryAnnotationName = "Doka:Graph:HostReadProofInventory";

    /// <summary>Pairs selected coverage names with the existing actual known-access ordinal.</summary>
    internal static string HostReadProofInventoryItemName(
        int index
    ) => HostReadProofInventoryAnnotationName
        + ":"
        + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Names one canonical ordinal in the closed generated known-access inventory.</summary>
    internal static string AccessTypeAnnotationName(
        int index
    ) => AccessTypesAnnotationName + ":" + index.ToString(CultureInfo.InvariantCulture);

    internal static GraphModelDescriptor Read(
        IModel model,
        Type accessType
    ) => model.FindAnnotation(GraphManifest.AnnotationName)
        ?.Value is not string manifest
        ? throw new GraphMappingException(
            GraphMappingFailureReason.MissingMapping,
            $"Access '{accessType}' has no finalized graph mapping in this actual EF model.")
        : ReadManifest(
            manifest,
            definitions =>
            {
                ValidateCoverageInventory(model, definitions);
                ValidateNodeIndexInventory(model, definitions);

                // WHY: Read JSON definitions in document order while preserving validation and the first matching
                // access type.
                // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
                foreach (var definition in definitions.EnumerateArray())
                {
                    if (StringComparer.Ordinal.Equals(
                        definition[0]
                            .GetString(),
                        TypeToken(accessType)))
                    {
                        return definition[14].ValueKind is not JsonValueKind.Null
                            ? throw new GraphMappingException(
                                GraphMappingFailureReason.CompiledProfileUnsupported,
                                definition[14]
                                    .GetString()
                                ?? "This graph requires ordinary model bindings.")
                            : new ProfileReader(model, accessType).Definition(definition);
                    }
                }

                throw new GraphMappingException(
                    GraphMappingFailureReason.MissingMapping,
                    $"The graph manifest does not declare caller-known access '{accessType}'.");
            });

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
            definitions =>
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
                            ?.Value is not Type type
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
            });
    }

    /// <summary>Checks selected-record presence independently of the manifest coverage slots.</summary>
    private static void ValidateCoverageInventory(
        IModel model,
        JsonElement definitions
    )
    {
        var markers = model
            .GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(
                HostReadProofInventoryAnnotationName + ":",
                StringComparison.Ordinal))
            .ToArray();

        if (model.FindAnnotation(AccessTypesAnnotationName)
                ?.Value is not int count
            || count < 0)
        {
            throw Invalid("Host-read coverage requires the actual closed known-access inventory.");
        }

        var consumed = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < count; index++)
        {
            if (model.FindAnnotation(AccessTypeAnnotationName(index))
                    ?.Value is not Type accessType)
            {
                throw Invalid("A host-read inventory ordinal has no actual caller-known access type.");
            }

            var token = TypeToken(accessType);
            var matches = definitions
                .EnumerateArray()
                .Where(definition => definition[0]
                        .GetString()
                    == token)
                .ToArray();

            if (matches.Length != 1)
            {
                throw Invalid("A host-read inventory ordinal requires one exact manifest access definition.");
            }

            var name = HostReadProofInventoryItemName(index);
            var marker = model.FindAnnotation(name);
            string[] expected = [];

            if (marker is not null)
            {
                if (marker.Value is not string text)
                {
                    throw Invalid("A host-read inventory marker requires its closed scalar name list.");
                }

                using var document = JsonDocument.Parse(text);

                if (document.RootElement.ValueKind is not JsonValueKind.Array)
                {
                    throw Invalid("A host-read inventory marker requires an array of names.");
                }

                expected = document
                    .RootElement
                    .EnumerateArray()
                    .Select(item => item.GetString()
                        ?? throw Invalid("A host-read inventory name cannot be null."))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();

                if (expected.Length == 0
                    || expected.Any(string.IsNullOrWhiteSpace)
                    || expected
                        .Distinct(StringComparer.Ordinal)
                        .Count()
                    != expected.Length
                    || !expected.SequenceEqual(expected.Order(StringComparer.Ordinal)))
                {
                    throw Invalid("A selected host-read inventory requires unique canonical nonempty names.");
                }

                consumed.Add(name);
            }

            var definition = matches[0];
            string[] actual = [];

            if (definition[16].ValueKind is not JsonValueKind.Null)
            {
                var coverage = definition[16];
                RequireArray(coverage, 3);
                actual = coverage[1]
                    .EnumerateArray()
                    .Select(proof =>
                    {
                        RequireArray(proof, 6);

                        return proof[0]
                                .GetString()
                            ?? throw Invalid("A host-read proof name cannot be null.");
                    })
                    .Order(StringComparer.Ordinal)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }

            if (!expected.SequenceEqual(actual))
            {
                throw Invalid("The generated host-read coverage differs from its actual access inventory.");
            }
        }

        if (consumed.Count != markers.Length)
        {
            throw Invalid("The host-read inventory has foreign ordinals or omitted selected coverage.");
        }
    }

    private static TResult ReadManifest<TResult>(
        string manifest,
        Func<JsonElement, TResult> read
    )
    {
        try
        {
            using var document = JsonDocument.Parse(
                manifest,
                new JsonDocumentOptions { MaxDepth = 1024 });

            var root = document.RootElement;
            RequireArray(root, 2);
            var version = root[0]
                .GetInt32();

            if (version != GraphManifest.Version)
            {
                throw Invalid("The graph manifest version is unknown.");
            }

            if (root[1].ValueKind is not JsonValueKind.Array)
            {
                throw Invalid("The graph manifest definitions require an array.");
            }

            // WHY: Keep JsonElement.ArrayEnumerator unboxed while validating the closed manifest records.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var definition in root[1]
                .EnumerateArray())
            {
                if (definition.ValueKind is not JsonValueKind.Array
                    || definition.GetArrayLength() is not (18 or 19))
                {
                    throw Invalid("The graph definition has an invalid field count for its closed record.");
                }
            }

            return read(root[1]);
        }
        catch (Exception exception) when (exception is JsonException
            or FormatException
            or OverflowException
            or KeyNotFoundException
            or IndexOutOfRangeException
            or ArgumentException
            or InvalidOperationException and not GraphMappingException)
        {
            throw Invalid("The graph manifest does not satisfy its closed primitive grammar: " + exception.Message);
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
        var known = new Dictionary<string, Type>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<Type>();
        var hostAssemblies = model
            .GetEntityTypes()
            .Where(entity => entity.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                ?.Value is not true)
            .Where(entity => entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is null)
            .Select(entity => entity.ClrType.Assembly)
            .Append(accessType.Assembly)
            .ToHashSet();

        foreach (var type in new[]
            {
                typeof(object),
                typeof(string),
                typeof(bool),
                typeof(char),
                typeof(byte),
                typeof(sbyte),
                typeof(short),
                typeof(ushort),
                typeof(int),
                typeof(uint),
                typeof(long),
                typeof(ulong),
                typeof(decimal),
                typeof(double),
                typeof(float),
                typeof(Guid),
                typeof(DateTime),
                typeof(DateTimeOffset),
                typeof(TimeSpan),
                typeof(DateTimeKind),
                typeof(DayOfWeek),
                typeof(Type),
                typeof(EF),
                typeof(Enumerable),
                typeof(Queryable),
                typeof(Math),
                typeof(MathF),
                typeof(Convert),
                typeof(Nullable<>),
                typeof(List<>),
                typeof(IEnumerable<>),
                typeof(ICollection<>),
                typeof(IReadOnlyList<>),
                typeof(IReadOnlyCollection<>),
                typeof(IQueryable<>),
                typeof(IOrderedQueryable<>),
                typeof(IOrderedEnumerable<>),
                typeof(Expression<>),
                typeof(Func<>),
                typeof(Func<,>),
                typeof(Func<,,>),
                typeof(Func<,,,>),
                typeof(Func<,,,,>),
                typeof(Func<,,,,,>),
                typeof(GraphValue<>),
                typeof(GraphKeyShape<,>),
                typeof(SimpleEdgeKey<>),
                typeof(ValueTuple<>),
                typeof(ValueTuple<,>),
                typeof(ValueTuple<,,>),
                typeof(ValueTuple<,,,>),
                typeof(ValueTuple<,,,,>),
                typeof(ValueTuple<,,,,,>),
                typeof(ValueTuple<,,,,,,>),
                typeof(ValueTuple<,,,,,,,>),
            })
        {
            Add(type);
        }

        Add(typeof(StringComparer));
        Add(typeof(StringComparison));

        foreach (var type in new[]
            {
                typeof(GraphRecurrence),
                typeof(GraphRecurrenceBounds),
                typeof(GraphCalendarPattern),
                typeof(GraphCalendarWindow),
                typeof(GraphClockResolution),
                typeof(GraphTimeWindow),
                typeof(GraphDurationSectionKind),
                typeof(GraphEdgeAvailabilityRule),
                typeof(GraphKind),
                typeof(EdgeKind),
                typeof(GraphTimePrecision),
                typeof(GraphTimePrecisionLoss),
            })
        {
            Add(type, true);
        }

        Add(accessType);

        foreach (var annotation in model.GetAnnotations())
        {
            if (annotation.Name.StartsWith(GraphNodeIndexModelAnnotations.TypePrefix, StringComparison.Ordinal)
                && annotation.Value is Type indexKeyType)
            {
                // WHY: The generated actual Type inventory authorizes these keys before profile reading.
                Add(indexKeyType);
            }
        }

        foreach (var entity in model.GetEntityTypes())
        {
            Add(entity.ClrType);

            foreach (var property in entity.GetProperties())
            {
                Add(property.ClrType);

                if (property.GetValueConverter() is { } converter)
                {
                    Add(converter.ProviderClrType);
                }
            }
        }

        return known;

        void Add(
            Type type,
            bool expandCore = false
        )
        {
            while (true)
            {
                if (type.IsGenericParameter
                    || type.IsByRef
                    || type.IsPointer
                    || !visited.Add(type))
                {
                    return;
                }

                Register(type);

                if (type.IsArray)
                {
                    type = type.GetElementType()!;
                    expandCore = false;
                    continue;
                }

                if (type.IsGenericType)
                {
                    var generic = type.GetGenericTypeDefinition();
                    Register(generic);

                    foreach (var argument in type.GetGenericArguments())
                    {
                        Add(argument);
                    }
                }

                if (type.IsGenericTypeDefinition
                    || type.IsPrimitive
                    || type.IsEnum
                    || type == typeof(string)
                    || type == typeof(object)
                    || (!expandCore && !hostAssemblies.Contains(type.Assembly)))
                {
                    return;
                }

                if (type.BaseType is { } parent)
                {
                    Add(parent);
                }

                foreach (var property in type.GetProperties(
                    BindingFlags.Public
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly))
                {
                    Add(
                        property.PropertyType,
                        expandCore && property.PropertyType.Assembly == typeof(GraphRecurrence).Assembly);
                }

                foreach (var field in type.GetFields(
                    BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly))
                {
                    Add(field.FieldType, expandCore && field.FieldType.Assembly == typeof(GraphRecurrence).Assembly);
                }

                if (expandCore || type == accessType)
                {
                    foreach (var nested in type.GetNestedTypes(BindingFlags.Public))
                    {
                        Add(nested, expandCore);
                    }
                }

                break;
            }
        }

        void Register(
            Type type
        )
        {
            var token = TypeToken(type);

            if (ambiguous.Contains(token))
            {
                return;
            }

            if (known.TryGetValue(token, out var existing)
                && existing != type)
            {
                known.Remove(token);
                ambiguous.Add(token);
            }
            else
            {
                known[token] = type;
            }
        }
    }

    private static string Encode(
        string value
    ) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string Decode(
        string value
    ) => Encoding.UTF8.GetString(Convert.FromBase64String(value));

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);

    private static void RequireArray(
        JsonElement element,
        int count
    )
    {
        if (element.ValueKind is not JsonValueKind.Array
            || element.GetArrayLength() != count)
        {
            throw Invalid("A graph manifest record has an invalid field count.");
        }
    }
}
