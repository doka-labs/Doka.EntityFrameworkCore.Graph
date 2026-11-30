namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Emits the primitive annotation consumed by the native snapshot and runtime-model generators.</summary>
internal static partial class GraphManifestCodeGenerator
{
    // WHY: The private serializer configuration is shared across immutable manifest encodings;
    // serialization freezes its options and reuses the associated metadata cache.
    private static readonly JsonSerializerOptions s_serializerOptions = new() { MaxDepth = 1024 };

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static string Generate(
        IReadOnlyList<GraphModelDescriptor> descriptors
    )
    {
        var ambiguousAccesses = descriptors
            .GroupBy(
                descriptor =>
                    GraphCompiledModelBindings.TypeToken(descriptor.AccessType),
                StringComparer.Ordinal)
            .Where(group => group
                    .Select(descriptor => descriptor.AccessType)
                    .Distinct()
                    .Count()
                > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        return JsonSerializer.Serialize(
            new object?[]
            {
                GraphManifest.Version,
                descriptors
                    .OrderBy(
                        descriptor => GraphCompiledModelBindings.TypeToken(descriptor.AccessType),
                        StringComparer.Ordinal)
                    .Select(descriptor => new ProfileWriter(
                            descriptor,
                            ambiguousAccesses.Contains(GraphCompiledModelBindings.TypeToken(descriptor.AccessType)))
                        .Definition())
                    .ToArray(),
            },
            s_serializerOptions);
    }

    /// <summary>Selects creation transport from actual insertion facts independently of read proofs.</summary>
    internal static bool HasNativeCreation(
        GraphModelDescriptor descriptor
    ) => descriptor.Sources.Any(source =>
        source.CreationProperties.Any(property => property.RequiresCapturedNativeStorage));

    /// <summary>Selects retained expected storage for every explicitly declared private proof owner.</summary>
    internal static bool HasPrivateProofs(
        GraphModelDescriptor descriptor
    ) => descriptor.PrivateInstanceProofs is not null
        || descriptor.Sources.Any(source => source.PrivateProofs is not null);

    /// <summary>Retains the actual native parameter codecs introduced by query-only literal carriers.</summary>
    internal static bool HasLiteralCarriers(
        GraphModelDescriptor descriptor
    ) => descriptor.Workset.LiteralCarriers.Any();

    /// <summary>Retains actual migration-managed observed storage even without any private read proof.</summary>
    internal static bool HasInstalledObserved(
        GraphModelDescriptor descriptor
    ) => descriptor.Workset.InstalledObservedEntities.Any();

    /// <summary>Retains the complete explicitly installed operation-result inventory.</summary>
    internal static bool HasInstalledResults(
        GraphModelDescriptor descriptor
    ) => descriptor.Workset.InstalledResultEntities.Any();

    internal static GraphStorageShape StorageShape(
        GraphModelDescriptor descriptor
    )
    {
        var document = JsonSerializer.Serialize(
            new ProfileWriter(descriptor, false).Shape(),
            s_serializerOptions);

        return new GraphStorageShape(
            GraphManifest.StorageFormat,
            document,
            Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(document))));
    }

    /// <summary>Reconciles the entire captured storage description before a generated binding is published.</summary>
    internal static void ValidateStorageShape(
        GraphModelDescriptor descriptor
    )
    {
        if (descriptor.StorageShape is not { } shape)
        {
            return;
        }

        using var document = JsonDocument.Parse(
            shape.Document,
            new JsonDocumentOptions { MaxDepth = 1024 });

        var expected = JsonSerializer.Serialize(
            new ProfileWriter(descriptor, false).Shape(),
            s_serializerOptions);

        if (shape.Format != GraphManifest.StorageFormat
            || expected != shape.Document)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The complete storage document differs from the actual reconstructed graph and native layout.");
        }
    }

    private static IEntityType[] StorageEntities(
        GraphModelDescriptor descriptor
    )
    {
        var model = descriptor.Sources[0].Metadata.Model;

        return descriptor
            .Sources
            .Select(source => source.Metadata)
            .Concat(
                StorageProperties(descriptor)
                    .Select(property => model.FindEntityType(property.DeclaringType.Name)!))
            .Distinct()
            .OrderBy(entity => entity.GetSchema(), StringComparer.Ordinal)
            .ThenBy(entity => entity.GetTableName(), StringComparer.Ordinal)
            .ThenBy(entity => entity.Name, StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static IReadOnlyProperty[] StorageProperties(
        GraphModelDescriptor descriptor
    ) => GraphModelFactSelection
        .SelectedProperties(descriptor)
        .Concat(descriptor.Workset.LiteralCarriers.SelectMany(entity => entity.GetProperties()))
        .Distinct()

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    internal static IReadOnlyList<GraphStorageCheckFacts> StorageChecks(
        GraphModelDescriptor descriptor
    )
    {
        var privateEntities = descriptor
            .Sources
            .Where(source => source.PrivateProofs is not null)
            .Select(source => GraphConstraintReconciler.ProofEntityName(descriptor.Identity, source.Path))
            .ToHashSet(StringComparer.Ordinal);

        if (descriptor.PrivateInstanceProofs is not null)
        {
            privateEntities.Add(GraphConstraintReconciler.ProofEntityName(descriptor.Identity, null));
        }

        privateEntities.UnionWith(descriptor.Workset.InstalledObservedEntities.Select(entity => entity.Name));
        privateEntities.UnionWith(descriptor.Workset.InstalledResultStorageEntities.Select(entity => entity.Name));
        privateEntities.UnionWith(descriptor.Workset.NodeStorageEntities.Select(entity => entity.Name));
        privateEntities.UnionWith(
            descriptor
                .NodeIndexes
                .SelectMany(index => index.StorageEntities(descriptor.Sources[0].Metadata.Model))
                .Select(entity => entity.Name));

        // WHY: A declared private table is qualified as a complete installed object, including
        // accepted Host CHECKs. Ordinary Host source checks remain outside Graph's schema authority.
        return Array.AsReadOnly(
            StorageEntities(descriptor)
                .Select(entity => new GraphStorageCheckFacts(
                    entity.Name,
                    entity
                        .GetCheckConstraints()
                        .Where(check => privateEntities.Contains(entity.Name)
                            || check.ModelName.StartsWith("DGAC_", StringComparison.Ordinal)
                            || check.ModelName.StartsWith("DGCK_", StringComparison.Ordinal)
                            || check.ModelName.StartsWith("DGCL_", StringComparison.Ordinal))
                        .Select(check => check.Sql)
                        .Order(StringComparer.Ordinal)
                        .ToArray()))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Writes only a closed primitive grammar; unsupported ordinary bindings remain explicit.</summary>
    private sealed partial class ProfileWriter
    {
        private readonly GraphModelDescriptor _descriptor;
        private readonly Dictionary<string, Type> _knownTypes;
        private readonly Dictionary<ParameterExpression, int> _parameters = [];
        private int _expressionDepth;
        private string? _failure;
        private bool _shape;
        private HashSet<IReadOnlyProperty>? _shapeProperties;

        internal ProfileWriter(
            GraphModelDescriptor descriptor,
            bool ambiguousAccess
        )
        {
            _descriptor = descriptor;
            _knownTypes = GraphCompiledModelBindings.CreateKnownTypes(
                descriptor.Sources[0].Metadata.Model,
                descriptor.AccessType);

            foreach (var index in descriptor.NodeIndexes)
            {
                if (index.SortKeyType is not { } keyType)
                {
                    continue;
                }

                var token = GraphCompiledModelBindings.TypeToken(keyType);

                if (_knownTypes.TryGetValue(token, out var existing)
                    && existing != keyType)
                {
                    Fail("An index sort-key type token is ambiguous in the actual configured model.");
                    continue;
                }

                // WHY: The actual configured key type is emitted separately as a generated Type annotation.
                _knownTypes[token] = keyType;
            }

            if (ambiguousAccess)
            {
                Fail("The actual model contains ambiguous access type names from multiple CLR identities.");
            }
        }

        internal object?[] Definition()
        {
            _descriptor.Workset.Validate(_descriptor.Sources);

            // WHY: Capture precedes EF's source mapping publication. Finalized Rebind checks
            // installed domains before either design or runtime descriptors are published.
            var fixedKey = _descriptor.FixedInstanceKey is { } key
                ? Constant(
                    new GraphConstantValue(_descriptor.GraphKeyType, key.UntypedValue),
                    FixedAddressProperty(),
                    _descriptor.NativeFacts?.FixedInstanceKey?.Converter)
                : null;

            var native = Native(_descriptor.NativeFacts);
            var sources = _descriptor
                .Sources
                .Select(Source)
                .ToArray();

            object?[]? time = null;

            if (_descriptor.TimePolicy is { } policy)
            {
                time =
                [
                    (int)policy.Precision, (int)policy.PrecisionLoss, Expr(_descriptor.TimeConverter),
                    _descriptor.HasOpaqueTimeConverter,
                ];
            }

            if (_descriptor.HasOpaqueTimeConverter)
            {
                Fail("A Func time converter requires ordinary bindings; the compiled profile cannot reconstruct it.");
            }

            var adjacency = Adjacency(_descriptor.Adjacency);
            object?[] result =
            [
                Type(_descriptor.AccessType), _descriptor.Identity, (int)_descriptor.Kind,
                _descriptor.IsMultigraph,
                _descriptor.AllowSelfEdges, Type(_descriptor.GraphKeyType), Type(_descriptor.NodeKeyType),
                Type(_descriptor.EdgeKeyType), fixedKey, Proof(_descriptor.PrivateInstanceProofs), native, time,
                sources, _descriptor
                    .IntegrityObligations
                    .Select(obligation => (int)obligation)
                    .ToArray(),
                _failure,
            ];

            var complete = result
                .Concat(new object?[] { adjacency, Coverage(), Storage() })
                .ToArray();

            // WHY: Unconfigured definitions retain their existing closed grammar and allocate no index record.
            return _descriptor.NodeIndexes.Count == 0
                ? complete
                : complete
                    .Append(NodeIndexes())

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
        }

        /// <summary>Carries the complete captured storage and CHECK inventory for every selected layout.</summary>
        private object?[]? Storage() => _descriptor.StorageShape is not { } shape
            ? null
            :
            [
                shape.Format, shape.Document, shape.DigestHex, _descriptor
                    .StorageChecks
                    .Select(check =>
                        new object?[] { check.EntityName, check.Sql.ToArray() })
                    .ToArray(),
            ];

        private object?[]? Coverage(
            bool includeShape = true
        ) => _descriptor.HostReadProofs.Count == 0
            ? null
            :
            [
                1, _descriptor
                    .HostReadProofs
                    .Select(proof => new object?[]
                    {
                        proof.Name,
                        Type(proof.DomainKeyType),
                        proof.OwnerPath,
                        proof.PrivateOwner,
                        proof.SourcePaths.ToArray(),
                        proof
                            .Dependencies
                            .Select(dependency => new object?[]
                            {
                                dependency.Metadata.Name,
                                Key(dependency.DomainKey, fixedDomain: _descriptor.FixedInstanceKey is not null),
                                dependency
                                    .PhysicalLocator
                                    .Select(Property)
                                    .ToArray(),
                                dependency
                                    .WriteProperties
                                    .Select(Property)
                                    .ToArray(),
                            })
                            .ToArray(),
                    })
                    .ToArray(),
                includeShape
                    ? new object?[]
                    {
                        _descriptor.StorageShape?.Format,
                        _descriptor.StorageShape?.Document,
                        _descriptor.StorageShape?.DigestHex,
                        _descriptor
                            .StorageChecks
                            .Select(check =>
                                new object?[] { check.EntityName, check.Sql.ToArray() })
                            .ToArray(),
                    }
                    : null,
            ];

        private object?[] Source(
            GraphSourceDescriptor source
        ) =>
        [
            source.Path, source.Metadata.Name, (int)source.Kind, source.GraphOwned, source.OwnerPath,
            Key(source.GraphKey), Key(source.Key), Key(source.SourceKey), Key(source.TargetKey),
            Property(source.EdgeKind),
            source
                .Order
                .Select(order => new object?[] { Property(order.Property), order.Descending })
                .ToArray(),
            source
                .Roles
                .Select(role => new object?[]
                {
                    (int)role.Kind,
                    role
                        .Properties
                        .Select(Property)
                        .ToArray(),
                    role.Name,
                    Expr(role.Expression),
                    role.RelatedSource,
                    role.ValueType is null
                        ? null
                        : Type(role.ValueType),
                    Constant(role.Constant),
                    (int)role.Flags,
                    role.NavigationName,
                    Key(role.KeyBinding),
                })
                .ToArray(),
            Proof(source.PrivateProofs),
            source
                .CreationProperties
                .Where(item => !_shape
                    || !item.Property.IsNullable
                    || item.ValueSource is not GraphCreationValueSource.HostDefault
                    || item.Property.ValueGenerated is not ValueGenerated.Never
                    || item.RequiresCapturedNativeStorage
                    || _shapeProperties!.Contains(item.Property.Metadata))
                .Select(item => new object?[]
                {
                    Property(item.Property), (int)item.ValueSource, Creation(item.NativeCreation),
                })
                .ToArray(),
        ];

        private static object?[] Creation(
            GraphNativeCreationFacts facts
        ) => [facts.HasServerDefault, facts.IsComputed, facts.IsServerIdentity, (int)facts.BeforeSaveBehavior];

        private object?[]? Key(
            GraphKeyDescriptor? key,
            bool fixedDomain = false
        )
        {
            if (key is null)
            {
                return null;
            }

            object?[] mapped =
            [
                Type(key.CanonicalType), key
                    .Properties
                    .Select(Property)
                    .ToArray(),
                Expr(key.Read), Expr(key.Split), Expr(key.Compose), key.NavigationName, key.PrincipalEntityName,
                (int)key.BindingKind, key
                    .DependentForeignKey
                    .Select(Property)
                    .ToArray(),
                key
                    .PrincipalKey
                    .Select(Property)
                    .ToArray(),
                key
                    .CanonicalPrincipalKey
                    .Select(Property)
                    .ToArray(),
                key.PrincipalSourcePath, key
                    .CanonicalPaths
                    .Select(path => path.ToArray())
                    .ToArray(),
            ];

            // WHY: Storage records omit runtime-only comparison expressions from persisted identity.
            return
            [
                _shape
                    ? GraphManifest.StorageKeyFormat
                    : GraphManifest.CanonicalKeyFormat,
                mapped,
                key
                    .Components
                    .Select(component => Component(key, component, fixedDomain))
                    .ToArray(),
            ];
        }

        private object?[] Component(
            GraphKeyDescriptor key,
            GraphKeyComponentDescriptor component,
            bool fixedDomain
        )
        {
            // WHY: A fixed graph has no G workset coordinate. Its existing private instance
            // address remains the native mapping authority even when the scalar needs no converter.
            var anchor = fixedDomain
                ? FixedAddressProperty()
                : LiteralAnchor(key, component);

            object?[] result =
            [
                component.Index, component.Path.ToArray(), Type(component.ClrType),
                component.Property is null
                    ? "v"
                    : "p",
                Property(component.Property), Constant(component.Literal),
                NativeValue(component.NativeValue, anchor),
            ];

            // WHY: Pure-reference comparison is a compiled-binding fact, not persisted decoder
            // identity. The storage grammar retains only native identity and codec facts.
            return _shape
                ? result
                : result
                    .Append(
                        component.Comparison is { } comparison
                            ? new object?[]
                            {
                                (int)comparison.Channel,
                                Property(comparison.Declaration),
                                Type(comparison.ProviderType),
                                Expr(comparison.EqualsExpression),
                                Expr(comparison.HashExpression),
                            }
                            : null)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
        }

        private IProperty? LiteralAnchor(
            GraphKeyDescriptor key,
            GraphKeyComponentDescriptor component
        ) => component.Literal is null
            ? null
            : GraphWorksetDescriptor.LiteralAnchor(_descriptor, key, component)
            ?? _descriptor
                .Workset
                .Entities
                .Where(entity => !entity.Name.StartsWith(
                    _descriptor.Workset.Prefix + ":Literal:",
                    StringComparison.Ordinal))
                .SelectMany(entity => entity.GetProperties())
                .Concat(
                    _descriptor.Adjacency?.Tables.SelectMany(table => _descriptor
                        .Sources[0]
                        .Metadata
                        .Model
                        .FindEntityType(table.EntityName)!.GetProperties())
                    ?? [])
                .FirstOrDefault(property => component.NativeValue is { } native
                    && GraphWorksetDescriptor.MatchesLiteral(
                        property,
                        component.ClrType,
                        native,
                        property.FindTypeMapping()))

            // WHY: A named-edge literal may have no G/K workset carrier. Its exact declared
            // private coordinate is supplied by the same schema projection used for storage.
            ?? GraphPrivateProofSchema.LiteralAnchor(_descriptor, key, component);

        private object?[]? Adjacency(
            GraphAdjacencyDescriptor? adjacency,
            bool includeShape = true
        ) => adjacency is null
            ? null
            :
            [
                adjacency.Declaration.TablePrefix, adjacency.Declaration.Schema, adjacency.Declaration.CompactNodes,
                adjacency.Declaration.CompactOriginals,
                new object?[]
                {
                    1,
                    adjacency
                        .Tables
                        .Select(table =>
                            new object?[] { (int)table.Role, table.EntityName, table.TableName, table.Schema })
                        .ToArray(),
                    includeShape
                        ? _descriptor.StorageShape?.Format
                        : null,
                    includeShape
                        ? _descriptor.StorageShape?.Document
                        : null,
                    includeShape
                        ? _descriptor.StorageShape?.DigestHex
                        : null,
                    includeShape
                        ? adjacency
                            .Checks
                            .Select(check => new object?[] { check.EntityName, check.Sql.ToArray() })
                            .ToArray()
                        : null,
                },
                adjacency
                    .Originals
                    .Select(original => new object?[]
                    {
                        original.Slot,
                        original.SourcePaths.ToArray(),
                        original.PrincipalTable.Name,
                        original.PrincipalTable.Schema,
                        original
                            .ScopeTuple
                            .Select(Property)
                            .ToArray(),
                        original
                            .LogicalTuple
                            .Select(Property)
                            .ToArray(),
                        original
                            .PhysicalTuple
                            .Select(Property)
                            .ToArray(),
                        original
                            .ScopedPrincipalTuple
                            .Select(Property)
                            .ToArray(),
                        original
                            .WitnessTuple
                            .Select(Property)
                            .ToArray(),
                    })
                    .ToArray(),
                adjacency
                    .Endpoints
                    .Select(endpoint => new object?[]
                    {
                        endpoint.Slot,
                        endpoint.NodeSourcePath,
                        endpoint.PrincipalEntityName,
                        endpoint.PrincipalTable.Name,
                        endpoint.PrincipalTable.Schema,
                        Key(endpoint.CanonicalKey),
                        endpoint
                            .PrincipalTuple
                            .Select(Property)
                            .ToArray(),
                        endpoint
                            .WitnessTuple
                            .Select(Property)
                            .ToArray(),
                        endpoint
                            .CanonicalEqualityTuple
                            .Select(Property)
                            .ToArray(),
                        Constant(endpoint.SelectedKind),
                        (int)endpoint.Side,
                    })
                    .ToArray(),
                adjacency.Declaration.OnlineRebuild,
            ];

        internal object?[] Shape()
        {
            _shape = true;
            var selected = StorageProperties(_descriptor)
                .ToHashSet();

            _shapeProperties = selected;
            var tables = StorageEntities(_descriptor);
            var observedEntities = _descriptor
                .Workset
                .InstalledObservedEntities
                .Concat(_descriptor.Workset.InstalledResultEntities)
                .Select(entity => entity.Name)
                .ToHashSet(StringComparer.Ordinal);

            var checks = tables[0].Model is RuntimeModel
                ? _descriptor.StorageChecks
                : StorageChecks(_descriptor);

            object?[] result =
            [
                GraphManifest.StorageFormat,
                _descriptor.Identity, (int)_descriptor.Kind, _descriptor.IsMultigraph,
                _descriptor.AllowSelfEdges, Type(_descriptor.GraphKeyType), Type(_descriptor.NodeKeyType),
                Type(_descriptor.EdgeKeyType), _descriptor
                    .Sources
                    .Select(Source)
                    .ToArray(),
                Adjacency(_descriptor.Adjacency, false),
                _descriptor.FixedInstanceKey is { } fixedKey
                    ? Constant(new GraphConstantValue(_descriptor.GraphKeyType, fixedKey.UntypedValue))
                    : null,
                Expr(_descriptor.TimeConverter), _descriptor.HasOpaqueTimeConverter,
                tables
                    .Select(entity => new object?[]
                    {
                        entity.Name,
                        entity.GetSchema(),
                        entity.GetTableName(),
                        entity
                            .GetProperties()
                            .Where(selected.Contains)
                            .OrderBy(property => property.Name, StringComparer.Ordinal)
                            .Select(property =>
                            {
                                var innerNative = _descriptor.NativeFacts?.Properties.FirstOrDefault(fact =>
                                    fact.EntityName == property.DeclaringType.Name
                                    && fact.PropertyName == property.Name
                                    && fact.TableName == entity.GetTableName()
                                    && fact.Schema == entity.GetSchema());

                                // WHY: HasConversion<TProvider>() can select a codec before EF publishes it
                                // on the property. Generated models then materialize that same selected codec.
                                var converter = innerNative?.SelectedValueConverter
                                    ?? property.FindTypeMapping()
                                        ?.Converter
                                    ?? property.GetValueConverter();

                                return new object?[]
                                    {
                                        property.Name,
                                        Type(property.ClrType),
                                        property.GetColumnName(),
                                        property.IsNullable,
                                        (int)property.ValueGenerated,
                                        innerNative?.ColumnType,
                                        property.GetMaxLength(),
                                        property.GetPrecision(),
                                        property.GetScale(),

                                        // WHY: Runtime collation metadata is removed; native facts retain the resolved
                                        // column.
                                        innerNative?.Collation,
                                        property.IsUnicode(),
                                        property.IsFixedLength(),
                                        Expr(converter?.ConvertToProviderExpression),
                                        Expr(converter?.ConvertFromProviderExpression),
                                    }
                                    .Concat(
                                        new[]
                                        {
                                            observedEntities.Contains(entity.Name)
                                                ? property.FindAnnotation(RelationalAnnotationNames.DefaultValue) is not
                                                    null
                                                : null,
                                            true switch
                                            {
                                                _ when observedEntities.Contains(entity.Name) => true switch
                                                {
                                                    _ when entity.Model is RuntimeModel => innerNative
                                                        ?.ExpectedStagingDefaultSql,
                                                    _ => property
                                                        .FindAnnotation(RelationalAnnotationNames.DefaultValueSql)
                                                        ?.Value,
                                                },
                                                _ => null,
                                            },
                                            observedEntities.Contains(entity.Name)
                                                ? property.FindAnnotation(RelationalAnnotationNames.ComputedColumnSql)
                                                        ?.Value
                                                    is not null
                                                : null,
                                        })
                                    .ToArray();
                            })
                            .ToArray(),
                        entity
                            .GetKeys()
                            .Where(key => key.Properties.Count > 0 && selected.Contains(key.Properties[0]))
                            .OrderBy(
                                key => string.Join("|", key.Properties.Select(property => property.Name)),
                                StringComparer.Ordinal)
                            .Select(key => new object?[]
                            {
                                key.IsPrimaryKey(),
                                key
                                    .Properties
                                    .Select(property => property.Name)
                                    .ToArray(),
                            })
                            .ToArray(),
                        entity
                            .GetForeignKeys()
                            .Where(key => key.Properties.Any(selected.Contains))
                            .OrderBy(
                                key => string.Join("|", key.Properties.Select(property => property.Name)),
                                StringComparer.Ordinal)
                            .Select(key => new object?[]
                            {
                                key
                                    .Properties
                                    .Select(property => property.Name)
                                    .ToArray(),
                                key.PrincipalEntityType.Name,
                                key
                                    .PrincipalKey
                                    .Properties
                                    .Select(property => property.Name)
                                    .ToArray(),
                                (int)key.DeleteBehavior,
                            })
                            .ToArray(),
                        checks
                            .Single(check => check.EntityName == entity.Name)
                            .Sql
                            .ToArray(),
                        entity
                            .GetDeclaredQueryFilters()
                            .OrderBy(filter => filter.Key, StringComparer.Ordinal)
                            .Select(filter => new object?[] { filter.Key, Expr(filter.Expression) })
                            .ToArray(),
                        entity
                            .GetIndexes()
                            .Where(index => index.Properties.Count > 0 && selected.Contains(index.Properties[0]))
                            .OrderBy(
                                index => string.Join("|", index.Properties.Select(property => property.Name)),
                                StringComparer.Ordinal)
                            .Select(index => new object?[]
                            {
                                index
                                    .Properties
                                    .Select(property => property.Name)
                                    .ToArray(),
                                index.IsUnique,
                            })
                            .ToArray(),
                    })
                    .ToArray(),
                _descriptor
                    .NativeFacts
                    ?.Properties
                    .OrderBy(property => property.EntityName, StringComparer.Ordinal)
                    .ThenBy(property => property.PropertyName, StringComparer.Ordinal)
                    .ThenBy(property => property.Schema, StringComparer.Ordinal)
                    .ThenBy(property => property.TableName, StringComparer.Ordinal)
                    .Select(property => new object?[]
                        {
                            property.EntityName,
                            property.PropertyName,
                            property.Schema,
                            property.TableName,
                            property.ColumnName,
                            property.ColumnType,
                            property.ProviderClrType is { } type
                                ? Type(type)
                                : null,
                            property.Collation,
                            CharacterSet(property.CharacterSet),
                            property.MaxLength,
                            property.Precision,
                            property.Scale,
                            property.Unicode,
                            property.IsNullable,
                        }
                        .Append(property.ExpectedStagingDefaultSql)
                        .ToArray())
                    .ToArray(),
                _descriptor
                    .NativeFacts
                    ?.Indexes
                    .OrderBy(index => index.EntityName, StringComparer.Ordinal)
                    .ThenBy(index => string.Join("|", index.Properties), StringComparer.Ordinal)
                    .ThenBy(index => index.IsPrincipalKey)
                    .ThenBy(index => index.IsUnique)
                    .Select(index => new object?[]
                    {
                        index.EntityName,
                        index.Properties.ToArray(),
                        index.IsPrincipalKey,
                        index.IsUnique,
                        index.Descending?.ToArray(),
                        index.PrefixLengths?.ToArray(),
                        index.Filter,
                        index.FullText,
                        index.Spatial,
                        index.WithoutOverlaps,
                        index.SupportsLeftPrefix,
                        index.HasUnsupportedOptions,
                    })
                    .ToArray(),
                _descriptor.NativeFacts is { } native
                    ? new object?[]
                    {
                        native.ProviderName, (int)native.TimePrecision, native.RequiresAccessPathQualification,
                    }
                    : null,
            ];

            return result
                .Append(Coverage(false))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private static object?[]? Property(
            GraphPropertyDescriptor? property
        ) => property is null
            ? null
            : [property.EntityName, property.Name];

        private static object?[]? Proof(
            GraphPrivateProofDescriptor? proof
        ) => proof is null
            ? null
            : [proof.TableName, proof.Schema, proof.Version, proof.Incarnation];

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

        private string Type(
            Type type
        )
        {
            var token = GraphCompiledModelBindings.TypeToken(type);

            if (!_shape
                && !GraphCompiledModelBindings.TryResolveType(token, _knownTypes, out _))
            {
                Fail("Type '" + type + "' is not a model, canonical-key, core, or declared handle type.");
            }

            return token;
        }

        private object?[]? Expr(
            Expression? expression
        )
        {
            if (expression is null)
            {
                return null;
            }

            if (_shape && _expressionDepth == 0)
            {
                _parameters.Clear();
            }

            _expressionDepth++;

            try
            {
                return expression switch
                {
                    LambdaExpression lambda =>
                    [
                        "lambda", lambda
                            .Parameters
                            .Select(Parameter)
                            .ToArray(),
                        Expr(lambda.Body),
                    ],
                    ParameterExpression parameter => ["parameter", ParameterId(parameter)],
                    ConstantExpression constant =>
                    [
                        "constant",
                        Constant(new GraphConstantValue(constant.Type, constant.Value)),
                    ],
                    MemberExpression member =>
                    [
                        "member", Type(member.Member.DeclaringType!), member.Member.Name,
                        member.Member is FieldInfo, Expr(member.Expression),
                    ],
                    NewExpression constructed =>
                    [
                        "new", Type(constructed.Type),
                        constructed
                            .Constructor
                            ?.GetParameters()
                            .Select(parameter => Type(parameter.ParameterType))
                            .ToArray(),
                        constructed
                            .Arguments
                            .Select(Expr)
                            .ToArray(),
                        constructed
                            .Members
                            ?.Select(member => member.Name)
                            .ToArray(),
                    ],
                    MemberInitExpression initialized =>
                    [
                        "init", Expr(initialized.NewExpression),
                        initialized
                            .Bindings
                            .Select(Binding)
                            .ToArray(),
                    ],
                    MethodCallExpression call =>
                    [
                        "call", Method(call.Method), Expr(call.Object),
                        call
                            .Arguments
                            .Select(Expr)
                            .ToArray(),
                    ],
                    UnaryExpression unary =>
                    [
                        "unary", Type(unary.Type), (int)unary.NodeType,
                        Expr(unary.Operand), Method(unary.Method),
                    ],
                    BinaryExpression binary =>
                    [
                        "binary", (int)binary.NodeType, Expr(binary.Left), Expr(binary.Right),
                        binary.IsLiftedToNull, Method(binary.Method), Expr(binary.Conversion),
                    ],
                    ConditionalExpression conditional =>
                    [
                        "conditional", Expr(conditional.Test), Expr(conditional.IfTrue),
                        Expr(conditional.IfFalse),
                    ],
                    DefaultExpression empty => ["default", Type(empty.Type)],
                    NewArrayExpression array =>
                    [
                        "array", (int)array.NodeType, Type(array.Type.GetElementType()!),
                        array
                            .Expressions
                            .Select(Expr)
                            .ToArray(),
                    ],
                    InvocationExpression invocation =>
                    [
                        "invoke", Expr(invocation.Expression),
                        invocation
                            .Arguments
                            .Select(Expr)
                            .ToArray(),
                    ],
                    TypeBinaryExpression test =>
                    [
                        "type-test", (int)test.NodeType,
                        Expr(test.Expression), Type(test.TypeOperand),
                    ],
                    BlockExpression block when _shape =>
                    [
                        "opaque-expression", 1, (int)block.NodeType, Type(block.Type),
                        block
                            .Variables
                            .Select(Parameter)
                            .ToArray(),
                        block
                            .Expressions
                            .Select(Expr)
                            .ToArray(),
                    ],
                    IndexExpression index when _shape =>
                    [
                        "opaque-expression", 1, (int)index.NodeType, Type(index.Type),
                        index.Indexer?.DeclaringType is { } owner
                            ? Type(owner)
                            : null,
                        index.Indexer?.Name,
                        Expr(index.Object), index
                            .Arguments
                            .Select(Expr)
                            .ToArray(),
                    ],
                    ListInitExpression list when _shape =>
                    [
                        "opaque-expression", 1, (int)list.NodeType, Type(list.Type),
                        Expr(list.NewExpression), list
                            .Initializers
                            .Select(item => new object?[]
                            {
                                Method(item.AddMethod),
                                item
                                    .Arguments
                                    .Select(Expr)
                                    .ToArray(),
                            })
                            .ToArray(),
                    ],
                    _ when _shape =>
                    [
                        "opaque-expression", 1, (int)expression.NodeType,
                        Type(expression.Type), Type(expression.GetType()),
                    ],
                    _ => Unsupported(
                        "Expression '"
                        + expression.NodeType
                        + "' is outside the closed compiled profile."),
                };
            }
            finally
            {
                _expressionDepth--;
            }
        }

        private object?[] Parameter(
            ParameterExpression parameter
        ) => [ParameterId(parameter), Type(parameter.Type), parameter.Name];

        private int ParameterId(
            ParameterExpression parameter
        )
        {
            if (!_parameters.TryGetValue(parameter, out var id))
            {
                id = _parameters.Count;
                _parameters.Add(parameter, id);
            }

            return id;
        }

        private object?[] Binding(
            MemberBinding binding
        ) => binding is MemberAssignment assignment
            ?
            [
                Type(binding.Member.DeclaringType!), binding.Member.Name, binding.Member is FieldInfo,
                Expr(assignment.Expression),
            ]
            : Unsupported("Only explicit member assignments are in the closed compiled profile.");

        private object?[]? Method(
            MethodInfo? method
        ) => method is null
            ? null
            :
            [
                method.DeclaringType is { } declaring
                    ? Type(declaring)
                    : null,
                method.Name, method.IsStatic,
                method.IsGenericMethod
                    ? method
                        .GetGenericArguments()
                        .Select(Type)
                        .ToArray()
                    : Array.Empty<string>(),
                method
                    .GetParameters()
                    .Select(parameter => Type(parameter.ParameterType))
                    .ToArray(),
            ];

        private object?[] Unsupported(
            string message
        )
        {
            Fail(message);

            return ["unsupported", message];
        }

        private void Fail(
            string message
        ) => _failure ??= message;
    }
}
