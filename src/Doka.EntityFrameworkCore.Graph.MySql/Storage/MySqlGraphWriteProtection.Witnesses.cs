namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Defines scalar witness and original-address loans owned by one native protection operation.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Borrows only a genuine Host impact range, separately from complete point identities.</summary>
    internal sealed class HostRangeRead
    {
        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal HostRangeRead(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> address,
            MySqlGraphNativeProtectionRead.Prefix? native,
            MySqlGraphNativeProofGuard.SourceRead? read
        )
        {
            if (owner._acquisitionKind is not AcquisitionKind.Host)
            {
                throw Invariant("A Host impact range requires its actual transition owner.");
            }

            Owner = owner;
            Source = source;
            Properties = address.Keys.ToArray();
            Values = address.Values.ToArray();
            NativeAddress = native;
            Read = read;
        }

        internal MySqlGraphWriteProtection Owner { get; }
        internal GraphSourceDescriptor Source { get; }

        internal IReadOnlyList<IProperty> Properties { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyList<object?> Values { get; }
        internal MySqlGraphNativeProofGuard.SourceRead? Read { get; }
        internal MySqlGraphNativeProtectionRead.Prefix? NativeAddress { get; }

        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Owner.ValidateSourceOperand(frame);

            if (!ReferenceEquals(Owner._hostRange, this)
                || !ReferenceEquals(Source, source)
                || (NativeAddress is null
                    && Read is null
                    && Owner.Descriptor.FixedInstanceKey is null))
            {
                throw Invariant("A Host impact range lost its actual native range or fixed-instance closure.");
            }

            if (NativeAddress is not null)
            {
                var table = Owner.SourceWitnesses.ModelTable(source.Metadata);
                NativeAddress.RequireCurrent(frame, table);
            }

            Read?.ValidateOwner(Owner);
        }
    }

    private sealed record ProofStorage(
        GraphPrivateProofSchema.Binding Binding,
        MySqlGraphPhysicalSource.Range Range,
        MySqlGraphNativeColumnFacts.ProtectedColumns Columns
    );

    /// <summary>Owns the exact declared Host-principal purpose under already acquired native source barriers.</summary>
    internal sealed class CanonicalPrincipalRead
    {
        private readonly long _effectVersion;
        private readonly MySqlGraphNativeLocator _locator;
        private readonly MySqlGraphNativeProtectionRead.Prefix _scope;
        private readonly MySqlGraphMutationTable _table;

        private CanonicalPrincipalRead(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            GraphSourceDescriptor principal,
            MySqlGraphMutationTable table,
            MySqlGraphNativeLocator locator,
            MySqlGraphNativeProtectionRead.Prefix scope,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? proof
        )
        {
            Owner = owner;
            Dependent = dependent;
            Endpoint = endpoint;
            Source = principal;
            Proof = proof;
            _table = table;
            _locator = locator;
            _scope = scope;
            _effectVersion = owner._maintenanceEffectVersion;
        }

        internal MySqlGraphWriteProtection Owner { get; }
        internal MySqlGraphMutationScope Frame => Owner.Frame;
        internal GraphBinding Binding => Owner.Binding;
        internal GraphSourceDescriptor Dependent { get; }
        internal GraphKeyDescriptor Endpoint { get; }
        internal GraphSourceDescriptor Source { get; }
        internal GraphInstanceKey GraphOperand => Owner.GraphKey;
        internal MySqlGraphNativeProofGuard.CanonicalPrincipalProof? Proof { get; }

        internal static async ValueTask<CanonicalPrincipalRead> BindAsync(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            CancellationToken cancellationToken
        )
        {
            owner.ValidateSourceOperand(owner.Frame);
            owner.RequireDeclaredSource(dependent);
            var principal = owner.Descriptor.Sources.SingleOrDefault(source =>
                    source.Path == endpoint.PrincipalSourcePath)
                ?? throw Invariant("The declared canonical endpoint has no actual principal source.");

            var navigation = endpoint.NavigationName is { } name
                ? dependent.Metadata.FindNavigation(name)
                : null;

            if (!(ReferenceEquals(dependent.SourceKey, endpoint)
                    || ReferenceEquals(dependent.TargetKey, endpoint)
                    || dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, endpoint)))
                || principal.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || endpoint.PrincipalEntityName != principal.Metadata.Name
                || navigation is null
                || navigation.TargetEntityType.Name != principal.Metadata.Name
                || endpoint.DependentForeignKey.Count == 0
                || !navigation.ForeignKey.Properties.SequenceEqual(
                    endpoint.DependentForeignKey.Select(property => property.Metadata))
                || !navigation.ForeignKey.PrincipalKey.Properties.SequenceEqual(
                    endpoint.PrincipalKey.Select(property => property.Metadata))
                || principal.Key is not { } canonical
                || canonical.CanonicalType != endpoint.CanonicalType
                || !canonical
                    .Properties
                    .Select(property => property.Metadata)
                    .SequenceEqual(
                        endpoint.CanonicalPrincipalKey.Select(property => property.Metadata)))
            {
                throw Invariant("A canonical read requires the exact declared endpoint and complete Host FK.");
            }

            var support = MySqlGraphWriterSourceQuery.InspectCanonicalShape(owner.Binding, principal);
            await owner
                .EnsureSourceLocatorAsync(principal, cancellationToken)
                .ConfigureAwait(false);

            await owner
                .EnsureSourceReadBasisAsync(principal, cancellationToken)
                .ConfigureAwait(false);

            var locator = owner.RequireSourceLocator(principal);
            var scope = owner.TryRequireSourceScope(principal)
                ?? throw Invariant("A canonical principal requires its actual complete native graph scope.");

            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? proof = null;

            if (owner.SourceWitnesses.TryRequireGuardedRead(principal) is not null)
            {
                proof = await (owner._sourceGuard ?? throw Invariant("The selected principal guard is absent."))
                    .OpenCanonicalPrincipalProofAsync(owner, dependent, endpoint, principal, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (owner._sourceGuard is not null
                && owner.Descriptor.HostReadProofs.Any(declaration =>
                    declaration.SourcePaths.Contains(principal.Path, StringComparer.Ordinal)
                    || ReferenceEquals(declaration.OwnerSource, principal)))
            {
                throw Invariant("The declared principal proof was not selected before native acquisition.");
            }

            if (support.Status is GraphSupportStatus.Conditional
                && proof is null)
            {
                throw Unsupported("The canonical Host filter requires its actual selected protection union.");
            }

            var table = owner.SourceWitnesses.ModelTable(principal.Metadata);
            var read = new CanonicalPrincipalRead(
                owner,
                dependent,
                endpoint,
                principal,
                table,
                locator,
                scope,
                proof);

            read.ValidateCurrent(owner.Frame, principal);

            return read;
        }

        /// <summary>Reobserves the captured original B/header/P union without acquiring another baseline.</summary>
        internal ValueTask ObserveCapturedAsync(
            CancellationToken cancellationToken
        )
        {
            ValidateOwner(Owner);

            return Owner.ObserveCanonicalPageAsync(this, null, cancellationToken);
        }

        /// <summary>Checks exact original purpose, native scope, presence facts and current effect version.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Owner.ValidateSourceOperand(frame);

            if (!ReferenceEquals(Source, source)
                || _effectVersion != Owner._maintenanceEffectVersion)
            {
                throw Invariant("The canonical principal purpose belongs to another source or effect version.");
            }

            _locator.RequireCurrent(frame, _table);
            _scope.RequireCurrent(frame, _table);
            Owner.RequireSourceReadBasis(Source);
            Proof?.ValidateOwner(Owner);
        }

        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            if (!ReferenceEquals(Owner, owner))
            {
                throw Invariant("The canonical principal purpose belongs to another native operation owner.");
            }

            ValidateCurrent(owner.Frame, Source);
        }
    }

    /// <summary>Retains complete scalar values and their actual current-source decoder.</summary>
    internal sealed class ProtectedRow : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly Dictionary<IProperty, object?>? _nativeValues;

        private readonly bool _ownsRoot;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;
        private bool _disposed;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal ProtectedRow(
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] values,
            GraphExecutionScope execution,
            Dictionary<IProperty, object?>? nativeValues,
            bool ownsRoot = true
        )
        {
            Source = source;
            Root = root;
            _values = values;
            _execution = execution;
            _nativeValues = nativeValues;
            _ownsRoot = ownsRoot;
        }

        /// <summary>Gets the actual source, including its alias and complete physical key mapping.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets the current-row decoder borrowed by compact/original store consumers.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot Root { get; }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        /// <summary>Gets this owner's scalar snapshot; no Host entity was materialized.</summary>
        internal object?[] Values
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                return _values;
            }
        }

        /// <summary>Releases its actual cursor and scalar-row reservation once.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // WHY: A qualified generated batch owns its shared root separately; disposing one
            // borrowed scalar row must not invalidate the remaining rows from that same native read.
            var failure = _ownsRoot
                ? GraphReadCleanup.Capture(Root, null)
                : null;

            Array.Clear(_values);
            if (_nativeValues is not null)
            {
                foreach (var value in _nativeValues.Values)
                {
                    if (value is byte[] bytes)
                    {
                        Array.Clear(bytes);
                    }
                }

                _nativeValues.Clear();
            }

            try
            {
                _execution.Release(
                    _nativeValues is null
                        ? 1
                        : 2);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Reads a mapped property from the retained complete current row.</summary>
        internal object? Value(
            IProperty property
        ) => Root.Value(Values, property);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Reads only a genuine native scalar captured before this source page was released.</summary>
        internal object? NativeValue(
            IProperty property
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _nativeValues is not null && _nativeValues.TryGetValue(property, out var value)
                ? value
                : throw Invariant("The actual protected row did not capture this required native proof scalar.");
        }
    }

    /// <summary>Owns bounded captured-original expressions and borrows the caller's native parameters.</summary>
    internal sealed class StoredOriginalSql
    {
        private readonly MySqlGraphWriteProtection _owner;
        private readonly List<MySqlGraphParameter> _parameters;

        public StoredOriginalSql(
            MySqlGraphWriteProtection owner,
            MySqlGraphMutationTable originalTable,
            List<MySqlGraphParameter> parameters,
            IReadOnlyList<string> tables,
            IReadOnlyList<string> predicates,
            IReadOnlyList<string> from,
            IReadOnlyList<string> to
        )
        {
            _owner = owner;
            _parameters = parameters;
            OriginalTable = originalTable;
            Tables = tables;
            Predicates = predicates;
            From = from;
            To = to;
        }

        internal MySqlGraphMutationTable OriginalTable { get; }
        internal IReadOnlyList<string> Tables { get; }
        internal IReadOnlyList<string> Predicates { get; }
        internal IReadOnlyList<string> From { get; }
        internal IReadOnlyList<string> To { get; }

        /// <summary>Projects an unfiltered principal through the captured-value native literal renderer.</summary>
        internal IReadOnlyList<string> PrincipalParts(
            GraphKeyDescriptor key,
            MySqlGraphMutationTable table,
            string alias
        )
        {
            var result = new string[key.Components.Count];

            for (var index = 0; index < result.Length; index++)
            {
                var component = key.Components[index];
                result[index] = component.Property is { } property
                    ? table.Column(property.Metadata, alias)
                    : _owner.StoredParameter(component, component.Literal!.Value, _parameters);
            }

            return result;
        }
    }

    /// <summary>Owns only the temporary current principal snapshots for one stored original.</summary>
    internal sealed class OriginalEndpoints : IDisposable
    {
        private readonly MySqlGraphWriteProtection _owner;
        private ProtectedRow[]? _owned;

        internal OriginalEndpoints(
            MySqlGraphWriteProtection owner,
            ProtectedRow[] owned,
            ProtectedRow from,
            ProtectedRow to,
            EdgeKind kind,
            GraphArcSet arcs
        )
        {
            _owner = owner;
            _owned = owned;
            From = from;
            To = to;
            Kind = kind;
            Arcs = arcs;
        }

        /// <summary>Gets the actual original source principal, without request-oriented reversal.</summary>
        internal ProtectedRow From { get; }

        /// <summary>Gets the actual original target principal.</summary>
        internal ProtectedRow To { get; }

        /// <summary>Gets the stored structural kind through the qualified model's scalar value.</summary>
        internal EdgeKind Kind { get; }

        /// <summary>Gets the shared complete orientation set, with native self equality already applied.</summary>
        internal GraphArcSet Arcs { get; }

        /// <summary>Releases this producer's snapshots without touching independently owned witnesses.</summary>
        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        /// <summary>Releases temporary captures while preserving a producer's existing primary failure.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            if (_owned is not { } owned)
            {
                return failure;
            }

            _owned = null;

            return _owner.ReleaseEndpointRows(owned, failure);
        }
    }

    /// <summary>Owns actual addition structure and its already held native original address.</summary>
    internal sealed class CreationAddress
    {
        private readonly MySqlGraphWriteProtection _owner;
        private readonly GraphSourceDescriptor _source;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal CreationAddress(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            OriginalAddress address,
            IReadOnlyDictionary<IProperty, object?> values,
            EdgeKind kind
        )
        {
            _owner = owner;
            _source = source;
            Address = address;
            Values = values;
            Kind = kind;
        }

        internal OriginalAddress Address { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyDictionary<IProperty, object?> Values { get; }
        internal EdgeKind Kind { get; }

        internal void Require(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source
        )
        {
            if (!ReferenceEquals(_owner, owner)
                || !ReferenceEquals(_source, source)
                || owner._originalAddresses is null
                || !owner._originalAddresses.TryGetValue(source, out var held)
                || !ReferenceEquals(held, Address))
            {
                throw new InvalidOperationException(
                    "The creation address belongs to another actual protected addition.");
            }

            owner.Validate();
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal sealed record OriginalAddress(
        MySqlGraphMutationTable Table,
        IReadOnlyDictionary<IProperty, object?> Forward,
        IReadOnlyDictionary<IProperty, object?>? Reverse,
        MySqlGraphNativeProtectionRead.Prefix? Native
    );

    private sealed class NativeRow
        : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        private readonly MySqlGraphMutationTable _table;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;

        private bool _disposed;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public NativeRow(
            MySqlGraphMutationTable table,
            object?[] values,
            GraphExecutionScope execution
        )
        {
            _table = table;
            _values = values;
            _execution = execution;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_values);
            _execution.Release(1);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? Value(
            string name
        ) => _values[Array.IndexOf(_table.Properties, _table.Property(name))];

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal Dictionary<IProperty, object?> Snapshot()
        {
            var result = new Dictionary<IProperty, object?>(_table.Properties.Length);

            for (var index = 0; index < _table.Properties.Length; index++)
            {
                var property = _table.Properties[index];
                result.Add(
                    property,
                    property
                        .GetKeyValueComparer()
                        .Snapshot(_values[index]));
            }

            return result;
        }
    }
}
