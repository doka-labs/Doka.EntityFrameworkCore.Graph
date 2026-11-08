using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconstructs the closed declarative profile against a caller-known access and actual EF model.</summary>
internal static class GraphCompiledModelBindings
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

            foreach (var definition in root[1]
                .EnumerateArray())
            {
                RequireArray(definition, 18);
            }

            return read(root[1]);
        }
        catch (Exception exception) when (exception is JsonException
            or FormatException
            or OverflowException
            or KeyNotFoundException
            or IndexOutOfRangeException
            or ArgumentException
            or (InvalidOperationException and not GraphMappingException))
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

    /// <summary>Builds expression metadata without arbitrary CLR activation or host callback invocation.</summary>
    private sealed class ProfileReader
    {
        private readonly Type _accessType;
        private readonly Dictionary<string, Type> _knownTypes;
        private readonly IModel _model;
        private readonly Dictionary<int, ParameterExpression> _parameters = [];
        private ValueComparer? _fixedComparer;
        private GraphConstantValue? _fixedInstance;
        private string? _identity;
        private Dictionary<GraphKeyComponentDescriptor, IProperty>? _literalAnchorBindings;
        private GraphProviderModelFacts? _native;
        private Dictionary<string, PrivateAnchorDeclaration>? _privateDeclarations;

        internal ProfileReader(
            IModel model,
            Type accessType
        )
        {
            _model = model;
            _accessType = accessType;
            _knownTypes = CreateKnownTypes(model, accessType);
        }

        internal GraphModelDescriptor Definition(
            JsonElement value
        )
        {
            var graphKeyType = Resolve(value[5]);
            var nodeKeyType = Resolve(value[6]);
            var edgeKeyType = Resolve(value[7]);
            var expected = GraphModelValidator.AccessKeys(_accessType);

            if (expected != (graphKeyType, nodeKeyType, edgeKeyType))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "The generated graph key types differ from the caller-known access types.");
            }

            _identity = Text(value[1]);
            var privateInstance = Proof(value[9]);
            CapturePrivateDeclarations(value, privateInstance);
            _native = Native(value[10]);
            _fixedInstance = Constant(value[8]);
            var sources = value[12]
                .EnumerateArray()
                .Select(Source)
                .ToArray();

            var identities = sources
                .Select(source => source.Path)
                .ToHashSet(StringComparer.Ordinal);

            if (identities.Count != sources.Length
                || sources.Any(source => source.OwnerPath is { } owner
                    && !identities.Contains(owner)))
            {
                throw Invalid("The graph source ownership layout is incomplete or duplicated.");
            }

            GraphTimePolicy? timePolicy = null;
            LambdaExpression? timeConverter = null;

            if (!IsNull(value[11]))
            {
                RequireArray(value[11], 4);

                if (value[11][3]
                    .GetBoolean())
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.CompiledProfileUnsupported,
                        "An opaque time converter requires ordinary model bindings.");
                }

                timeConverter = Lambda(value[11][2]);
                var converter = timeConverter is null
                    ? null
                    : (Func<DateTime, DateTime>)timeConverter.Compile();

                timePolicy = new GraphTimePolicy(
                    EnumValue<GraphTimePrecision>(value[11][0]),
                    EnumValue<GraphTimePrecisionLoss>(value[11][1]),
                    converter);
            }

            var coverage = Coverage(value[16], out var coverageShape, out var coverageChecks);
            GraphStorageShape? creationShape = null;
            IReadOnlyList<GraphStorageCheckFacts>? creationChecks = null;
            var privateStorage = privateInstance is not null || sources.Any(source => source.PrivateProofs is not null);
            var adjacency = Adjacency(value[15], sources);

            if (!IsNull(value[17]))
            {
                (creationShape, creationChecks) = Storage(value[17]);
            }

            if (sources.Any(source => source.CreationProperties.Any(property =>
                    property.RequiresCapturedNativeStorage))
                && creationShape is null)
            {
                throw Invalid("Native creation facts require their complete captured storage document.");
            }

            if (privateStorage && creationShape is null)
            {
                throw Invalid(
                    "Private proof storage requires its captured native document and CHECK facts; "
                    + "regenerate the complete compiled model.");
            }

            if (new GraphWorksetDescriptor(_identity!, _model).LiteralCarriers.Any()
                && creationShape is null)
            {
                throw Invalid("Literal scalar carriers require their complete captured storage document.");
            }

            var installedPrefix = GraphWorksetDescriptor.Name(_identity!);

            if (_model
                    .GetEntityTypes()
                    .Any(entity => entity.Name == GraphWorksetDescriptor.ObservedOwnerName(installedPrefix)
                        || entity.Name.StartsWith(installedPrefix + ":Observed:", StringComparison.Ordinal))
                && creationShape is null)
            {
                throw Invalid("Installed observed storage requires its complete captured native document.");
            }

            if (coverageShape is not null
                && creationShape is not null
                && coverageShape != creationShape)
            {
                throw Invalid("Creation and host-read coverage cannot describe different native storage.");
            }

            var descriptor = new GraphModelDescriptor(
                _accessType,
                Text(value[1]),
                new GraphRules(
                    EnumValue<GraphKind>(value[2]),
                    value[4]
                        .GetBoolean(),
                    value[3]
                        .GetBoolean()),
                graphKeyType,
                nodeKeyType,
                edgeKeyType,
                _fixedInstance?.Value,
                sources,
                privateInstance,
                _native,
                timePolicy,
                timeConverter,
                false,
                value[13]
                    .EnumerateArray()
                    .Select(EnumValue<GraphSchemaIntegrityObligation>)
                    .ToArray(),
                adjacency,
                coverage,
                creationShape ?? coverageShape,
                creationChecks
                ?? coverageChecks
                ?? (privateStorage
                    ? adjacency?.Checks
                    : null));

            if (creationShape is not null
                && descriptor.StorageShape != creationShape)
            {
                throw Invalid("Creation and adjacency cannot describe different native storage.");
            }

            var selectedProperties = GraphModelFactSelection.SelectedProperties(descriptor);

            // WHY: Use indexed traversal of the property list to validate the selected property footprint before
            // publishing the loaded descriptor.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < selectedProperties.Count; propertyIndex++)
            {
                var property = selectedProperties[propertyIndex];

                GraphModelValidator.ValidateSelectedMapping(property, ((IProperty)property).GetTypeMapping());
            }

            ValidateLoaded(descriptor);
            ValidateLiteralAnchors(descriptor);
            ValidateNativeProperties(descriptor);
            descriptor.Workset.Validate(descriptor.Sources);
            descriptor.Workset.ValidateAddresses(descriptor);
            descriptor.Workset.ValidateInstalledObserved(descriptor);
            GraphManifestCodeGenerator.ValidateStorageShape(descriptor);

            return descriptor;
        }

        /// <summary>Retains declared private identities before source keys are reconstructed.</summary>
        private void CapturePrivateDeclarations(
            JsonElement definition,
            GraphPrivateProofDescriptor? instance
        )
        {
            if (instance is not null)
            {
                Add(null, instance);
            }

            foreach (var source in definition[12]
                .EnumerateArray())
            {
                RequireArray(source, 14);

                if (Proof(source[12]) is { } storage)
                {
                    Add(Text(source[0]), storage);
                }
            }

            return;

            void Add(
                string? path,
                GraphPrivateProofDescriptor storage
            )
            {
                var name = GraphConstraintReconciler.ProofEntityName(_identity!, path);

                if (!(_privateDeclarations ??= new Dictionary<string, PrivateAnchorDeclaration>(StringComparer.Ordinal))
                    .TryAdd(
                        name,
                        new PrivateAnchorDeclaration(path, storage)))
                {
                    throw Invalid("A private literal anchor declaration has a duplicate owner.");
                }
            }
        }

        /// <summary>Checks early native anchors against their exact original key after full binding.</summary>
        private void ValidateLiteralAnchors(
            GraphModelDescriptor descriptor
        )
        {
            if (_literalAnchorBindings is not { } pending)
            {
                return;
            }

            // WHY: Use indexed traversal of the source list to validate literal anchors in the frozen source and
            // component order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
            {
                var source = descriptor.Sources[sourceIndex];

                var keys = new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                    .Concat(source.Roles.Select(role => role.KeyBinding))
                    .OfType<GraphKeyDescriptor>();

                foreach (var key in keys)
                {
                    // WHY: Use indexed traversal of the component list to validate literal anchors in the frozen source
                    // and component order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var componentIndex = 0; componentIndex < key.Components.Count; componentIndex++)
                    {
                        var component = key.Components[componentIndex];

                        if (!pending.Remove(component, out var anchor))
                        {
                            continue;
                        }

                        var carrier = anchor.DeclaringType.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                            ?.Value is true;

                        var expected = carrier
                            ? GraphWorksetDescriptor.LiteralAnchor(descriptor, key, component)
                            : GraphPrivateProofSchema.LiteralAnchor(descriptor, key, component);

                        if (!ReferenceEquals(expected, anchor))
                        {
                            throw Invalid(
                                carrier
                                    ? "A literal scalar carrier differs from its exact declared key coordinate."
                                    : "A private literal anchor differs from its exact declared address origin.");
                        }
                    }
                }
            }

            if (pending.Count != 0)
            {
                throw Invalid("A private literal anchor has no original declared canonical component.");
            }
        }

        /// <summary>Restores only the closed coverage grammar against caller-known model identities.</summary>
        private ReadOnlyCollection<GraphHostReadProofDescriptor> Coverage(
            JsonElement value,
            out GraphStorageShape? shape,
            out IReadOnlyList<GraphStorageCheckFacts>? checks
        )
        {
            shape = null;
            checks = null;

            if (IsNull(value))
            {
                return [];
            }

            RequireArray(value, 3);

            if (value[0]
                    .GetInt32()
                != 1)
            {
                throw Invalid("The host-read coverage record version is unknown.");
            }

            var proofs = value[1]
                .EnumerateArray()
                .Select(proof =>
                {
                    RequireArray(proof, 6);
                    var dependencies = proof[5]
                        .EnumerateArray()
                        .Select(dependency =>
                        {
                            RequireArray(dependency, 4);
                            var entity = _model.FindEntityType(Text(dependency[0]))
                                ?? throw Invalid("A declared host-read dependency root is missing.");

                            return new GraphHostReadDependencyDescriptor(
                                entity,
                                Key(dependency[1], fixedDomain: _fixedInstance is not null)
                                ?? throw Invalid("A host-read domain key is missing."),
                                dependency[2]
                                    .EnumerateArray()
                                    .Select(Property)
                                    .ToArray(),
                                dependency[3]
                                    .EnumerateArray()
                                    .Select(Property)
                                    .ToArray());
                        })
                        .ToArray();

                    return new GraphHostReadProofDescriptor(
                        Text(proof[0]),
                        Resolve(proof[1]),
                        NullableText(proof[2]),
                        proof[3]
                            .GetBoolean(),
                        proof[4]
                            .EnumerateArray()
                            .Select(Text)
                            .ToArray(),
                        dependencies);
                })
                .ToArray();

            if (proofs.Length == 0)
            {
                throw Invalid("A present host-read coverage record cannot be empty.");
            }

            (shape, checks) = Storage(value[2]);

            return Array.AsReadOnly(proofs);
        }

        /// <summary>Validates native storage shared by creation, coverage and declared private proofs.</summary>
        private (GraphStorageShape Shape, IReadOnlyList<GraphStorageCheckFacts> Checks) Storage(
            JsonElement value
        )
        {
            RequireArray(value, 4);
            var format = value[0]
                .GetInt32();

            var document = Text(value[1]);
            var digest = Text(value[2]);

            if (format != GraphManifest.StorageFormat
                || digest
                != Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(document))))
            {
                throw Invalid("The native storage format or complete document digest is invalid.");
            }

            using var parsed = JsonDocument.Parse(
                document,
                new JsonDocumentOptions { MaxDepth = 1024 });

            RequireArray(parsed.RootElement, 18);

            if (parsed
                    .RootElement[0]
                    .GetInt32()
                != format
                || parsed
                    .RootElement[1]
                    .GetString()
                != _identity)
            {
                throw Invalid("The native storage document belongs to another format or definition.");
            }

            return (new GraphStorageShape(format, document, digest),
                ReadStorageChecks(value[3], parsed.RootElement));
        }

        /// <summary>Matches each retained CHECK owner and SQL list to its complete captured table document.</summary>
        private static ReadOnlyCollection<GraphStorageCheckFacts> ReadStorageChecks(
            JsonElement value,
            JsonElement shape
        )
        {
            var captured = value
                .EnumerateArray()
                .Select(check =>
                {
                    RequireArray(check, 2);

                    return new GraphStorageCheckFacts(
                        Text(check[0]),
                        check[1]
                            .EnumerateArray()
                            .Select(Text)
                            .ToArray());
                })
                .ToArray();

            var owners = new Dictionary<string, GraphStorageCheckFacts>(captured.Length, StringComparer.Ordinal);

            // WHY: Reject the first duplicate CHECK owner while building the actual owner map in document order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var check in captured)
            {
                if (!owners.TryAdd(check.EntityName, check))
                {
                    throw Invalid("Captured native CHECK owners cannot be duplicated.");
                }
            }

            // WHY: Runtime EF cannot supply CHECK SQL. Each retained copy must agree with
            // its own complete document, even when another valid storage slot is selected.
            foreach (var table in shape[13]
                .EnumerateArray())
            {
                RequireArray(table, 9);
                var name = Text(table[0]);

                if (!owners.Remove(name, out var checks)
                    || !checks.Sql.SequenceEqual(
                        table[6]
                            .EnumerateArray()
                            .Select(Text),
                        StringComparer.Ordinal))
                {
                    throw Invalid("Captured native CHECK facts differ from their complete storage table document.");
                }
            }

            return owners.Count != 0
                ? throw Invalid("Captured native CHECK facts contain a foreign storage table owner.")
                : Array.AsReadOnly(captured);
        }

        private static void ValidateNativeProperties(
            GraphModelDescriptor descriptor
        )
        {
            var model = descriptor.Sources[0].Metadata.Model;

            var nativeProperties = descriptor.NativeFacts?.Properties ?? [];

            // WHY: Use indexed traversal of the fact list to validate captured native property facts in their stored
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var factIndex = 0; factIndex < nativeProperties.Count; factIndex++)
            {
                var fact = nativeProperties[factIndex];

                var property = model
                        .FindEntityType(fact.EntityName)
                        ?.FindProperty(fact.PropertyName)
                    ?? throw Invalid("A captured native property is absent from the actual model.");

                var mapping = property.GetRelationalTypeMapping();
                var table = fact.TableName is { } name
                    ? StoreObjectIdentifier.Table(name, fact.Schema)
                    : throw Invalid("A captured native property requires its actual physical table.");

                var precision = property.GetPrecision() ?? mapping.Precision;

                if (property.GetColumnName(table) != fact.ColumnName
                    || !StringComparer.OrdinalIgnoreCase.Equals(
                        property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                            ?.Value as string
                        ?? mapping.StoreType,
                        fact.ColumnType)
                    || (mapping.Converter?.ProviderClrType ?? mapping.ClrType) != fact.ProviderClrType
                    || property.IsColumnNullable(table) != fact.IsNullable
                    || (property.GetMaxLength() ?? mapping.Size) != fact.MaxLength
                    || (precision is not null && precision != fact.Precision)
                    || (property.GetScale() ?? mapping.Scale) != fact.Scale
                    || (property.IsUnicode() ?? mapping.IsUnicode) != fact.Unicode)
                {
                    throw Invalid("Captured native facts differ from the actual runtime property representation.");
                }
            }
        }

        private static void ValidateLoaded(
            GraphModelDescriptor descriptor
        )
        {
            if (!descriptor.IsMultigraph
                && descriptor.EdgeKeyType != typeof(SimpleEdgeKey<>).MakeGenericType(descriptor.NodeKeyType))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "A simple generated graph has a different canonical edge identity.");
            }

            // WHY: Keep ordered index access to revalidate loaded sources in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
            {
                var source = descriptor.Sources[sourceIndex];

                var auxiliary = GraphSourceScope.IsAuxiliary(source.Kind);

                if (auxiliary)
                {
                    // WHY: Auxiliary scope can originate on an actual parent. Generated models
                    // validate that same complete owner chain instead of demanding a child column.
                    _ = GraphSourceScope.Resolve(descriptor, source);
                    _ = GraphSourceScope.OwnerRole(source);
                }

                if (descriptor.FixedInstanceKey is null
                    && (source.GraphKey is not null || !auxiliary))
                {
                    ValidateKey(source.GraphKey, descriptor.GraphKeyType);
                }

                if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                {
                    ValidateKey(source.Key, descriptor.NodeKeyType);
                }
                else if (source.Kind is GraphSourceKind.Edge)
                {
                    ValidateKey(source.SourceKey, descriptor.NodeKeyType);
                    ValidateKey(source.TargetKey, descriptor.NodeKeyType);

                    if (descriptor.IsMultigraph)
                    {
                        ValidateKey(source.Key, descriptor.EdgeKeyType);
                    }
                }

                continue;

                void ValidateKey(
                    GraphKeyDescriptor? key,
                    Type expected
                )
                {
                    var native = key?.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                        ? key.DependentForeignKey
                        : key?.Properties;

                    if (key is null
                        || native is null
                        || key.Read?.ReturnType != expected
                        || GraphModelValidator.InspectCanonicalKey(
                                key.CanonicalType,
                                expected,
                                key.Components.Count,
                                native,
                                static property => property.IsNullable)
                            is not GraphModelValidator.CanonicalKeyIssue.None)
                    {
                        throw new GraphMappingException(
                            GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                            "The generated model omits a complete nonnullable canonical graph role.");
                    }

                    if (key.NavigationName is not null)
                    {
                        var navigation = source.Metadata.FindNavigation(key.NavigationName)
                            ?? throw Invalid("A generated endpoint navigation is missing.");

                        bool SameProperties(
                            IReadOnlyList<GraphPropertyDescriptor> captured,
                            IReadOnlyList<IProperty> actual
                        ) => captured.Count == actual.Count
                            && captured
                                .Select(property => property.Metadata)
                                .SequenceEqual(actual);

                        if (key.DependentForeignKey.Count != key.PrincipalKey.Count
                            || key.CanonicalPrincipalKey.Count == 0
                            || !SameProperties(key.DependentForeignKey, navigation.ForeignKey.Properties)
                            || !SameProperties(key.PrincipalKey, navigation.ForeignKey.PrincipalKey.Properties)
                            || !descriptor.Sources.Any(candidate => candidate.Path == key.PrincipalSourcePath
                                && candidate.Metadata == navigation.TargetEntityType))
                        {
                            throw Invalid("The generated endpoint storage and canonical binding tuples differ.");
                        }
                    }
                }
            }
        }

        private GraphSourceDescriptor Source(
            JsonElement value
        )
        {
            RequireArray(value, 14);
            var entity = _model.FindEntityType(Text(value[1])) ?? throw Invalid("A generated graph source is missing.");
            var creation = value[13]
                .EnumerateArray()
                .Select(Creation)
                .ToArray();

            var properties = entity
                .GetProperties()
                .ToHashSet();

            if (creation.Length != properties.Count
                || !properties.SetEquals(creation.Select(item => item.Property.Metadata)))
            {
                throw Invalid("Native creation requires every destination exactly once.");
            }

            return new GraphSourceDescriptor(
                Text(value[0]),
                entity,
                EnumValue<GraphSourceKind>(value[2]),
                value[3]
                    .GetBoolean(),
                NullableText(value[4]),
                Key(value[5]),
                Key(value[6]),
                Key(value[7]),
                Key(value[8]),
                OptionalProperty(value[9]),
                value[10]
                    .EnumerateArray()
                    .Select(order =>
                        new GraphOrderDescriptor(
                            Property(order[0]),
                            order[1]
                                .GetBoolean()))
                    .ToArray(),
                value[11]
                    .EnumerateArray()
                    .Select(Role)
                    .ToArray(),
                Proof(value[12]),
                creation);
        }

        /// <summary>Rejects incomplete creation tuples before native insertion can consume their permissions.</summary>
        private GraphCreationPropertyDescriptor Creation(
            JsonElement value
        )
        {
            RequireArray(value, 3);
            var property = Property(value[0], false);
            RequireArray(value[2], 4);
            var facts = new GraphNativeCreationFacts(
                value[2][0]
                    .GetBoolean(),
                value[2][1]
                    .GetBoolean(),
                value[2][2]
                    .GetBoolean(),
                EnumValue<PropertySaveBehavior>(value[2][3]));

            return new GraphCreationPropertyDescriptor(property, EnumValue<GraphCreationValueSource>(value[1]), facts);
        }

        private GraphRoleDescriptor Role(
            JsonElement value
        )
        {
            RequireArray(value, 10);
            var flags = value[7]
                .GetInt32();

            if ((flags & ~127) != 0)
            {
                throw Invalid("The graph role contains unknown form flags.");
            }

            return new GraphRoleDescriptor(
                EnumValue<GraphRoleKind>(value[0]),
                value[1]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                NullableText(value[2]),
                Lambda(value[3]),
                NullableText(value[4]),
                IsNull(value[5])
                    ? null
                    : Resolve(value[5]),
                Constant(value[6]),
                (GraphRoleFlags)flags,
                NullableText(value[8]),
                Key(value[9]));
        }

        private GraphKeyDescriptor? Key(
            JsonElement value,
            bool fixedDomain = false
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 3);

            if (value[0]
                    .GetInt32()
                != GraphManifest.CanonicalKeyFormat)
            {
                throw Invalid("The canonical component tuple version is unknown.");
            }

            var components = value[2]
                .EnumerateArray()
                .Select(component => Component(component, fixedDomain))
                .ToArray();

            value = value[1];

            RequireArray(value, 13);
            var read = Lambda(value[2]);

            if (fixedDomain)
            {
                if (_fixedInstance is not { } fixedKey
                    || read?.Body is not ConstantExpression constant
                    || constant.Type != fixedKey.ValueType
                    || !FixedInstanceComparer()
                        .Equals(constant.Value, fixedKey.Value))
                {
                    throw Invalid(
                        "A serialized fixed domain projection differs from its existing mapped instance key.");
                }

                // WHY: Equal decoded structural values are distinct objects. After actual EF key
                // comparison, borrow the existing fixed constant for both the read and component;
                // the ordinary key descriptor then validates one authority without a new CLR comparer.
                read = Expression.Lambda(Expression.Constant(fixedKey.Value, fixedKey.ValueType), read.Parameters);
            }

            return new GraphKeyDescriptor(
                Resolve(value[0]),
                value[1]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                read,
                Lambda(value[3]),
                Lambda(value[4]),
                NullableText(value[5]),
                NullableText(value[6]),
                EnumValue<GraphEndpointBindingKind>(value[7]),
                value[8]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                value[9]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                value[10]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                NullableText(value[11]),
                value[12]
                    .EnumerateArray()
                    .Select(path =>
                        (IReadOnlyList<string>)Array.AsReadOnly(
                            path
                                .EnumerateArray()
                                .Select(Text)
                                .ToArray()))
                    .ToArray(),
                components);
        }

        private GraphKeyComponentDescriptor Component(
            JsonElement value,
            bool fixedDomain
        )
        {
            RequireArray(value, 8);
            var kind = Text(value[3]);
            var property = OptionalProperty(value[4]);
            var literal = Constant(value[5]);
            var type = Resolve(value[2]);

            // WHY: Fixed dependency domains borrow the existing mapped fixed constant. The
            // ordinary literal grammar stays closed to primitives and does not admit arbitrary objects.
            var existingFixed = fixedDomain
                && _fixedInstance is { } fixedKey
                && literal is not null
                && type == fixedKey.ValueType
                && literal.ValueType == type
                && FixedInstanceComparer()
                    .Equals(literal.Value, fixedKey.Value)
                && value[1]
                    .GetArrayLength()
                == 0;

            if (kind is not ("p" or "v")
                || kind == "p" != property is not null
                || kind == "v" != literal is not null
                || (literal is not null
                    && !existingFixed
                    && !GraphKeyExpressionShape.IsLiteral(Expression.Constant(literal.Value, type))))
            {
                throw Invalid("A canonical component tag, scalar or mapped alternative is invalid.");
            }

            var native = NativeValue(value[6], out var privateAnchor);

            if (existingFixed)
            {
                literal = _fixedInstance;
            }

            if ((kind == "p" && native is not null)
                || (kind == "v"
                    && _native is not null
                    && (native?.Mapping is not { } mapping
                        || (mapping.Converter?.ModelClrType ?? mapping.ClrType) != type
                        || !StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreType, native.ColumnType))))
            {
                throw Invalid("A canonical component differs from its qualified native scalar alternative.");
            }

            var component = new GraphKeyComponentDescriptor(
                value[0]
                    .GetInt32(),
                value[1]
                    .EnumerateArray()
                    .Select(Text)
                    .ToArray(),
                type,
                property,
                literal,
                native,
                Comparison(value[7], property));

            if (privateAnchor is not null)
            {
                if (existingFixed)
                {
                    var name = GraphConstraintReconciler.ProofEntityName(_identity!, null);

                    if (_privateDeclarations is not { } declarations
                        || !declarations.TryGetValue(name, out var declaration)
                        || !ReferenceEquals(
                            privateAnchor,
                            GraphPrivateProofSchema.NativeAnchor(
                                _model,
                                _identity!,
                                null,
                                declaration.Storage,
                                "GraphAddress0")))
                    {
                        throw Invalid("A fixed private literal anchor differs from its existing instance address.");
                    }
                }
                else
                {
                    (_literalAnchorBindings ??=
                            new Dictionary<GraphKeyComponentDescriptor, IProperty>(ReferenceEqualityComparer.Instance))
                        .Add(component, privateAnchor);
                }
            }

            return component;
        }

        /// <summary>
        /// Resolves the exact existing fixed instance address, never an arbitrary CLR comparison fallback.
        /// </summary>
        private ValueComparer FixedInstanceComparer()
        {
            if (_fixedComparer is { } existing)
            {
                return existing;
            }

            if (_fixedInstance is null
                || _identity is null)
            {
                throw Invalid("The fixed domain lacks its actual mapped instance key authority.");
            }

            _fixedComparer = GraphModelDescriptor.FixedInstanceComparer(
                _model,
                _identity,
                _fixedInstance.ValueType,
                _native?.FixedInstanceKey);

            return _fixedComparer;
        }

        private GraphKeyComparisonDescriptor? Comparison(
            JsonElement value,
            GraphPropertyDescriptor? property
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 5);

            if (property is null)
            {
                throw Invalid("An explicit graph-key comparison requires its actual mapped property.");
            }

            return new GraphKeyComparisonDescriptor(
                EnumValue<GraphKeyComparisonChannel>(value[0]),
                Property(value[1]),
                Resolve(value[2]),
                Lambda(value[3]) ?? throw Invalid("An explicit comparison omits its equality expression."),
                Lambda(value[4]) ?? throw Invalid("An explicit comparison omits its hash expression."));
        }

        private GraphAdjacencyDescriptor? Adjacency(
            JsonElement value,
            IReadOnlyList<GraphSourceDescriptor> sources
        )
        {
            if (IsNull(value))
            {
                if (_identity is not null
                    && _model
                        .GetEntityTypes()
                        .Any(entity =>
                            Enum
                                .GetValues<GraphAdjacencyTableRole>()
                                .Any(role => entity.Name
                                    == GraphAdjacencyModelConvention.EntityName(_identity, role))))
                {
                    throw Invalid("A generated profile omitted its tagged adjacency family.");
                }

                return null;
            }

            RequireArray(value, 8);
            var declaration = new GraphAdjacencyDeclaration(
                Text(value[0]),
                NullableText(value[1]),
                value[2]
                    .GetBoolean(),
                value[3]
                    .GetBoolean())
            {
                OnlineRebuild = value[7]
                    .GetBoolean(),
            };

            RequireArray(value[4], 6);

            var shapeFormat = value[4][2]
                .GetInt32();

            if (value[4][0]
                    .GetInt32()
                != 1
                || shapeFormat != GraphManifest.StorageFormat)
            {
                throw Invalid("The adjacency table or storage shape format is unknown.");
            }

            var tables = value[4][1]
                .EnumerateArray()
                .Select(table =>
                {
                    RequireArray(table, 4);
                    var role = EnumValue<GraphAdjacencyTableRole>(table[0]);
                    var name = Text(table[1]);

                    if (_identity is null
                        || name != GraphAdjacencyModelConvention.EntityName(_identity, role)
                        || Text(table[2]) != declaration.TablePrefix + role
                        || NullableText(table[3]) != declaration.Schema)
                    {
                        throw Invalid("An adjacency role does not belong to its declared complete table family.");
                    }

                    return new GraphAdjacencyTableDescriptor(role, name, Text(table[2]), NullableText(table[3]));
                })
                .ToArray();

            if (tables
                    .Select(table => table.Role)
                    .Distinct()
                    .Count()
                != tables.Length)
            {
                throw Invalid("Adjacency table roles cannot be duplicated.");
            }

            var shapeText = Text(value[4][3]);
            var digest = Text(value[4][4]);

            var actualDigest = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(shapeText)));

            if (digest != actualDigest)
            {
                throw Invalid("The adjacency storage digest does not match its complete UTF8 document.");
            }

            using var shapeDocument = JsonDocument.Parse(
                shapeText,
                new JsonDocumentOptions { MaxDepth = 1024 });

            RequireArray(shapeDocument.RootElement, 18);

            foreach (var table in shapeDocument
                .RootElement[13]
                .EnumerateArray())
            {
                RequireArray(table, 9);
            }

            if (shapeDocument
                    .RootElement[0]
                    .GetInt32()
                != shapeFormat
                || shapeDocument
                    .RootElement[1]
                    .GetString()
                != _identity)
            {
                throw Invalid("The complete storage document belongs to another format or definition.");
            }

            var originals = value[5]
                .EnumerateArray()
                .Select(original =>
                {
                    RequireArray(original, 9);
                    var paths = original[1]
                        .EnumerateArray()
                        .Select(Text)
                        .ToArray();

                    if (paths.Length == 0
                        || paths
                            .Distinct(StringComparer.Ordinal)
                            .Count()
                        != paths.Length
                        || paths.Any(path => !sources.Any(source => source.Path == path
                            && source.Kind is GraphSourceKind.Edge)))
                    {
                        throw Invalid("An original decoder must identify actual declared original sources.");
                    }

                    return new GraphAdjacencyOriginalDescriptor(
                        original[0]
                            .GetInt32(),
                        paths,
                        StoreObjectIdentifier.Table(Text(original[2]), NullableText(original[3])),
                        Properties(original[4]),
                        Properties(original[5]),
                        Properties(original[6]),
                        Properties(original[7]),
                        Properties(original[8]));
                })
                .ToArray();

            if (!originals
                .Select(original => original.Slot)
                .SequenceEqual(Enumerable.Range(1, originals.Length)))
            {
                throw Invalid("Original decoder slots must be complete and deterministically ordered.");
            }

            var endpoints = value[6]
                .EnumerateArray()
                .Select(endpoint =>
                {
                    RequireArray(endpoint, 11);
                    var source = sources.SingleOrDefault(source => source.Path == Text(endpoint[1])
                            && source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                        ?? throw Invalid("An endpoint witness must select an actual node population.");

                    if (source.Metadata.Name != Text(endpoint[2]))
                    {
                        throw Invalid(
                            "An endpoint witness cannot promote a host payload projection into participation.");
                    }

                    var canonical = Key(endpoint[5]) ?? throw Invalid("An endpoint canonical tuple is missing.");
                    var selectedKind = Constant(endpoint[9]);

                    if (source.Key is not { } sourceKey
                        || canonical.CanonicalType != sourceKey.CanonicalType
                        || canonical.Components.Count != sourceKey.Components.Count
                        || canonical
                            .Components
                            .Where((component, index) =>
                                component.Literal != sourceKey.Components[index].Literal
                                || component.Property?.Metadata != sourceKey.Components[index].Property?.Metadata
                                || !component.Path.SequenceEqual(sourceKey.Components[index].Path))
                            .Any()
                        || selectedKind
                        != sourceKey.Components.FirstOrDefault(component => component.Path is ["Kind"])
                            ?.Literal)
                    {
                        throw Invalid("An endpoint decoder differs from its declared canonical node population.");
                    }

                    return new GraphAdjacencyEndpointWitnessDescriptor(
                        endpoint[0]
                            .GetInt32(),
                        source.Path,
                        Text(endpoint[2]),
                        StoreObjectIdentifier.Table(Text(endpoint[3]), NullableText(endpoint[4])),
                        canonical,
                        Properties(endpoint[6]),
                        Properties(endpoint[7]),
                        Properties(endpoint[8]),
                        selectedKind,
                        EnumValue<GraphAdjacencyEndpointSide>(endpoint[10]));
                })
                .ToArray();

            var checks = ReadStorageChecks(value[4][5], shapeDocument.RootElement);

            return new GraphAdjacencyDescriptor(
                declaration,
                tables,
                originals,
                endpoints,
                new GraphStorageShape(shapeFormat, shapeText, digest),
                checks).Rebind(_model);

            IReadOnlyList<GraphPropertyDescriptor> Properties(
                JsonElement array
            ) => Array.AsReadOnly(
                array
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray());
        }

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
                                .ToArray()),
                        Descending = IsNull(index[8])
                            ? null
                            : Array.AsReadOnly(
                                index[8]
                                    .EnumerateArray()
                                    .Select(item => item.GetBoolean())
                                    .ToArray()),
                        PrefixLengths = IsNull(index[9])
                            ? null
                            : Array.AsReadOnly(
                                index[9]
                                    .EnumerateArray()
                                    .Select(item => item.GetInt32())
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

        private LambdaExpression? Lambda(
            JsonElement value
        ) => IsNull(value)
            ? null
            : Expr(value) as LambdaExpression ?? throw Invalid("A role binding is not a lambda.");

        private Expression Expr(
            JsonElement value
        )
        {
            var kind = Text(value[0]);

            switch (kind)
            {
                case "lambda":
                    var parameters = value[1]
                        .EnumerateArray()
                        .Select(parameter =>
                        {
                            var id = parameter[0]
                                .GetInt32();

                            var type = Resolve(parameter[1]);

                            if (_parameters.TryGetValue(id, out var existing))
                            {
                                if (existing.Type != type)
                                {
                                    throw Invalid("An expression parameter changes its declared type.");
                                }

                                return existing;
                            }

                            var created = Expression.Parameter(type, NullableText(parameter[2]));
                            _parameters.Add(id, created);

                            return created;
                        })
                        .ToArray();

                    return Expression.Lambda(Expr(value[2]), parameters);
                case "parameter":
                    return _parameters[value[1]
                        .GetInt32()];
                case "constant":
                    var constant = Constant(value[1]) ?? throw Invalid("An expression constant is missing.");
                    var underlying = Nullable.GetUnderlyingType(constant.ValueType);

                    return underlying is not null && constant.Value is not null
                        ? Expression.Convert(Expression.Constant(constant.Value, underlying), constant.ValueType)
                        : Expression.Constant(constant.Value, constant.ValueType);
                case "member":
                    return Expression.MakeMemberAccess(
                        IsNull(value[4])
                            ? null
                            : Expr(value[4]),
                        Member(
                            Resolve(value[1]),
                            Text(value[2]),
                            value[3]
                                .GetBoolean()));
                case "new":
                    var constructedType = Resolve(value[1]);
                    var arguments = value[3]
                        .EnumerateArray()
                        .Select(Expr)
                        .ToArray();

                    if (IsNull(value[2]))
                    {
                        return Expression.New(constructedType);
                    }

                    var constructor = constructedType.GetConstructor(
                            BindingFlags.Instance
                            | BindingFlags.Public
                            | BindingFlags.NonPublic,
                            null,
                            value[2]
                                .EnumerateArray()
                                .Select(Resolve)
                                .ToArray(),
                            null)
                        ?? throw Invalid("A declared expression constructor is missing.");

                    return IsNull(value[4])
                        ? Expression.New(constructor, arguments)
                        : Expression.New(
                            constructor,
                            arguments,
                            value[4]
                                .EnumerateArray()
                                .Select(name =>
                                    (MemberInfo?)constructedType.GetProperty(
                                        Text(name),
                                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                    ?? constructedType.GetField(
                                        Text(name),
                                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                    ?? throw Invalid("A declared constructed member is missing.")));
                case "init":

                    return Expression.MemberInit(
                        (NewExpression)Expr(value[1]),
                        value[2]
                            .EnumerateArray()
                            .Select(binding => Expression.Bind(
                                Member(
                                    Resolve(binding[0]),
                                    Text(binding[1]),
                                    binding[2]
                                        .GetBoolean()),
                                Expr(binding[3]))));
                case "call":

                    return Expression.Call(
                        IsNull(value[2])
                            ? null
                            : Expr(value[2]),
                        Method(value[1])!,
                        value[3]
                            .EnumerateArray()
                            .Select(Expr));
                case "unary":
                    return Expression.MakeUnary(
                        EnumValue<ExpressionType>(value[2]),
                        Expr(value[3]),
                        Resolve(value[1]),
                        Method(value[4]));
                case "binary":
                    return Expression.MakeBinary(
                        EnumValue<ExpressionType>(value[1]),
                        Expr(value[2]),
                        Expr(value[3]),
                        value[4]
                            .GetBoolean(),
                        Method(value[5]),
                        Lambda(value[6]));
                case "conditional":
                    return Expression.Condition(Expr(value[1]), Expr(value[2]), Expr(value[3]));
                case "default":
                    return Expression.Default(Resolve(value[1]));
                case "array":
                    var element = Resolve(value[2]);
                    var expressions = value[3]
                        .EnumerateArray()
                        .Select(Expr);

                    return EnumValue<ExpressionType>(value[1]) switch
                    {
                        ExpressionType.NewArrayInit => Expression.NewArrayInit(element, expressions),
                        ExpressionType.NewArrayBounds => Expression.NewArrayBounds(element, expressions),

                        // WHY: This serialized array tag admits only these two forms from the wider framework enum.
                        _ => throw Invalid("A declared array has an unknown construction form."),
                    };
                case "invoke":
                    return Expression.Invoke(
                        Expr(value[1]),
                        value[2]
                            .EnumerateArray()
                            .Select(Expr));
                case "type-test":

                    return EnumValue<ExpressionType>(value[1]) switch
                    {
                        ExpressionType.TypeIs => Expression.TypeIs(Expr(value[2]), Resolve(value[3])),
                        ExpressionType.TypeEqual => Expression.TypeEqual(Expr(value[2]), Resolve(value[3])),

                        // WHY: Other ExpressionType values are not type tests; reject them before reading operands.
                        _ => throw Invalid("A declared type test has an unknown form."),
                    };
                default:
                    throw Invalid("An expression uses an unknown closed-profile node.");
            }
        }

        private MethodInfo? Method(
            JsonElement value
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 5);
            var type = Resolve(value[0]);
            var name = Text(value[1]);
            var isStatic = value[2]
                .GetBoolean();

            var generic = value[3]
                .EnumerateArray()
                .Select(Resolve)
                .ToArray();

            var parameters = value[4]
                .EnumerateArray()
                .Select(Resolve)
                .ToArray();

            foreach (var candidate in type.GetMethods(
                BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.Static
                | BindingFlags.Instance))
            {
                if (candidate.Name != name
                    || candidate.IsStatic != isStatic
                    || candidate.GetGenericArguments()
                        .Length
                    != generic.Length)
                {
                    continue;
                }

                var method = generic.Length == 0
                    ? candidate
                    : candidate.MakeGenericMethod(generic);

                if (method
                    .GetParameters()
                    .Select(parameter => parameter.ParameterType)
                    .SequenceEqual(parameters))
                {
                    return method;
                }
            }

            throw Invalid("A declared expression method is missing from its known type.");
        }

        private static MemberInfo Member(
            Type type,
            string name,
            bool field
        ) => field
            ? type.GetField(
                name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw Invalid("A declared expression field is missing.")
            : type.GetProperty(
                name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw Invalid("A declared expression property is missing.");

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

        private static string Text(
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
