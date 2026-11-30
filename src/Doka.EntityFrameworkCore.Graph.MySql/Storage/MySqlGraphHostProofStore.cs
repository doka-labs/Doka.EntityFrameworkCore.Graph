namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds actual proof storage and native reads without granting a Host-save or lifetime permit.</summary>
internal static class MySqlGraphHostProofStore
{
    /// <summary>Resolves one actual selected owner and snapshots its canonical domain without native IO.</summary>
    internal static Domain Bind(
        GraphBinding binding,
        GraphHostReadProofDescriptor proof,
        GraphInstanceKey domainKey
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(domainKey);
        binding.ValidateReferenceAddress();

        if (binding.Descriptor.HostReadProofs.All(candidate => !ReferenceEquals(candidate, proof))
            || proof.DomainKeyType != binding.Descriptor.GraphKeyType
            || !proof.DomainKeyType.IsInstanceOfType(domainKey.UntypedValue))
        {
            throw new ArgumentException("A proof binding requires its actual definition, descriptor and typed domain.");
        }

        return new Domain(
            binding,
            proof,
            GraphInstanceKey.FromTracked(
                binding.Descriptor.GraphKeyType,
                CaptureDomain(binding, proof, domainKey.UntypedValue)));
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Uses the sole mapped key constructor for a complete frozen canonical component projection.</summary>
    internal static object ComposeDomain(
        GraphKeyDescriptor shape,
        IReadOnlyList<object?> values
    ) => MySqlGraphProjection.Compose(shape, values);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static Component ResolveOwner(
        Domain request,
        GraphHostReadProofComponentDescriptor? component,
        string privateProperty
    )
    {
        if (component?.HostRole is { } role
            && request.Proof.OwnerSource is { } owner)
        {
            if (role.Properties.Count != 1)
            {
                throw Invariant("A selected Host proof component lost its mapped scalar property.");
            }

            var range = Range.ForKey(request, owner.Metadata, owner.GraphKey);

            return new Component(
                range,
                role.Properties[0].Metadata,
                MySqlGraphSourceQuery.Root(
                    request.Binding.Context,
                    owner,
                    request.DomainKey));
        }

        if (component?.PrivateProofs is null)
        {
            throw Invariant("A selected Host-read proof component has no existing storage owner.");
        }

        var descriptor = request.Binding.Descriptor;
        var metadata = request.Binding.Context.Model.FindEntityType(
                GraphConstraintReconciler.ProofEntityName(descriptor.Identity, component.SourcePath))
            ?? throw Invariant("A selected private proof owner has no actual mapped storage.");

        var primary = metadata.FindPrimaryKey()
            ?? throw Invariant("A private proof owner has no complete mapped address.");

        object?[] coordinates;

        if (descriptor.FixedInstanceKey is not null)
        {
            coordinates = [request.DomainKey.UntypedValue];
        }
        else
        {
            var source = component.SourcePath is { } path
                ? descriptor.Sources.Single(source => source.Path == path)
                : descriptor.Sources.First(source => source.Kind is GraphSourceKind.Instance);

            var graphKey = source.GraphKey
                ?? throw Invariant("A private proof owner lost its complete canonical graph address.");

            coordinates = MySqlGraphProjection.Split(graphKey, request.DomainKey);
        }

        if (primary.Properties.Count != coordinates.Length)
        {
            throw Invariant("An instance proof address differs from its complete canonical coordinate tuple.");
        }

        var values = new Dictionary<IProperty, object?>();

        for (var index = 0; index < coordinates.Length; index++)
        {
            var property = primary.Properties[index];

            if (property.Name != "GraphAddress" + index.ToString(CultureInfo.InvariantCulture))
            {
                throw Invariant("An instance proof lost its actual ordered GraphAddress primary tuple.");
            }

            values.Add(property, Snapshot(property, coordinates[index]));
        }

        var privateRange = new Range(request.Binding, metadata, values);
        var privateRoot = MySqlGraphSourceQuery.Root(request.Binding.Context, metadata);
        privateRoot = MySqlGraphSourceQuery.Addresses(
            privateRoot,
            primary.Properties,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new MySqlGraphCandidate(values.Values.ToArray())]);

        var selected = metadata.FindProperty(privateProperty)
            ?? throw Invariant("A selected private proof component is absent from its actual owner.");

        return new Component(privateRange, selected, privateRoot);
    }

