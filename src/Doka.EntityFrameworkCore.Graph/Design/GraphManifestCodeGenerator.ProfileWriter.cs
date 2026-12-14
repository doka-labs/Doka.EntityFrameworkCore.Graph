namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphManifestCodeGenerator
{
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

            // WHY: Only the image journal adds a field. Earlier manifests keep their exact layout,
            // including the nonempty inventory required when the optional index record is present.
            if (_descriptor.PreferImageJournal)
            {
                return
                [
                    .. complete, _descriptor.NodeIndexes.Count == 0
                        ? null
                        : NodeIndexes(),
                    true,
                ];
            }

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
        ) =>
        [
            facts.HasServerDefault, facts.IsComputed, facts.IsServerIdentity, facts.RejectsSuppliedIdentity,
            (int)facts.BeforeSaveBehavior,
        ];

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
