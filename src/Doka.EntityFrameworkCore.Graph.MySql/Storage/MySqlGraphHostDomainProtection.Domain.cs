namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Defines and captures closed Host proof-domain operands, snapshots and current membership.</summary>
internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly record struct SnapshotHeader(
        object? Version,
        object? Incarnation
    );

    private readonly record struct SnapshotAnchor(
        PreparedDomain Domain,
        SnapshotHeader Header
    );

    /// <summary>Identifies an actual declared domain and the finite participation addresses being consumed.</summary>
    internal sealed class DomainRequest
    {
        internal DomainRequest(
            GraphBinding binding,
            GraphHostReadProofDescriptor proof,
            GraphInstanceKey domainKey,
            IReadOnlyList<SourceAddress> addresses
        )
        {
            ArgumentNullException.ThrowIfNull(binding);
            ArgumentNullException.ThrowIfNull(proof);
            ArgumentNullException.ThrowIfNull(domainKey);
            ArgumentNullException.ThrowIfNull(addresses);
            Storage = MySqlGraphHostProofStore.Bind(binding, proof, domainKey);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Addresses = Array.AsReadOnly(addresses.ToArray());
            Validate();
        }

        internal MySqlGraphHostProofStore.Domain Storage { get; }
        internal GraphBinding Binding => Storage.Binding;
        internal GraphHostReadProofDescriptor Proof => Storage.Proof;
        internal GraphInstanceKey DomainKey => Storage.DomainKey;
        internal IReadOnlyList<SourceAddress> Addresses { get; }

        internal void Validate()
        {
            Binding.ValidateReferenceAddress();

            if (Binding.Descriptor.HostReadProofs.All(proof => !ReferenceEquals(proof, Proof))
                || !Proof.DomainKeyType.IsInstanceOfType(DomainKey.UntypedValue)
                || Proof.DomainKeyType != Binding.Descriptor.GraphKeyType)
            {
                throw new ArgumentException("The Host domain must use its actual definition, proof and typed key.");
            }

            // WHY: Validate checks Addresses in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Addresses.Count; index++)
            {
                var address = Addresses[index];
                ArgumentNullException.ThrowIfNull(address);

                if (Binding.Descriptor.Sources.All(source => !ReferenceEquals(source, address.Source))
                    || !Proof.SourcePaths.Contains(address.Source.Path, StringComparer.Ordinal))
                {
                    throw new ArgumentException("A consumed address is outside this proof's declared source coverage.");
                }
            }
        }
    }

    /// <summary>Snapshots a complete actual physical locator without inventing a graph-key identity.</summary>
    internal sealed class SourceAddress
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[]? _values;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal SourceAddress(
            GraphSourceDescriptor source,
            IReadOnlyList<object?> values
        )
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(values);
            Source = source;
            Locator = MySqlGraphSourceQuery.Locator(source);

            if (values.Count != Locator.Count)
            {
                throw new ArgumentException(
                    "A consumed source address must contain every physical locator coordinate.");
            }

            var captured = new object?[values.Count];

            for (var index = 0; index < captured.Length; index++)
            {
                captured[index] = Snapshot(Locator[index], values[index]);
            }

            _values = captured;
        }

        private SourceAddress(
            GraphSourceDescriptor source,
            MySqlGraphNativeReadDependency.RowInputs inputs
        )
        {
            Source = source;
            Locator = MySqlGraphSourceQuery.Locator(source);
            NativeInputs = inputs;

            if (inputs.Count != Locator.Count)
            {
                throw Invariant("A genuine source address lost its complete native primary key.");
            }
        }

        internal GraphSourceDescriptor Source { get; }
        internal IReadOnlyList<IProperty> Locator { get; }
        internal MySqlGraphNativeReadDependency.RowInputs? NativeInputs { get; }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal IReadOnlyList<object?> Values
        {
            get
            {
                var captured = _values
                    ?? throw Invariant("A native source address does not grant decoded locator values.");

                var copy = new object?[captured.Length];

                for (var index = 0; index < copy.Length; index++)
                {
                    copy[index] = Snapshot(Locator[index], captured[index]);
                }

                return Array.AsReadOnly(copy);
            }
        }

        /// <summary>Borrows every native PK coordinate from this exact genuine source row and binding.</summary>
        internal static SourceAddress FromNative(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOrdinarySourceRead.Page page,
            int row
        ) => new(page.Source, MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, page, row));

        /// <summary>Intersects the ordinary EF population with its complete borrowed native PK point.</summary>
        internal IQueryable NativeRoot(
            GraphBinding binding,
            IQueryable ordinary
        )
        {
            var inputs = NativeInputs ?? throw Invariant("The source address has no genuine native input owner.");
            var uses = Locator
                .Select((property, index) => (index, property))
                .ToArray();

            return MySqlGraphSourceQuery.NativeInputRoot(inputs.Frame, binding, Source, ordinary, inputs, uses);
        }
    }

    /// <summary>Retains separate B/C proof values and participation consumed in the ordinary B statement.</summary>
    internal sealed class DomainWitness
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _currentVersion;
        private readonly MySqlGraphMutationScope _frame;

        private readonly IProperty _incarnationProperty;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _snapshotIncarnation;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly IReadOnlyList<bool> _snapshotParticipation;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _snapshotVersion;
        private readonly IProperty _versionProperty;
        private bool _released;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal DomainWitness(
            MySqlGraphMutationScope frame,
            DomainRequest request,
            IProperty versionProperty,
            IProperty incarnationProperty,
            object?[] baseline,
            MySqlGraphHostProofStore.CurrentComponent version
        )
        {
            _frame = frame;
            Request = request;
            _versionProperty = versionProperty;
            _incarnationProperty = incarnationProperty;
            _snapshotVersion = Snapshot(versionProperty, baseline[0]);
            _snapshotIncarnation = Snapshot(incarnationProperty, baseline[1]);
            _currentVersion = Snapshot(versionProperty, version.Value);
            var participation = new bool[request.Addresses.Count];

            for (var index = 0; index < participation.Length; index++)
            {
                participation[index] = baseline[index + 3] is true;
            }

            _snapshotParticipation = Array.AsReadOnly(participation);
        }

        internal DomainRequest Request { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? SnapshotVersion => Read(_versionProperty, _snapshotVersion);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? SnapshotIncarnation => Read(_incarnationProperty, _snapshotIncarnation);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? CurrentVersion => Read(_versionProperty, _currentVersion);

        internal IReadOnlyList<bool> SnapshotParticipation
        {
            get
            {
                Validate();

                return _snapshotParticipation;
            }
        }

        internal void Release() => _released = true;

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private object? Read(
            IProperty property,
            object? value
        )
        {
            Validate();

            return Snapshot(property, value);
        }

        private void Validate()
        {
            ObjectDisposedException.ThrowIf(_released, this);
            _frame.Validate(_frame.Execution.CancellationToken);
        }
    }

    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    private sealed class PreparedDomain
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly GraphInstanceKey _graphOperand;
        private SnapshotHeader? _header;
        private MySqlGraphHostProofStore.CurrentComponent? _incarnation;
        private MySqlGraphHostProofStore.CurrentComponent? _version;

        internal PreparedDomain(
            DomainRequest request,
            GraphInstanceKey? graphOperand = null
        )
        {
            Request = request;
            _graphOperand = GraphInstanceKey.FromTracked(
                request.Binding.Descriptor.GraphKeyType,
                MySqlGraphHostProofStore.CaptureDomain(
                    request.Binding,
                    request.Proof,
                    (graphOperand ?? request.DomainKey).UntypedValue));
        }

        internal DomainRequest Request { get; }
        internal MySqlGraphHostProofStore.Component Version => Request.Storage.Version;
        internal MySqlGraphHostProofStore.Component Incarnation => Request.Storage.Incarnation;
        internal IReadOnlyList<MySqlGraphHostProofStore.Range> Ranges => Request.Storage.Ranges;
        internal MySqlGraphFeatureProtection.Protection? Features { get; private set; }
        internal SnapshotHeader Header => _header ?? throw Invariant("The original ordinary header is absent.");

        private GraphInstanceKey GraphOperand => GraphInstanceKey.FromTracked(
            Request.Binding.Descriptor.GraphKeyType,
            MySqlGraphHostProofStore.CaptureDomain(
                Request.Binding,
                Request.Proof,
                _graphOperand.UntypedValue));

        internal async ValueTask ProtectFeaturesAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        ) => Features = await Request
            .Storage
            .ProtectFeaturesAsync(frame, cancellationToken)
            .ConfigureAwait(false);

        internal Exception? ReleaseFeatures(
            Exception? failure
        )
        {
            var features = Features;
            Features = null;

            return features?.Release(failure) ?? failure;
        }

        internal void Capture(
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            object?[] baseline
        )
        {
            _version = version;
            _incarnation = incarnation;
            _header = new SnapshotHeader(
                Snapshot(Version.Property, baseline[0]),
                Snapshot(Incarnation.Property, baseline[1]));
        }

        internal DomainWitness Witness(
            MySqlGraphMutationScope frame,
            object?[] baseline
        )
        {
            var versionProperty = Version.Property;
            var incarnationProperty = Incarnation.Property;
            var version = _version ?? throw Invariant("The protected current version is absent.");

            if (_incarnation is null)
            {
                throw Invariant("The protected current incarnation is absent.");
            }

            return new DomainWitness(frame, Request, versionProperty, incarnationProperty, baseline, version);
        }

        internal async ValueTask<IReadOnlyList<SnapshotAnchor>> SelectAnchorsAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<PreparedDomain> domains,
            CancellationToken cancellationToken
        )
        {
            var required = new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance);

            // WHY: SelectAnchorsAsync appends Request.Addresses entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Request.Addresses.Count; index++)
            {
                var chain = GraphSourceScope.Resolve(Request.Binding.Descriptor, Request.Addresses[index].Source);

                // WHY: SelectAnchorsAsync appends chain entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var level = 0; level < chain.Count; level++)
                {
                    required.Add(chain[level]);
                    AddPrincipal(chain[level].SourceKey);
                    AddPrincipal(chain[level].TargetKey);
                }
            }

            List<SnapshotAnchor> selected = [];

            // WHY: SelectAnchorsAsync walks domains in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < domains.Count; index++)
            {
                var domain = domains[index];

                if (!ReferenceEquals(Request.Binding, domain.Request.Binding)
                    || (required.Count != 0 && required.All(source => !Covers(domain.Request.Proof, source)))
                    || (required.Count == 0 && !ReferenceEquals(this, domain)))
                {
                    continue;
                }

                if (ReferenceEquals(this, domain)
                    || await Request
                        .Storage
                        .SameGraphAsync(frame, domain.Request.Storage, cancellationToken)
                        .ConfigureAwait(false))
                {
                    selected.Add(new SnapshotAnchor(domain, domain.Header));
                }
            }

            // WHY: Check every required source against the selected closed proof anchors before returning them.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in required)
            {
                if (selected.All(anchor => !Covers(anchor.Domain.Request.Proof, source)))
                {
                    throw Invariant("An ordinary owner source lacks its explicitly closed graph-domain header.");
                }
            }

            return selected.AsReadOnly();

            void AddPrincipal(
                GraphKeyDescriptor? key
            )
            {
                if (key?.PrincipalSourcePath is { } path)
                {
                    required.Add(Request.Binding.Descriptor.Sources.Single(source => source.Path == path));
                }
            }
        }

        internal ValueTask<object?[]> ReadSnapshotAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        ) => ReadSnapshotAsync(frame, Request.Addresses, null, cancellationToken);

        internal async ValueTask<object?[]> ReadSnapshotAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<SourceAddress> addresses,
            SnapshotHeader? capturedHeader,
            CancellationToken cancellationToken,
            IReadOnlyList<SnapshotAnchor>? anchors = null,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical = null
        )
        {
            var baseline = new object?[checked(3 + addresses.Count)];
            var header = capturedHeader;

            if (addresses.Any(address => GraphSourceScope.IsAuxiliary(address.Source.Kind)))
            {
                var observed = await ReadSnapshotAsync(
                        frame,
                        Array.Empty<SourceAddress>(),
                        header,
                        cancellationToken,
                        anchors)
                    .ConfigureAwait(false);

                baseline[0] = Snapshot(Version.Property, observed[0]);
                baseline[1] = Snapshot(Incarnation.Property, observed[1]);
                baseline[2] = true;
                header = new SnapshotHeader(baseline[0], baseline[1]);

                for (var index = 0; index < addresses.Count; index++)
                {
                    var address = addresses[index];
                    var chain = GraphSourceScope.Resolve(Request.Binding.Descriptor, address.Source);
                    baseline[index + 3] = await ReadParticipationAsync(
                            frame,
                            chain,
                            0,
                            () => AddressRoot(address, anchors),
                            true,
                            header.Value,
                            anchors,
                            cancellationToken,
                            address.NativeInputs)
                        .ConfigureAwait(false);
                }

                return baseline;
            }

            for (var offset = 0;; offset += MaximumSnapshotAddresses)
            {
                var count = Math.Min(MaximumSnapshotAddresses, addresses.Count - offset);
                var inputs = NativeBatch(frame, Request.Binding, addresses, offset, count);
                var values = await ReadValuesAsync(
                        frame,

                        // WHY: ReadValuesAsync prepares synchronously and fully materializes before
                        // these loop coordinates or the retained header can change.
                        () => BuildSnapshot(
                            addresses,

                            // ReSharper disable once AccessToModifiedClosure
                            offset,

                            // ReSharper disable once AccessToModifiedClosure
                            count,

                            // ReSharper disable once AccessToModifiedClosure
                            header,
                            anchors,
                            canonical),
                        inputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (offset == 0)
                {
                    baseline[0] = Snapshot(Version.Property, values[0]);
                    baseline[1] = Snapshot(Incarnation.Property, values[1]);
                    baseline[2] = true;
                    header ??= new SnapshotHeader(baseline[0], baseline[1]);
                }

                for (var index = 0; index < count; index++)
                {
                    baseline[3 + offset + index] = values[3 + index];
                }

                if (offset + count == addresses.Count)
                {
                    break;
                }
            }

            return baseline;
        }

        private async ValueTask<bool> ReadParticipationAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<GraphSourceDescriptor> chain,
            int level,
            Func<IQueryable> rootFactory,
            bool physicalAddress,
            SnapshotHeader header,
            IReadOnlyList<SnapshotAnchor>? anchors,
            CancellationToken cancellationToken,
            MySqlGraphNativeReadDependency.RowInputs? nativeInputs = null
        )
        {
            var source = chain[level];
            RequireCovered(source, anchors);

            if (!GraphSourceScope.IsAuxiliary(source.Kind))
            {
                var values = await ReadValuesAsync(
                        frame,
                        () => BuildAnchored(
                            [
                                Expression.Convert(MySqlGraphSourceQuery.Any(rootFactory()), typeof(object)),
                            ],
                            header,
                            anchors),
                        nativeInputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                frame.Execution.AcquireTransition();

                return values[3] is true;
            }

            // WHY: Only one ordinary parent candidate and one seek position survive recursion.
            // Current physical parent pages cannot stand in for an older ordinary RR population.
            frame.Execution.Retain(2);
            Exception? failure = null;
            var result = false;

            try
            {
                // WHY: A genuine complete native PK point needs no decoded seek position.
                // Scanned ordinary parents retain the existing strict decoded After cursor.
                var locator = physicalAddress && nativeInputs is not null
                    ? Array.Empty<IProperty>()
                    : MySqlGraphSourceQuery.Locator(source);

                var role = GraphSourceScope.OwnerRole(source);
                var ownerKey = role.KeyBinding ?? throw Invariant("An auxiliary owner key is absent.");
                object?[]? position = null;

                while (true)
                {
                    IQueryable<object?[]> PrepareChild()
                    {
                        var root = physicalAddress && nativeInputs is not null
                            ? rootFactory()

                            // WHY: ReadValuesAsync consumes this preparation before the awaited page
                            // completes; position changes only after that complete observation.
                            // ReSharper disable once AccessToModifiedClosure
                            : MySqlGraphWriterSourceQuery.After(rootFactory(), frame, source, position);

                        var row = Expression.Parameter(root.ElementType, "ordinaryChild");
                        var payload = new Expression[1 + locator.Count + ownerKey.Components.Count];
                        payload[0] = Expression.Convert(MySqlGraphSourceQuery.Any(root), typeof(object));

                        for (var index = 0; index < locator.Count; index++)
                        {
                            payload[index + 1] = FirstValue(
                                root,
                                row,
                                MySqlGraphProjection.Property(row, locator[index]));
                        }

                        for (var index = 0; index < ownerKey.Components.Count; index++)
                        {
                            payload[1 + locator.Count + index] = FirstValue(
                                root,
                                row,
                                MySqlGraphProjection.Component(ownerKey.Components[index], row));
                        }

                        return BuildAnchored(payload, header, anchors);
                    }

                    var values = await ReadValuesAsync(frame, PrepareChild, nativeInputs, cancellationToken)
                        .ConfigureAwait(false);

                    if (values[3] is not true)
                    {
                        break;
                    }

                    frame.Execution.AcquireTransition();
                    var next = new object?[locator.Count];

                    for (var index = 0; index < next.Length; index++)
                    {
                        next[index] = Snapshot(locator[index], values[4 + index]);
                    }

                    var parts = new object?[ownerKey.Components.Count];

                    for (var index = 0; index < parts.Length; index++)
                    {
                        parts[index] = values[4 + locator.Count + index];
                    }

                    var owner = MySqlGraphProjection.Compose(ownerKey, parts);
                    var parent = chain[level + 1];
                    result = await ReadParticipationAsync(
                            frame,
                            chain,
                            level + 1,
                            () => ParentRoot(parent, role, owner, anchors),
                            false,
                            header,
                            anchors,
                            cancellationToken,
                            nativeInputs)
                        .ConfigureAwait(false);

                    if (result || physicalAddress)
                    {
                        break;
                    }

                    position = next;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 2, failure);
            GraphReadCleanup.Throw(failure);

            return result;
        }

        private IQueryable AddressRoot(
            SourceAddress address,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            RequireCovered(address.Source, anchors);
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, address.Source.Metadata);
            root = address.NativeInputs is not null
                ? address.NativeRoot(Request.Binding, root)
                : MySqlGraphSourceQuery.Addresses(
                    root,
                    address.Locator,

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    [new MySqlGraphCandidate(address.Values.ToArray())]);

            return MySqlGraphSourceQuery.Root(root, address.Source, GraphOperand);
        }

        private IQueryable CanonicalPrincipalRoot(
            SourceAddress address,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof canonical,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            canonical.ValidateCurrent(canonical.Frame, address.Source);
            RequireCovered(address.Source, anchors);

            if (!ReferenceEquals(Request.Binding, canonical.Binding)
                || !ReferenceEquals(address.Source, canonical.Source))
            {
                throw Invariant("The canonical principal address substituted its original binding or purpose.");
            }

            // WHY: Canonical navigation uses the real Host EF population. Node.WhereSource
            // controls Graph membership, while the original proof protects selected Host key facts.
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, address.Source.Metadata);
            root = address.NativeRoot(Request.Binding, root);

            return MySqlGraphSourceQuery.ScopeOnly(root, address.Source, GraphOperand);
        }

        private IQueryable ParentRoot(
            GraphSourceDescriptor parent,
            GraphRoleDescriptor ownerRole,
            object owner,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            RequireCovered(parent, anchors);
            var key = ownerRole.KeyBinding ?? throw Invariant("An auxiliary owner key is absent.");

            // WHY: Each command receives another detached key instance. A Host parameter
            // callback cannot mutate the retained ordinary owner or the next parent-page predicate.
            var parameter = GraphSourceKey.FromTracked(
                key.CanonicalType,
                MySqlGraphProjection.Compose(key, MySqlGraphProjection.Split(key, owner)));

            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, parent.Metadata);
            var row = Expression.Parameter(root.ElementType, "ordinaryParent");
            var predicate = MySqlGraphCanonicalIdentity.FeatureOwnerValue(
                Request.Binding.Descriptor,
                parent,
                row,
                ownerRole,
                parameter,
                PrincipalRoot);

            root = MySqlGraphSourceQuery.Where(root, Expression.Lambda(predicate, row));

            // WHY: A no-scope auxiliary root is already bounded by its complete typed owner.
            // Its membership is still contingent on every recursively resolved scoped parent.
            return MySqlGraphSourceQuery.Root(root, parent, GraphOperand);

            IQueryable PrincipalRoot(
                GraphSourceDescriptor source
            )
            {
                RequireCovered(source, anchors);

                if (GraphSourceScope.IsAuxiliary(source.Kind)
                    && source.GraphKey is null)
                {
                    throw Invariant("A selected principal cannot bypass an auxiliary owner scope.");
                }

                return MySqlGraphSourceQuery.Root(Request.Binding.Context, source, GraphOperand);
            }
        }

        private void RequireCovered(
            GraphSourceDescriptor source,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            if (Request.Binding.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source))
                || !(anchors?.Any(anchor => Covers(anchor.Domain.Request.Proof, source))
                    ?? Covers(Request.Proof, source)))
            {
                throw Invariant("An ordinary source is outside its explicitly protected header union.");
            }
        }

        private IQueryable<object?[]> BuildSnapshot(
            IReadOnlyList<SourceAddress> addresses,
            int offset,
            int count,
            SnapshotHeader? header,
            IReadOnlyList<SnapshotAnchor>? anchors,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical
        )
        {
            var payload = new Expression[count];

            for (var index = 0; index < count; index++)
            {
                var address = addresses[offset + index];
                var root = canonical is null
                    ? AddressRoot(address, anchors)
                    : CanonicalPrincipalRoot(address, canonical, anchors);

                payload[index] = Expression.Convert(MySqlGraphSourceQuery.Any(root), typeof(object));
            }

            return BuildAnchored(payload, header, anchors);
        }

        private IQueryable<object?[]> BuildAnchored(
            Expression[] payload,
            SnapshotHeader? capturedHeader,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            var root = Version.SnapshotRoot;
            var incarnationRoot = Incarnation.SnapshotRoot;

            if (capturedHeader is { } header)
            {
                root = HeaderRoot(Version, header.Version);
                incarnationRoot = HeaderRoot(Incarnation, header.Incarnation);
            }

            var row = Expression.Parameter(root.ElementType, "proofOwner");
            var incarnation = Expression.Parameter(incarnationRoot.ElementType, "incarnationOwner");
            var values = new Expression[3 + payload.Length];
            values[0] = Expression.Convert(MySqlGraphProjection.Property(row, Version.Property), typeof(object));
            values[1] = FirstValue(
                incarnationRoot,
                incarnation,
                MySqlGraphProjection.Property(incarnation, Incarnation.Property));

            var intact = MySqlGraphSourceQuery.Any(incarnationRoot);

            if (anchors is not null)
            {
                // WHY: BuildAnchored folds anchors operands into the native expression tree in their current order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < anchors.Count; index++)
                {
                    var anchor = anchors[index];
                    intact = Expression.AndAlso(
                        intact,
                        Expression.AndAlso(
                            MySqlGraphSourceQuery.Any(HeaderRoot(anchor.Domain.Version, anchor.Header.Version)),
                            MySqlGraphSourceQuery.Any(
                                HeaderRoot(
                                    anchor.Domain.Incarnation,
                                    anchor.Header.Incarnation))));
                }
            }

            values[2] = Expression.Convert(intact, typeof(object));

            for (var index = 0; index < payload.Length; index++)
            {
                values[index + 3] = payload[index];
            }

            return MySqlGraphSourceQuery.Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row));
        }

        private static IQueryable HeaderRoot(
            MySqlGraphHostProofStore.Component component,
            object? value
        ) => MySqlGraphSourceQuery.Addresses(
            component.SnapshotRoot,
            [component.Property],
            [new MySqlGraphCandidate([Snapshot(component.Property, value)])]);

        private static Expression FirstValue(
            IQueryable root,
            ParameterExpression row,
            Expression value
        ) => MySqlGraphSourceQuery.First(root, Expression.Lambda(Expression.Convert(value, typeof(object)), row));

        private static MySqlGraphNativeReadDependency.RowInputs? NativeBatch(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            IReadOnlyList<SourceAddress> addresses,
            int offset,
            int count
        )
        {
            if (count == 0)
            {
                return null;
            }

            var first = addresses[offset].NativeInputs;
            first?.RequireCurrent(frame, binding.Descriptor);

            for (var index = 1; index < count; index++)
            {
                var current = addresses[offset + index].NativeInputs;

                if (first is null
                    && current is null)
                {
                    continue;
                }

                if (first is null
                    || current is null)
                {
                    throw Invariant("A source snapshot batch cannot mix decoded and genuine native address inputs.");
                }

                first.RequireSameSourcePage(current);
            }

            return first;
        }

        private static async ValueTask<object?[]> ReadValuesAsync(
            MySqlGraphMutationScope frame,
            Func<IQueryable<object?[]>> prepare,
            MySqlGraphNativeReadDependency.RowInputs? nativeInputs,
            CancellationToken cancellationToken
        )
        {
            MySqlGraphRows<object?[]>? rows = null;
            MySqlGraphMutationScope.NativeObservation? processing = null;
            object?[]? values = null;
            Exception? failure = null;

            try
            {
                if (nativeInputs is not null)
                {
                    processing = frame.BeginNativeScalarObservation(cancellationToken);

                    if (!ReferenceEquals(nativeInputs.Frame, frame))
                    {
                        throw Invariant("The native source address belongs to another actual mutation frame.");
                    }

                    nativeInputs.RequireCurrent();
                    rows = await MySqlGraphRows<object?[]>
                        .ReadDependencyAsync(
                            prepare(),
                            frame.Execution,
                            2,
                            nativeInputs.Dependency,
                            processing.Value,
                            cancellationToken)
                        .ConfigureAwait(false);

                    processing.Value.RequireScalarCurrent(frame, cancellationToken);
                }
                else
                {
                    rows = await MySqlGraphRows<object?[]>
                        .ReadAsync(
                            prepare(),
                            frame.Execution,
                            2,
                            frame.Lease,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                frame.Validate(cancellationToken);

                if (rows is not { Count: 1 }
                    || rows[0][2] is not true)
                {
                    throw Invariant("The ordinary Host snapshot lost its unique captured proof-owner anchor.");
                }

                values = rows[0];
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            var cleanup = GraphReadCleanup.Capture(rows, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }

            if (processing is { } observation)
            {
                try
                {
                    observation.Dispose();
                }
                catch (Exception secondary)
                {
                    failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, secondary);
                }
            }

            GraphReadCleanup.Throw(failure);

            return values ?? throw Invariant("The ordinary anchored scalar projection is absent.");
        }
    }
}