    /// <summary>Anchors complete retained tuples on the actual table using each original mapped parameter.</summary>
    internal static async ValueTask<bool> SameOwnerAsync(
        MySqlGraphMutationScope scope,
        OwnerAddress first,
        OwnerAddress second,
        CancellationToken cancellationToken
    )
    {
        // WHY: Native equality callbacks must not admit effects or lifecycle changes while
        // original owner tuples, native results and the Host cleanup owner are still in use.
        using var nativeObservation = scope.BeginNativeScalarObservation(cancellationToken);

        if (!StringComparer.Ordinal.Equals(first.Database, second.Database)
            || !StringComparer.Ordinal.Equals(first.Store.Name, second.Store.Name)
            || first.Properties.Count != second.Properties.Count)
        {
            return false;
        }

        var owner = ReferenceEquals(second.Metadata.Model, scope.Lease.Context.Model)
            ? second
            : first;

        if (!ReferenceEquals(owner.Metadata.Model, scope.Lease.Context.Model))
        {
            throw new ArgumentException("Native owner comparison requires a current actual model binding.");
        }

        var table = new MySqlGraphMutationTable(owner.Metadata, scope.Lease.Context.GetService<ISqlGenerationHelper>());
        List<MySqlGraphParameter> parameters = [];
        var clauses = new List<string>(first.Properties.Count * 2);
        AppendOwnerTuple(table, owner.Properties, first, parameters, clauses);
        AppendOwnerTuple(table, owner.Properties, second, parameters, clauses);
        var index = await MySqlGraphNativeIndexQualification
            .QualifyIndexForScalarAsync(
                scope,
                table,
                owner.Properties,
                nativeObservation,
                cancellationToken)
            .ConfigureAwait(false);

        return await ReadOwnerMatchAsync(
                scope,
                table,
                index,
                parameters,
                clauses,
                nativeObservation,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads one native complete-owner match and closes its reader before releasing the scalar loan.</summary>
    private static async ValueTask<bool> ReadOwnerMatchAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        string index,
        List<MySqlGraphParameter> parameters,
        List<string> clauses,
        MySqlGraphMutationScope.NativeObservation observation,
        CancellationToken cancellationToken
    )
    {
        var addressSql = table.Address;
        var identifierSql = scope
            .Lease
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(index);

        var predicateSql = string.Join(" AND ", clauses);
        var sql = $$"""
            SELECT 1 FROM {{addressSql}} FORCE INDEX ({{identifierSql}}) WHERE {{predicateSql}}
             FOR UPDATE
            """;

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var matched = false;

        try
        {
            var dispatched = await MySqlGraphCommand
                .ReadProtectionAsync(
                    scope.Lease,
                    scope.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var native = dispatched.NativeReader
                ?? throw Invariant("The complete-owner match has no original native scalar result.");

            matched = await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            if (matched)
            {
                scope.Execution.AcquireTransition();

                if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A complete-owner match returned more than one physical tuple.");
                }
            }

            observation.RequireScalarCurrent(scope, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(scope.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        observation.RequireScalarCurrent(scope, cancellationToken);

        return matched;
    }

    private static void AppendOwnerTuple(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> targetProperties,
        OwnerAddress address,
        List<MySqlGraphParameter> parameters,
        List<string> clauses
    )
    {
        if (targetProperties.Count != address.Properties.Count)
        {
            throw Invariant("A retained physical owner omitted a complete mapped coordinate.");
        }

        var values = address.Values;
        var selected = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < address.Properties.Count; index++)
        {
            var property = address.Properties[index];
            var column = property.GetColumnName(address.Store)
                ?? throw Invariant("A retained physical owner lost a complete mapped column.");

            var target = targetProperties.SingleOrDefault(candidate =>
                    candidate.GetColumnName(table.Store) == column)
                ?? throw Invariant("Retained owners have incompatible complete physical coordinate tuples.");

            // WHY: Repeating one retained column must not substitute for another PK coordinate.
            if (!selected.Add(target))
            {
                throw Invariant("A retained physical owner repeats a mapped coordinate.");
            }

            var name = "identity" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    Snapshot(property, values[index]),
                    property.IsNullable));

            clauses.Add($$"""({{table.Column(target)}} <=> @{{name}})""");
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static object CaptureDomain(
        GraphBinding binding,
        GraphHostReadProofDescriptor proof,
        object value
    )
    {
        var shape = DomainShape(binding, proof);

        if (shape is null)
        {
            return Snapshot(FixedDomainProperty(binding), value)
                ?? throw Invariant("A required fixed Host domain cannot be null.");
        }

        var components = MySqlGraphProjection.Split(shape, value);

        return ComposeDomain(shape, components);
    }

    private static GraphKeyDescriptor? DomainShape(
        GraphBinding binding,
        GraphHostReadProofDescriptor proof
    )
    {
        var shape = proof.OwnerSource?.GraphKey;

        if (shape is null)
        {
            // WHY: Use the first available declared graph key to bind this proof owner's domain shape.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
            {
                if (binding.Descriptor.Sources[index].GraphKey is { } candidate)
                {
                    // WHY: Only the common canonical split/constructor is used here. No
                    // first-branch literal, physical facet or ownership policy is selected.
                    shape = candidate;
                    break;
                }
            }
        }

        return shape;
    }

    private static IProperty FixedDomainProperty(
        GraphBinding binding
    ) => binding
            .Context
            .Model
            .FindEntityType(
                GraphConstraintReconciler.ProofEntityName(binding.Descriptor.Identity, null))
            ?.FindProperty("GraphAddress0")
        ?? throw Invariant("A fixed Host domain has no actual private scalar address mapping.");

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    internal static object? Snapshot(
        IProperty property,
        object? value
    ) => MySqlGraphProjection.Snapshot(property, value);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Owns live metadata bindings; retained ledger stamps use scalar-only addresses.</summary>
    internal sealed class Domain
    {
        private readonly GraphInstanceKey _domainKey;
        private readonly IReadOnlyList<GraphSourceDescriptor>? _featureSources;

        internal Domain(
            GraphBinding binding,
            GraphHostReadProofDescriptor proof,
            GraphInstanceKey domainKey
        )
        {
            Binding = binding;
            Proof = proof;
            _domainKey = domainKey;
            Version = ResolveOwner(this, proof.VersionOwner, "PrivateVersion");
            var incarnation = ResolveOwner(this, proof.IncarnationOwner, "PrivateIncarnation");

            // WHY: One suitable nonreusing Host property may serve both roles. Component
            // identity must preserve that accepted combined token rather than invent stable-I rules.
            Incarnation = ReferenceEquals(Version.Property, incarnation.Property)
                && ReferenceEquals(Version.Range.Table.Metadata, incarnation.Range.Table.Metadata)
                    ? Version
                    : incarnation;

            var ranges = new List<Range>(proof.SourcePaths.Count + proof.Dependencies.Count);
            List<GraphSourceDescriptor>? features = null;

            // WHY: Bind declared source-path ranges in proof order before adding dependency ranges.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < proof.SourcePaths.Count; index++)
            {
                var path = proof.SourcePaths[index];
                var source = binding.Descriptor.Sources.Single(source => source.Path == path);
                ranges.Add(Range.ForSource(this, source));

                if (GraphSourceScope.IsAuxiliary(source.Kind))
                {
                    (features ??= []).Add(source);
                }
            }

            // WHY: Append declared dependency ranges after the source-path ranges in the proof storage layout.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < proof.Dependencies.Count; index++)
            {
                var dependency = proof.Dependencies[index];
                ranges.Add(Range.ForKey(this, dependency.Metadata, dependency.DomainKey));
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Ranges = Array.AsReadOnly(ranges.ToArray());
            _featureSources = features is null
                ? null

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                : Array.AsReadOnly(features.ToArray());
        }

        internal GraphBinding Binding { get; }

        internal GraphHostReadProofDescriptor Proof { get; }

        // WHY: Every reader receives a detached snapshot, so a Host parameter callback cannot alter the retained key.
        internal GraphInstanceKey DomainKey => GraphInstanceKey.FromTracked(
            Binding.Descriptor.GraphKeyType,
            CaptureDomain(Binding, Proof, _domainKey.UntypedValue));

        internal Component Version { get; }
        internal Component Incarnation { get; }
        internal IReadOnlyList<Range> Ranges { get; }

        /// <summary>Checks declared owner literals through the same native canonical-domain equality.</summary>
        internal async ValueTask RequireOwnerDomainAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            await RequireAsync(Version.Range, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!ReferenceEquals(Version, Incarnation))
            {
                await RequireAsync(Incarnation.Range, operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            async ValueTask RequireAsync(
                Range range,
                CancellationToken operationCancellationToken
            )
            {
                if (range.DomainKey is { } key
                    && !await MySqlGraphNativeLiteralEquality
                        .MatchAsync(
                            frame,
                            key,
                            range.DomainOperand ?? throw Invariant("The actual owner domain operand is absent."),
                            operationCancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Invariant("The selected owner does not contain the complete requested native domain.");
                }
            }
        }

        /// <summary>Matches complete captured graph operands through the existing native equality authority.</summary>
        internal async ValueTask<bool> SameGraphAsync(
            MySqlGraphMutationScope frame,
            Domain other,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(Binding, other.Binding))
            {
                return false;
            }

            if (DomainShape(Binding, Proof) is { } shape)
            {
                return await MySqlGraphNativeLiteralEquality
                        .CompareKeysAsync(
                            frame,
                            shape,
                            MySqlGraphProjection.Split(shape, DomainKey),
                            MySqlGraphProjection.Split(shape, other.DomainKey),
                            cancellationToken)
                        .ConfigureAwait(false)
                    == 0;
            }

            var property = FixedDomainProperty(Binding);
            var fact = Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(candidate =>
                    candidate.EntityName == property.DeclaringType.Name && candidate.PropertyName == property.Name)
                ?? throw Invariant("A fixed graph operand has no captured native address declaration.");

            return await MySqlGraphNativeLiteralEquality
                .MatchMappedAsync(
                    frame,
                    property.GetRelationalTypeMapping(),
                    fact.Collation,
                    DomainKey.UntypedValue,
                    other.DomainKey.UntypedValue,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Acquires one genuine shared physical closure for this domain's declared auxiliary roots.</summary>
        internal async ValueTask<MySqlGraphFeatureProtection.Protection?> ProtectFeaturesAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            if (_featureSources is null)
            {
                return null;
            }

            return await MySqlGraphFeatureProtection
                .AcquireAsync(
                    frame,
                    Binding,
                    _domainKey,
                    _featureSources,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Requires the exact native closure and its originally borrowed canonical operand.</summary>
        internal void RequireFeatureRange(
            MySqlGraphFeatureProtection.Protection protection,
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        ) => protection.RequireCurrent(frame, Binding, source, _domainKey);
    }

    /// <summary>Binds one selected scalar to its existing physical owner and ordinary snapshot root.</summary>
    internal sealed class Component
    {
        public Component(
            Range range,
            IProperty property,
            IQueryable snapshotRoot
        )
        {
            Range = range;
            Property = property;
            SnapshotRoot = snapshotRoot;
        }

        internal Range Range { get; }
        internal IProperty Property { get; }
        internal IQueryable SnapshotRoot { get; }

        /// <summary>Returns the actual locked owner or absence without initializing private storage.</summary>
        internal async ValueTask<CurrentComponent?> ReadCurrentAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var observed = await ReadCoreAsync(scope, null, cancellationToken)
                .ConfigureAwait(false);

            return observed.Current;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Compares a predecessor through its mapping against the current native column.</summary>
        internal ValueTask<CurrentComparison> CompareCurrentAsync(
            MySqlGraphMutationScope scope,
            IProperty expectedProperty,
            object? expectedValue,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(expectedProperty);

            return ReadCoreAsync(
                scope,
                new Expected(expectedProperty, Snapshot(expectedProperty, expectedValue)),
                cancellationToken);
        }

        /// <summary>Tests a requested scope against an already protected complete native owner tuple.</summary>
        internal async ValueTask<bool> ContainsOwnerAsync(
            MySqlGraphMutationScope scope,
            OwnerAddress protectedOwner,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(protectedOwner);
            scope.RequireHostBinding(Range.Binding);

            if (Range.DomainKey is { } key
                && !await MySqlGraphNativeLiteralEquality
                    .MatchAsync(
                        scope,
                        key,
                        Range.DomainOperand ?? throw Invariant("The requested native domain operand is absent."),
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                return false;
            }

            // WHY: The literal matcher owns its separate observation. Keep all remaining
            // native preparation and cleanup inside one loan without minting another owner witness.
            using var nativeObservation = scope.BeginNativeScalarObservation(cancellationToken);
            var table = Range.Table;
            var runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var database = table.Store.Schema
                ?? runtime.Database
                ?? throw Invariant("The requested proof owner has no actual native database.");

            if (!StringComparer.Ordinal.Equals(database, protectedOwner.Database)
                || !StringComparer.Ordinal.Equals(table.Store.Name, protectedOwner.Store.Name))
            {
                return false;
            }

            var primary = table.Metadata.FindPrimaryKey()
                ?? throw Invariant("A protected proof owner requires its original complete primary key.");

            if (primary.Properties.Count != protectedOwner.Properties.Count)
            {
                return false;
            }

            List<MySqlGraphParameter> parameters = [];
            var clauses = new List<string>(protectedOwner.Properties.Count + 1)
            {
                table.Match(Range.DetachedValues(), parameters),
            };

            AppendOwnerTuple(table, primary.Properties, protectedOwner, parameters, clauses);
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexForScalarAsync(
                    scope,
                    table,
                    primary.Properties,
                    nativeObservation,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!StringComparer.Ordinal.Equals(index, "PRIMARY"))
            {
                throw Invariant("The requested proof owner lost its qualified original physical primary key.");
            }

            // WHY: Both predicates anchor the existing protected PK on the actual native table.
            // A separately boxed or CI-equivalent graph key can match; another domain cannot borrow it.
            return await ReadOwnerMatchAsync(
                    scope,
                    table,
                    index,
                    parameters,
                    clauses,
                    nativeObservation,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private async ValueTask<CurrentComparison> ReadCoreAsync(
            MySqlGraphMutationScope scope,
            Expected? expected,
            CancellationToken cancellationToken
        )
        {
            // WHY: Owner stamps consume decoded locator values. A raw range drain does not
            // establish the separate model roundtrip required by that consumer.
            MySqlGraphWriterSourceQuery.ValidatePhysicalLocator(Range.Locator);
            scope.RequireHostBinding(Range.Binding);
            var table = Range.Table;
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    scope,
                    table,
                    Range.ScopeProperties,
                    cancellationToken)
                .ConfigureAwait(false);

            var projection = new IProperty[Range.Locator.Count + 1];

            for (var ordinal = 0; ordinal < Range.Locator.Count; ordinal++)
            {
                projection[ordinal] = Range.Locator[ordinal];
            }

            projection[^1] = Property;
            var comparison = expected is null
                ? null
                : new MySqlGraphNativeProtectionRead.Comparison(
                    Property,
                    expected.Property,
                    Snapshot(expected.Property, expected.Value));

            var runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphNativeProtectionRead? read = null;
            Exception? failure = null;
            CurrentComponent? current = null;
            var matches = false;

            try
            {
                read = await MySqlGraphNativeProtectionRead
                    .OpenAsync(
                        scope,
                        table,
                        projection,
                        Range.DetachedValues(),
                        index,
                        MySqlGraphWriterLock.Update,
                        cancellationToken,
                        comparison: comparison)
                    .ConfigureAwait(false);

                // WHY: A Host-returned wrapper owns cleanup, but cannot manufacture native
                // owner absence, token values or the result of the actual mapped comparison.
                var reader = read.RequireNativeReader();

                if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    scope.Execution.AcquireTransition();
                    var address = new object?[Range.Locator.Count];

                    for (var ordinal = 0; ordinal < address.Length; ordinal++)
                    {
                        address[ordinal] = Snapshot(
                            Range.Locator[ordinal],
                            MySqlGraphValueReader.ReadValue(
                                reader,
                                ordinal,
                                Range
                                    .Locator[ordinal]
                                    .GetRelationalTypeMapping()));
                    }

                    var database = table.Store.Schema
                        ?? runtime.Database
                        ?? throw Invariant("The actual proof owner has no resolved native database address.");

                    var owner = new OwnerAddress(table.Metadata, table.Store, database, Range.Locator, address);
                    var value = MySqlGraphValueReader.ReadValue(
                        reader,
                        address.Length,
                        Property.GetRelationalTypeMapping());

                    current = new CurrentComponent(owner, Property, value);
                    matches = expected is not null && reader.GetBoolean(address.Length + 1);

                    if (await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("A current proof-owner domain is not a unique complete physical tuple.");
                    }
                }

                scope.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                failure = await MySqlGraphMutationCleanup
                    .DisposeAsync(scope.Boundary, read, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            if (read is null)
            {
                throw Invariant("The proof owner has no completed actual native protection read.");
            }

            await read
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);

            scope.Validate(cancellationToken);

            return new CurrentComparison(current, matches);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private sealed record Expected(
            IProperty Property,
            object? Value
        );
    }

    /// <summary>Retains actual scalar owner identity without a binding, DbContext or tracked entry.</summary>
    internal sealed class OwnerAddress
    {
        private readonly IProperty[] _properties;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal OwnerAddress(
            IEntityType metadata,
            StoreObjectIdentifier store,
            string database,
            IReadOnlyList<IProperty> properties,
            IReadOnlyList<object?> values
        )
        {
            if (properties.Count == 0
                || properties.Count != values.Count)
            {
                throw new ArgumentException("A retained owner requires its complete nonempty physical tuple.");
            }

            Metadata = metadata;
            Store = store;
            Database = database;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _properties = properties.ToArray();
            _values = new object?[values.Count];
            Properties = Array.AsReadOnly(_properties);

            for (var index = 0; index < _values.Length; index++)
            {
                _values[index] = Snapshot(_properties[index], values[index]);
            }
        }

        internal IEntityType Metadata { get; }
        internal string Database { get; }
        internal StoreObjectIdentifier Store { get; }

        internal IReadOnlyList<IProperty> Properties { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyList<object?> Values => Array.AsReadOnly(CopyValues());

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        private object?[] CopyValues()
        {
            var copy = new object?[_values.Length];

            for (var index = 0; index < copy.Length; index++)
            {
                copy[index] = Snapshot(_properties[index], _values[index]);
            }

            return copy;
        }
    }

    /// <summary>Retains one actual native owner read with defensive scalar snapshots.</summary>
    internal sealed class CurrentComponent
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _value;

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        internal CurrentComponent(
            OwnerAddress owner,
            IProperty property,
            object? value
        )
        {
            Owner = owner;
            Property = property;
            _value = Snapshot(property, value);
        }

        internal OwnerAddress Owner { get; }

        internal IProperty Property { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? Value => Snapshot(Property, _value);
    }

    /// <summary>Reports native predecessor equality separately from actual locked row absence.</summary>
    internal sealed record CurrentComparison(
        CurrentComponent? Current,
        bool Matches
    );

    internal sealed class Range
    {
        private readonly Domain? _featureDomain;

        private readonly GraphSourceDescriptor? _featureSource;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly Dictionary<IProperty, object?> _values;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal Range(
            GraphBinding binding,
            IEntityType metadata,
            Dictionary<IProperty, object?> values
        )
            : this(binding, metadata, values, null, null) { }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        private Range(
            GraphBinding binding,
            IEntityType metadata,
            Dictionary<IProperty, object?> values,
            GraphKeyDescriptor? domainKey,
            GraphInstanceKey? domainOperand,
            Domain? featureDomain = null,
            GraphSourceDescriptor? featureSource = null
        )
        {
            MySqlGraphPhysicalReadBasis.Validate(metadata);
            Locator = metadata.FindPrimaryKey()
                    ?.Properties
                ?? metadata
                    .GetKeys()
                    .FirstOrDefault()
                    ?.Properties
                ?? throw Invariant("A physical Host range has no complete actual mapped locator.");

            MySqlGraphWriterSourceQuery.ValidateRawPhysicalLocator(Locator);
            Binding = binding;
            Table = new MySqlGraphMutationTable(metadata, binding.Context.GetService<ISqlGenerationHelper>());
            _values = values.ToDictionary(pair => pair.Key, pair => Snapshot(pair.Key, pair.Value));

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            ScopeProperties = Array.AsReadOnly(values.Keys.ToArray());
            DomainKey = domainKey;
            DomainOperand = domainOperand;
            _featureDomain = featureDomain;
            _featureSource = featureSource;
        }

        internal GraphKeyDescriptor? DomainKey { get; }
        internal GraphInstanceKey? DomainOperand { get; }
        internal GraphBinding Binding { get; }
        internal MySqlGraphMutationTable Table { get; }
        internal IReadOnlyList<IProperty> ScopeProperties { get; }
        internal IReadOnlyList<IProperty> Locator { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal Dictionary<IProperty, object?> DetachedValues() => _values.ToDictionary(
            pair => pair.Key,
            pair => Snapshot(pair.Key, pair.Value));

        internal static Range ForKey(
            Domain request,
            IEntityType metadata,
            GraphKeyDescriptor? key
        ) => ForKey(request, metadata, key, null);

        /// <summary>Binds auxiliary metadata without turning a missing graph column into an unscoped read.</summary>
        internal static Range ForSource(
            Domain request,
            GraphSourceDescriptor source
        ) => ForKey(
            request,
            source.Metadata,
            source.GraphKey,
            GraphSourceScope.IsAuxiliary(source.Kind)
                ? source
                : null);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private static Range ForKey(
            Domain request,
            IEntityType metadata,
            GraphKeyDescriptor? key,
            GraphSourceDescriptor? featureSource
        )
        {
            var values = new Dictionary<IProperty, object?>();
            var operand = request.DomainKey;

            if (key is not null)
            {
                var components = MySqlGraphProjection.Split(key, operand);

                for (var index = 0; index < components.Length; index++)
                {
                    if (key.Components[index].Property is { } property)
                    {
                        values.Add(property.Metadata, Snapshot(property.Metadata, components[index]));
                    }
                }
            }
            else if (request.Binding.Descriptor.FixedInstanceKey is null
                && featureSource is null)
            {
                throw Invariant("An unfixed physical Host range has no complete domain projection.");
            }

            return new Range(
                request.Binding,
                metadata,
                values,
                key,
                key is null
                    ? null
                    : operand,
                featureSource is null
                    ? null
                    : request,
                featureSource);
        }

        internal async ValueTask DrainAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken,
            MySqlGraphFeatureProtection.Protection? features = null
        )
        {
            frame.RequireHostBinding(Binding);

            if (_featureDomain is { } domain
                && _featureSource is { } source)
            {
                // WHY: The shared producer already closed the actual parent/child range union.
                // Empty scope coordinates here are metadata, never permission for a child-table scan.
                domain.RequireFeatureRange(
                    features
                    ?? throw Invariant("An auxiliary Host range has no acquired native owner closure."),
                    frame,
                    source);

                return;
            }

            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    frame,
                    Table,
                    ScopeProperties,
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Draining the unfiltered physical range retains native record/next-key locks,
            // including an empty dependency range. No row population is retained in client memory.
            MySqlGraphNativeProtectionRead? read = null;
            Exception? failure = null;

            try
            {
                read = await MySqlGraphNativeProtectionRead
                    .OpenAsync(
                        frame,
                        Table,
                        Locator,
                        DetachedValues(),
                        index,
                        MySqlGraphWriterLock.Update,
                        cancellationToken)
                    .ConfigureAwait(false);

                while (await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    frame.Execution.AcquireTransition();
                }

                frame.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                failure = await MySqlGraphMutationCleanup
                    .DisposeAsync(frame.Boundary, read, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            if (read is null)
            {
                throw Invariant("The protected range has no completed actual native read.");
            }

            await read
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);

            frame.Validate(cancellationToken);
        }
    }
}
