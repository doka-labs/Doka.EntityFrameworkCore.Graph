namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds the actual native source owner and freezes its mapped projection and address operands.</summary>
internal static partial class MySqlGraphWriterSourceQuery
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns query/position state and scalar batches while borrowing the existing frame.</summary>
    internal sealed partial class BoundRoot : IDisposable
    {
        private readonly IProperty[] _address;
        private readonly MySqlGraphWriteProtection.CanonicalPrincipalRead? _canonical;
        private readonly GraphModelDescriptor _definition;
        private readonly MySqlGraphNativeReadDependency _dependency;
        private readonly IEntityType[] _entities;
        private readonly MySqlGraphFeatureProtection.Protection? _features;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphInstanceKey _graphKey;
        private readonly MySqlGraphWriteProtection.HostRangeRead? _hostRange;
        private readonly (int Input, IProperty Property)[]? _inputUses;
        private readonly MySqlGraphNativeReadDependency.RowInputs? _inputs;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly MySqlGraphWriterLock _locking;
        private readonly MySqlGraphWriteProtection? _owner;
        private readonly LambdaExpression? _participation;
        private readonly IProperty[] _physicalProperties;
        private readonly IProperty[] _properties;
        private readonly IProperty[] _rawProperties;
        private readonly GraphSourceDescriptor _source;
        private readonly MySqlGraphNativeProofGuard.SourceRead? _sourceRead;
        private readonly MySqlGraphMutationTable _table;
        private readonly object?[] _values;
        private NativePosition? _after;
        private bool _disposed;
        private bool _ended;
        private MySqlGraphOrdinarySourceRead.Page? _nativePage;
        private MySqlGraphRows<object?[]>? _pageRows;
        private MySqlGraphNativeProtectionRead.Prefix? _pointPrefix;
        private bool _positionReserved;
        private bool _scopeAddressPrepared;
        private MySqlGraphNativeProtectionRead.Prefix? _scopePrefix;
        private MySqlGraphNativeColumnFacts.ProtectedColumns? _sourceColumns;
        private MySqlGraphNativeLocator? _sourceLocator;

        private BoundRoot(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            GraphInstanceKey graphKey,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProofGuard.SourceRead? sourceRead = null,
            MySqlGraphFeatureProtection.Protection? features = null,
            MySqlGraphWriteProtection? owner = null,
            LambdaExpression? participation = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphWriteProtection.CanonicalPrincipalRead? canonical = null,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null,
            MySqlGraphWriteProtection.HostRangeRead? hostRange = null
        )
        {
            ValidateRequest(
                frame,
                source,
                graphKey,
                locking,
                owner,
                sourceRead,
                canonical,
                hostRange);

            _frame = frame;
            _sourceRead = sourceRead;
            _features = features;
            _owner = owner ?? sourceRead?.Owner;
            _canonical = canonical;
            _hostRange = hostRange;
            _participation = participation;
            ValidateOperands(
                frame,
                source,
                graphKey,
                owner,
                sourceRead,
                features,
                participation);

            _source = source;
            _graphKey = graphKey;
            _table = new MySqlGraphMutationTable(
                source.Metadata,
                frame.Lease.Context.GetService<ISqlGenerationHelper>());

            nativeAddress?.RequireCurrent(frame, _table);
            _pointPrefix = nativeAddress;
            _scopePrefix = _owner?.TryRequireSourceScope(source);
            _physicalProperties = _table.Properties;
            _entities = [source.Metadata];
            _locator = MySqlGraphSourceQuery.Locator(source);

            _properties = SelectProperties(selected, _physicalProperties, _locator);

            Properties = Array.AsReadOnly(_properties);
            _definition = _owner?.Binding.Descriptor ?? sourceRead?.Binding.Descriptor ?? frame.Binding.Descriptor;
            dependency.RequireCurrent(frame, _definition);
            _dependency = dependency;

            _inputUses = FreezeInputUses(frame, inputs, uses);
            _inputs = inputs;

            _rawProperties = RawProperties(frame, source);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _address = address.ToArray();
            _values = new object?[values.Count];
            _locking = locking;

            CaptureAddressValues(address, values);

            RequireCompleteAddress(source, address, hostRange);
        }

        /// <summary>Gets mapped scalar columns preceding a returned page array's operational ordinal.</summary>
        internal IReadOnlyList<IProperty> Properties { get; }

        /// <summary>Borrows the published origin relation and its complete recursive lifetime.</summary>
        internal MySqlGraphNativeReadDependency Dependency
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _dependency.RequireCurrent(_frame, _definition);

                return _dependency;
            }
        }

        /// <summary>Releases the retained cursor without changing Host locks or transaction ownership.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _sourceLocator = null;
            _scopePrefix = null;
            _pointPrefix = null;
            _scopeAddressPrepared = false;
            var failure = ReleaseReadPage();
            var sourceColumns = _sourceColumns;
            _sourceColumns = null;
            failure = CaptureCleanup(sourceColumns, failure);

            try
            {
                ReleasePosition();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
            }

            Array.Clear(_values);
            GraphReadCleanup.Throw(failure);
        }

        private static void ValidateRequest(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            GraphInstanceKey graphKey,

            // WHY: A bound root read admits only the share and update writer locks.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            MySqlGraphWriterLock locking,
            MySqlGraphWriteProtection? owner,
            MySqlGraphNativeProofGuard.SourceRead? sourceRead,
            MySqlGraphWriteProtection.CanonicalPrincipalRead? canonical,
            MySqlGraphWriteProtection.HostRangeRead? hostRange
        )
        {
            if (locking is not (MySqlGraphWriterLock.Share or MySqlGraphWriterLock.Update))
            {
                throw new ArgumentOutOfRangeException(nameof(locking));
            }

            RequireSourceShape(frame, source, owner, sourceRead, canonical);

            frame.Validate(frame.Execution.CancellationToken);
            hostRange?.ValidateCurrent(frame, source);

            if (!ReferenceEquals(source.Metadata.Model, frame.Lease.Context.Model))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer source belongs to a different actual host model.");
            }

            if (source.GraphKey is { } graph
                && !graph.CanonicalType.IsInstanceOfType(graphKey.UntypedValue))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer scope does not match its complete declared canonical key type.");
            }
        }

        private void ValidateOperands(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            GraphInstanceKey graphKey,
            MySqlGraphWriteProtection? owner,
            MySqlGraphNativeProofGuard.SourceRead? sourceRead,
            MySqlGraphFeatureProtection.Protection? features,
            LambdaExpression? participation
        )
        {
            _owner?.ValidateSourceOperand(frame);

            if (sourceRead is not null
                && _owner is not null)
            {
                sourceRead.ValidateOwner(_owner);
            }

            if (participation is not null
                && (participation.ReturnType != typeof(bool)
                    || participation.Parameters.Count != 1
                    || participation.Parameters[0].Type != source.Metadata.ClrType))
            {
                throw Unsupported("Feature participation requires its exact mapped row and Boolean expression.");
            }

            if (features is not null)
            {
                var actual = owner ?? throw Unsupported("A feature root requires its actual maintenance owner.");
                features.RequireCurrent(frame, actual.Binding, source, graphKey);

                if (GraphSourceScope.IsAuxiliary(source.Kind)
                    && participation is null)
                {
                    throw Unsupported("An auxiliary feature root requires complete declared owner participation.");
                }
            }
        }

        private (int Input, IProperty Property)[]? FreezeInputUses(
            MySqlGraphMutationScope frame,
            MySqlGraphNativeReadDependency.RowInputs? inputs,
            IReadOnlyList<(int Input, IProperty Property)>? uses
        )
        {
            if (inputs is null != uses is null)
            {
                throw Unsupported("Current input predicates require both the actual row and its declared uses.");
            }

            if (inputs is not null
                && uses is not null)
            {
                inputs.RequireCurrent(frame, _definition);

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                var frozen = uses.ToArray();

                // WHY: Validate each frozen input-use ordinal and mapped property before native query composition can
                // consume it.
                // ReSharper disable once LoopCanBeConvertedToQuery
                foreach (var use in frozen)
                {
                    if (use.Input < 0
                        || use.Input >= inputs.Count
                        || !_physicalProperties.Contains(use.Property))
                    {
                        throw Unsupported(
                            "A current input use must name its actual row operand and mapped source column.");
                    }
                }

                return frozen;
            }

            return null;
        }

        private IProperty[] RawProperties(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            // WHY: Model payloads remain typed EF projections. Only the actual finite native
            // locator/proof-origin fields have query-only carriers and become raw page operands.
            var direct = source.Kind is GraphSourceKind.Edge
                && MySqlGraphMutationGroup.Find(frame.Binding) is { CaptureDirect: true } group
                && ReferenceEquals(group.Scope.Binding.Descriptor, _definition);

            return (direct
                    ? GraphWorksetDescriptor.NativeReadFields(_definition, source)
                    : GraphWorksetDescriptor.AddressFields(_definition, source))
                .Where(field => _properties.Contains(field.Origin))
                .Select(field => field.Origin)
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private void RequireCompleteAddress(
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> address,
            MySqlGraphWriteProtection.HostRangeRead? hostRange
        )
        {
            var complete = _scopePrefix is not null && source.GraphKey is { } scope
                ? address
                    .Concat(scope.Properties.Select(property => property.Metadata))
                    .Distinct()
                    .ToArray()
                : address;

            if (hostRange is null
                && address.Count != 0
                && !CompleteAddress(source, complete, _locator))
            {
                throw Unsupported("A writer point root requires its complete physical or declared logical identity.");
            }
        }
    }
}
