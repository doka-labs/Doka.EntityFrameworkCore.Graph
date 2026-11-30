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

            _frame = frame;
            _sourceRead = sourceRead;
            _features = features;
            _owner = owner ?? sourceRead?.Owner;
            _canonical = canonical;
            _hostRange = hostRange;
            _participation = participation;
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

            if (inputs is null != uses is null)
            {
                throw Unsupported("Current input predicates require both the actual row and its declared uses.");
            }

            if (inputs is not null
                && uses is not null)
            {
                inputs.RequireCurrent(frame, _definition);
                _inputs = inputs;

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                _inputUses = uses.ToArray();

                // WHY: Validate each frozen input-use ordinal and mapped property before native query composition can
                // consume it.
                // ReSharper disable once LoopCanBeConvertedToQuery
                foreach (var use in _inputUses)
                {
                    if (use.Input < 0
                        || use.Input >= inputs.Count
                        || !_physicalProperties.Contains(use.Property))
                    {
                        throw Unsupported(
                            "A current input use must name its actual row operand and mapped source column.");
                    }
                }
            }

            // WHY: Model payloads remain typed EF projections. Only the actual finite native
            // locator/proof-origin fields have query-only carriers and become raw page operands.
            var direct = source.Kind is GraphSourceKind.Edge
                && MySqlGraphMutationGroup.Find(frame.Binding) is { CaptureDirect: true } group
                && ReferenceEquals(group.Scope.Binding.Descriptor, _definition);

            _rawProperties = (direct
                    ? GraphWorksetDescriptor.NativeReadFields(_definition, source)
                    : GraphWorksetDescriptor.AddressFields(_definition, source))
                .Where(field => _properties.Contains(field.Origin))
                .Select(field => field.Origin)
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _address = address.ToArray();
            _values = new object?[values.Count];
            _locking = locking;

            CaptureAddressValues(address, values);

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

        /// <summary>Borrows the one post-MDL witness acquired for this root's exact finite source columns.</summary>
        private MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_owner is { } owner)
                {
                    return owner.RequireSourceColumns(_source);
                }

                var binding = _sourceRead?.Binding ?? _frame.Binding;
                var selected = MySqlGraphPhysicalReadBasis.RequiredColumns(binding, _source);

                if (selected.Count == 0)
                {
                    return null;
                }

                var locator = _sourceLocator
                    ?? throw Invariant("Prepare this source's complete locator before borrowing its native columns.");

                locator.RequireCurrent(_frame, _source.Metadata);
                var columns = _sourceColumns
                    ?? throw Invariant("Prepare this source's native columns before composing its query.");

                columns.RequireCurrent(_frame);

                foreach (var property in selected)
                {
                    _ = columns.RequireSource(_frame, _definition, _source, property);
                }

                return columns;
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

        /// <summary>Checks the exact source authority without granting current read or lock permission.</summary>
        private static void RequireSourceShape(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection? owner,
            MySqlGraphNativeProofGuard.SourceRead? sourceRead,
            MySqlGraphWriteProtection.CanonicalPrincipalRead? canonical
        )
        {
            if (canonical is not null)
            {
                canonical.ValidateCurrent(frame, source);
                _ = InspectCanonicalShape(canonical.Binding, source);
            }
            else if (owner?.Initialization is { } initialization)
            {
                initialization.RequireCurrent(frame, owner.Binding);
                _ = InspectShape(owner.Binding, source);
            }
            else if (sourceRead is null)
            {
                ValidateShape(source);
            }
            else
            {
                _ = InspectShape(sourceRead.Binding, source);
                sourceRead.ValidateCurrent(frame, source);
            }
        }

        /// <summary>Chooses client scalars while preserving the complete physical locator for native seeking.</summary>
        private static IProperty[] SelectProperties(
            IReadOnlyList<IProperty>? selected,
            IProperty[] physicalProperties,
            IReadOnlyList<IProperty> locator
        )
        {
            if (selected is null)
            {
                return physicalProperties;
            }

            if (selected.Any(property => !physicalProperties.Contains(property)))
            {
                throw Unsupported("A narrow writer projection requires actual mapped properties of its source.");
            }

            // WHY: EF retains its complete physical filter root; only the outer client projection is narrow.
            return selected
                .Concat(locator)
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Freezes typed address operands before any asynchronous read or native lock acquisition.</summary>
        private void CaptureAddressValues(
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values
        )
        {
            for (var index = 0; index < address.Count; index++)
            {
                if (!_physicalProperties.Contains(address[index]))
                {
                    throw Unsupported("A writer address is not a scalar property of its actual physical source.");
                }

                if (values[index] is null
                    && !address[index].IsNullable)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A required writer address coordinate cannot be null.");
                }

                _values[index] = address[index]
                    .GetKeyValueComparer()
                    .Snapshot(values[index]);
            }
        }

        /// <summary>Creates a validated borrower of the existing logical frame and physical source.</summary>
        internal static BoundRoot Create(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            GraphInstanceKey graphKey,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null
        ) => new(
            frame,
            source,
            graphKey,
            address,
            values,
            locking,
            selected);

        /// <summary>Retains only the actual operation owner selected before its source acquisition.</summary>
        internal static BoundRoot CreateOwned(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            owner.ValidateSourceOperand(owner.Frame);

            return new BoundRoot(
                owner.Frame,
                source,
                owner.GraphKey,
                address,
                values,
                locking,
                selected,
                owner: owner,
                nativeAddress: nativeAddress);
        }

        /// <summary>Derives a range only from the actual qualified Host purpose and its native operand.</summary>
        internal static BoundRoot CreateHostRange(
            MySqlGraphWriteProtection.HostRangeRead purpose
        )
        {
            var owner = purpose.Owner;
            purpose.ValidateCurrent(owner.Frame, purpose.Source);

            return new BoundRoot(
                owner.Frame,
                purpose.Source,
                owner.GraphKey,
                purpose.Properties,
                purpose.Values,
                MySqlGraphWriterLock.Share,
                sourceRead: purpose.Read,
                owner: owner,
                nativeAddress: purpose.NativeAddress,
                hostRange: purpose);
        }

        internal static BoundRoot CreateCanonicalPrincipal(
            MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null
        )
        {
            purpose.ValidateOwner(purpose.Owner);

            return new BoundRoot(
                purpose.Frame,
                purpose.Source,
                purpose.GraphOperand,
                [],
                [],
                MySqlGraphWriterLock.Share,
                selected,
                owner: purpose.Owner,
                participation: participation,
                dependency: dependency,
                canonical: purpose,
                inputs: inputs,
                uses: uses);
        }

        /// <summary>
        /// Derives frame, source and the one borrowed operand only from the actual source capability.
        /// </summary>
        internal static BoundRoot Create(
            MySqlGraphNativeProofGuard.SourceRead read,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            ArgumentNullException.ThrowIfNull(read);
            read.ValidateCurrent(read.Frame, read.Source);

            return new BoundRoot(
                read.Frame,
                read.Source,
                read.GraphOperand,
                address,
                values,
                locking,
                selected,
                read,
                nativeAddress: nativeAddress);
        }

        /// <summary>Derives feature scope and native closure only from the original maintenance owner.</summary>
        internal static BoundRoot CreateFeature(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphFeatureProtection.Protection physical,
            MySqlGraphNativeProofGuard.SourceRead? read,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        ) => new(
            owner.Frame,
            source,
            owner.GraphKey,
            [],
            [],
            MySqlGraphWriterLock.Share,
            selected,
            read,
            physical,
            owner: owner,
            participation: participation,
            dependency: dependency,
            inputs: inputs,
            uses: uses,
            nativeAddress: nativeAddress);

        /// <summary>Reuses actual complete structural maintenance barriers and selected source admission.</summary>
        internal static BoundRoot CreateMaintenance(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeProofGuard.SourceRead? read,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null
        )
        {
            var owner = scope.Protection;

            if (GraphSourceScope.IsAuxiliary(source.Kind))
            {
                throw Unsupported("An auxiliary source requires its complete physical owner closure.");
            }

            read?.ValidateOwner(owner);

            return new BoundRoot(
                owner.Frame,
                source,
                owner.GraphKey,
                [],
                [],
                MySqlGraphWriterLock.Share,
                selected,
                read,
                owner: owner,
                participation: participation,
                dependency: dependency,
                inputs: inputs,
                uses: uses);
        }

        /// <summary>
        /// Validates the original live frame/source and borrowed operation operand before dependent use.
        /// </summary>
        /// <remarks>This checks internal provenance, not public key equality or arbitrary array authenticity.</remarks>
        internal void ValidateOwner(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            GraphInstanceKey graphOperand,

            // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphWriteProtection? owner = null
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(_frame, frame)
                || !ReferenceEquals(_source, source)
                || !ReferenceEquals(_graphKey, graphOperand))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer root does not belong to this actual frame, source and borrowed scope operand.");
            }

            if (_sourceRead is not null)
            {
                _sourceRead.ValidateOwner(
                    owner
                    ?? throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A protected source root requires its actual operation owner."));
            }

            if (_canonical is { } canonical)
            {
                canonical.ValidateOwner(
                    owner
                    ?? throw Invariant("The canonical principal root requires its original operation owner."));
            }

            _frame.Validate(_frame.Execution.CancellationToken);
        }

        /// <summary>Requires the exact canonical purpose used by this private native-root constructor.</summary>
        internal void RequireCanonicalPurpose(
            MySqlGraphWriteProtection.CanonicalPrincipalRead purpose
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(_canonical, purpose))
            {
                throw Invariant("The native root was not constructed for this actual canonical principal purpose.");
            }

            purpose.ValidateOwner(_owner ?? throw Invariant("The canonical root has no actual native owner."));
        }

        /// <summary>Reads one mapped value without materializing or retaining the corresponding host entity.</summary>
        internal object? Value(
            object?[] row,
            IProperty property
        )
        {
            var index = Array.IndexOf(_properties, property);

            if (index < 0
                || (row.Length != _properties.Length
                    && (row.Length != _properties.Length + 1 || row[^1] is not int)))
            {
                throw new ArgumentException("The scalar row or property does not belong to this writer root.");
            }

            return row[index];
        }

        /// <summary>Reconstructs direct coordinates using the existing component facts, including literals.</summary>
        internal object?[] Components(
            GraphKeyDescriptor key,
            object?[] row
        )
        {
            if (key.BindingKind is not GraphEndpointBindingKind.Direct)
            {
                throw Unsupported("Joined canonical endpoints require their separately protected principal row.");
            }

            var values = new object?[key.Components.Count];

            for (var index = 0; index < values.Length; index++)
            {
                var component = key.Components[index];
                values[index] = component.Property is { } property
                    ? Value(row, property.Metadata)
                    : component.Literal!.Value;
            }

            return values;
        }
    }
}
