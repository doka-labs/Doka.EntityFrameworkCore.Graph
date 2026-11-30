namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    /// <summary>Builds expression metadata without arbitrary CLR activation or host callback invocation.</summary>
    private sealed partial class ProfileReader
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

            var nodeIndexes = value.GetArrayLength() == 19
                ? NodeIndexes(value[18], sources)
                : [];

            var identities = sources
                .Select(source => source.Path)
                .ToHashSet(StringComparer.Ordinal);

            if (identities.Count != sources.Length
                || sources.Any(source => source.OwnerPath is { } owner
                    && !identities.Contains(owner)))
            {
                throw Invalid("The graph source ownership layout is incomplete or duplicated.");
            }

            var (timePolicy, timeConverter) = TimePolicy(value[11]);

            var coverage = Coverage(value[16], out var coverageShape, out var coverageChecks);
            GraphStorageShape? creationShape = null;
            IReadOnlyList<GraphStorageCheckFacts>? creationChecks = null;
            var privateStorage = privateInstance is not null || sources.Any(source => source.PrivateProofs is not null);
            privateStorage |= nodeIndexes.Any(index => index.Tables is not null || index.RevisionOwner is not null);
            var adjacency = Adjacency(value[15], sources);

            if (!IsNull(value[17]))
            {
                (creationShape, creationChecks) = Storage(value[17]);
            }

            ValidateCreationStorage(sources, privateStorage, creationShape, coverageShape);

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
                _fixedInstance is { Value: { } fixedKey }
                    ? GraphInstanceKey.FromTracked(graphKeyType, fixedKey)
                    : null,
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
                    : null),
                nodeIndexes);

            if (creationShape is not null
                && descriptor.StorageShape != creationShape)
            {
                throw Invalid("Creation and adjacency cannot describe different native storage.");
            }

            ValidateDescriptor(descriptor);

            return descriptor;
        }

        /// <summary>Reads only the explicit temporal conversion contract of the closed profile.</summary>
        private (GraphTimePolicy? Policy, LambdaExpression? Converter) TimePolicy(
            JsonElement value
        )
        {
            if (!IsNull(value))
            {
                RequireArray(value, 4);

                if (value[3]
                    .GetBoolean())
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.CompiledProfileUnsupported,
                        "An opaque time converter requires ordinary model bindings.");
                }

                var timeConverter = Lambda(value[2]);
                var converter = (Func<DateTime, DateTime>?)timeConverter?.Compile();

                return (new GraphTimePolicy(
                    EnumValue<GraphTimePrecision>(value[0]),
                    EnumValue<GraphTimePrecisionLoss>(value[1]),
                    converter), timeConverter);
            }

            return (null, null);
        }

        /// <summary>Requires captured native storage for every profile feature that consumes it.</summary>
        private void ValidateCreationStorage(

            // WHY: Profile features that consume captured native storage require it.
            // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Local
            IReadOnlyList<GraphSourceDescriptor> sources,
            bool privateStorage,

            // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Local
            GraphStorageShape? creationShape,
            GraphStorageShape? coverageShape
        )
        {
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
        }

        /// <summary>Validates the complete reconstructed descriptor before it becomes observable.</summary>
        private void ValidateDescriptor(
            GraphModelDescriptor descriptor
        )
        {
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
                            || descriptor.Sources.All(candidate => !(candidate.Path == key.PrincipalSourcePath
                                && candidate.Metadata == navigation.TargetEntityType)))
                        {
                            throw Invalid("The generated endpoint storage and canonical binding tuples differ.");
                        }
                    }
                }
            }
        }
    }
}
