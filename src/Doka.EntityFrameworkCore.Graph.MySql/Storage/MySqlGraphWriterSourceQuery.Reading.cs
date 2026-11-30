namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads bounded current scalar pages while retaining the original cursor and loan ownership.</summary>
internal static partial class MySqlGraphWriterSourceQuery
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    internal sealed partial class BoundRoot
    {
        /// <summary>Reads direct model values and finite raw origins from the same genuine native row owner.</summary>
        /// <remarks>The final cell is the actual native row ordinal, outside the mapped property list.</remarks>
        internal async ValueTask<MySqlGraphRows<object?[]>?> ReadAsync(
            GraphExecutionScope execution,
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);

            if (!execution.SharesExecution(_frame.Execution))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer root belongs to a different logical execution.");
            }

            MySqlGraphRows<object?[]>? batch = null;
            MySqlGraphDirectQuery? direct = null;
            MySqlGraphOrdinarySourceRead.Page? native = null;
            MySqlGraphMutationScope.NativeObservation? processing = null;

            try
            {
                GraphReadCleanup.Throw(ReleaseReadPage());
                _frame.Validate(cancellationToken);
                _sourceRead?.ValidateCurrent(_frame, _source);
                _canonical?.ValidateCurrent(_frame, _source);
                _hostRange?.ValidateCurrent(_frame, _source);
                _dependency.RequireCurrent(_frame, _definition);

                if (_ended)
                {
                    return null;
                }

                var facts = await _frame
                    .GetRuntimeFactsAsync(cancellationToken)
                    .ConfigureAwait(false);

                await facts
                    .EnsureTransactionalAsync(
                        _frame.Lease,
                        execution,
                        _entities,
                        cancellationToken)
                    .ConfigureAwait(false);

                await EnsureLocatorAsync(cancellationToken)
                    .ConfigureAwait(false);

                var readMaximum = ReserveReadMaximum(execution, maximum);

                // WHY: Model slots keep their original provider reader semantics. Only the
                // separate finite raw-origin slots use fixed CAST/CONCAT wire representations.
                direct = MySqlGraphDirectQuery.CreateJointCurrent(
                    CurrentView.ForCursor(this),
                    _properties,
                    _rawProperties,
                    readMaximum);

                native = await MySqlGraphOrdinarySourceRead
                    .OpenAsync(direct, cancellationToken)
                    .ConfigureAwait(false);

                var prepared = direct;
                direct = null;
                GraphReadCleanup.Throw(CaptureCleanup(prepared, null));
                _frame.Validate(cancellationToken);

                _canonical?.ValidateCurrent(_frame, _source);
                _hostRange?.ValidateCurrent(_frame, _source);

                if (native is null)
                {
                    _ended = true;
                    ReleasePosition();

                    return null;
                }

                processing = _frame.BeginNativeScalarObservation(cancellationToken);
                native.RequireCurrent(_frame, _source);
                batch = native.TakeModelRows();

                RequireModelPage(batch, native);

                _after ??= NativePosition.Capture(_frame, _source, _locator, native);
                _after.MoveAfter(native);
                _dependency.RequireCurrent(_frame, _definition);
                _canonical?.ValidateCurrent(_frame, _source);
                _hostRange?.ValidateCurrent(_frame, _source);
                _nativePage = native;
                _pageRows = batch;
                native = null;
                processing.Value.Dispose();
                processing = null;

                return batch;
            }
            catch (Exception primary)
            {
                var failure = CaptureCleanup(direct, primary);
                failure = CaptureCleanup(batch, failure);
                failure = CaptureCleanup(native, failure);
                failure = ReleaseReadPage(failure);
                _ended = true;

                try
                {
                    ReleasePosition();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
                }

                processing?.Dispose();
                GraphReadCleanup.Throw(failure);

                throw;
            }
        }

        /// <summary>Reserves cursor ownership separately from the native query and row loan.</summary>
        private int ReserveReadMaximum(
            GraphExecutionScope execution,
            int maximum
        )
        {
            var readMaximum = maximum;

            if (!_positionReserved)
            {
                if (execution.RemainingRetainedRecords is < 3)
                {
                    // WHY: An empty native proof needs no fabricated cursor. A nonempty
                    // page still uses exactly cursor + joint container + one logical row.
                    readMaximum = 0;
                }
                else
                {
                    execution.Retain(1);
                    _positionReserved = true;
                }
            }

            return readMaximum;
        }

        /// <summary>Checks the bounded joint model page before transferring any row or native owner.</summary>
        private void RequireModelPage(
            MySqlGraphRows<object?[]> batch,

            // WHY: The joint native page must match the bounded model page.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            MySqlGraphOrdinarySourceRead.Page native
        )
        {
            if (batch.Count == 0
                || batch.Count != native.Count
                || !_positionReserved)
            {
                throw Invariant("The joint native source page has no actual bounded model row or cursor.");
            }

            for (var index = 0; index < batch.Count; index++)
            {
                var actual = batch[index];

                if (actual.Length != _properties.Length + 1
                    || actual[^1] is not int sequence
                    || sequence != index)
                {
                    throw Invariant("The joint model view changed its actual native row ordinal.");
                }
            }
        }

        private async ValueTask EnsureLocatorAsync(
            CancellationToken cancellationToken
        )
        {
            if (_owner is not null)
            {
                await _owner
                    .EnsureSourceLocatorAsync(_source, cancellationToken)
                    .ConfigureAwait(false);

                await _owner
                    .EnsureSourceReadBasisAsync(_source, cancellationToken)
                    .ConfigureAwait(false);

                _sourceLocator = _owner.RequireSourceLocator(_source);
                _scopePrefix ??= _owner.TryRequireSourceScope(_source);
            }

            if (_pointPrefix is null
                && ((_scopePrefix is null
                        && (_address.Length != 0 || _source.GraphKey?.Properties.Count > 0))
                    || (_sourceLocator is null && !_frame.Boundary.HasQualifiedRollbackMarker)))
            {
                var (values, comparisons) = NativePoint();
                var acquired = await MySqlGraphWriteProtection
                    .AcquireCurrentLocatorAsync(
                        _frame,
                        _table,
                        values,
                        _locking,
                        comparisons,
                        cancellationToken)
                    .ConfigureAwait(false);

                _sourceLocator = acquired.Locator;
                _pointPrefix = acquired.Prefix;
            }
            else if (_sourceLocator is null)
            {
                if (_pointPrefix is not null)
                {
                    throw Invariant("The native source address lost its matching locator acquisition.");
                }

                _sourceLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        _frame,
                        _table,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            _scopePrefix?.RequireCurrent(_frame, _table);
            _pointPrefix?.RequireCurrent(_frame, _table);

            if (_scopePrefix is not null
                && _pointPrefix is null
                && _address.Length != 0
                && !_scopeAddressPrepared)
            {
                PrepareScopedAddress();
            }

            var locator = _sourceLocator
                ?? throw Invariant("The current source has no actual complete-primary certificate.");

            locator.RequireCurrent(_frame, _table);

            if (_owner is null
                && _sourceColumns is null)
            {
                var binding = _owner?.Binding ?? _sourceRead?.Binding ?? _frame.Binding;
                _sourceColumns = await MySqlGraphPhysicalReadBasis
                    .ReadSourceColumnsAsync(
                        _frame,
                        binding,
                        _source,
                        locator,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            RequireSourceBasis();
        }

        /// <summary>Normalizes the held scoped address once through the actual native parameter mapping.</summary>
        private void PrepareScopedAddress()
        {
            // WHY: The completed owner scope protects the entire range. Its narrower current
            // predicate still needs every address role. Reuse the owned operand array so preparation
            // retains neither a second tuple nor per-coordinate containers.
            using var binding = _frame.Lease.Connection.DbConnection.CreateCommand();

            for (var index = 0; index < _address.Length; index++)
            {
                var property = _address[index];
                object? input = null;

                if (_values[index] is { } value)
                {
                    var parameter = new MySqlGraphParameter(
                        "address" + index.ToString(CultureInfo.InvariantCulture),
                        property.GetRelationalTypeMapping(),
                        value,
                        property.IsNullable);

                    var native = MySqlGraphCommand.BindNativeParameter(binding, parameter) as MySqlParameter
                        ?? throw Invariant("A scoped address requires its actual prepared native input.");

                    input = MySqlGraphNativeParameter
                        .CaptureNative(native)
                        .RetainInputValue();
                }

                _values[index] = input;
            }

            _scopeAddressPrepared = true;
        }

        private void RequireSourceBasis() => _ = SourceColumns;

        private (Dictionary<IProperty, object?> Values,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> Comparisons) NativePoint()
        {
            var values = _scopePrefix is { } scoped
                ? new Dictionary<IProperty, object?>(scoped.BindValues(_frame, _table))
                : new Dictionary<IProperty, object?>();

            List<MySqlGraphNativeProtectionRead.Comparison> comparisons = [];

            if (_scopePrefix is null
                && _source.GraphKey is { } graph)
            {
                var parts = _graphKey.Split(graph);

                // WHY: Bind physical graph components in canonical component order before creating the native point
                // range.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < graph.Components.Count; index++)
                {
                    var component = graph.Components[index];

                    if (component.Property is { } property)
                    {
                        Add(property.Metadata, parts[component.Index]);
                    }
                }
            }

            for (var index = 0; index < _address.Length; index++)
            {
                Add(_address[index], _values[index]);
            }

            return (values, comparisons);

            void Add(
                IProperty property,
                object? value
            )
            {
                if (!values.TryAdd(property, value))
                {
                    // WHY: The actual column, including its collation, compares repeated graph
                    // and address roles. The first real point remains scoped; logical SQL keeps both ANDs.
                    comparisons.Add(new MySqlGraphNativeProtectionRead.Comparison(property, property, value));
                }
            }
        }

        /// <summary>Borrows the genuine native owner without transferring its current model page.</summary>
        internal MySqlGraphOrdinarySourceRead.Page BorrowNativePage(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphRows<object?[]> rows
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(rows, _pageRows))
            {
                throw Invariant("The model view does not belong to this actual native source page.");
            }

            var native = _nativePage ?? throw Invariant("The actual native source page is absent.");
            native.RequireCurrent(_frame, _source);

            return native;
        }

        /// <summary>Transfers only the genuine native owner behind this exact returned joint model view.</summary>
        internal MySqlGraphOrdinarySourceRead.Page TakeNativePage(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphRows<object?[]> rows
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(rows, _pageRows))
            {
                throw Invariant("The model view does not belong to this actual native source page.");
            }

            var native = _nativePage ?? throw Invariant("The actual native source page is absent.");
            native.RequireCurrent(_frame, _source);
            _nativePage = null;
            _pageRows = null;

            return native;
        }

        /// <summary>Releases the untransferred joint owner, preserving an earlier failure.</summary>
        internal Exception? ReleaseReadPage(
            Exception? failure = null
        )
        {
            var native = _nativePage;
            _nativePage = null;
            _pageRows = null;

            return CaptureCleanup(native, failure);
        }

        private Exception? CaptureCleanup(
            IDisposable? owner,
            Exception? failure
        )
        {
            var cleanup = GraphReadCleanup.Capture(owner, null);

            return cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
        }

        private void ReleasePosition()
        {
            _after?.Dispose();
            _after = null;

            if (_positionReserved)
            {
                _positionReserved = false;
                _frame.Execution.Release(1);
            }
        }

        /// <summary>Owns detached native coordinates under the root's one retained cursor reservation.</summary>
        private sealed class NativePosition : IReadOnlyList<object?>, IDisposable
        {
            private readonly MySqlGraphMutationScope _frame;
            private readonly MySqlGraphPhysicalSource.ProviderOperand?[] _operands;
            private readonly IProperty[] _properties;
            private readonly GraphSourceDescriptor _source;
            private bool _disposed;

            private NativePosition(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator
            )
            {
                _frame = frame;
                _source = source;

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                _properties = locator.ToArray();
                _operands = new MySqlGraphPhysicalSource.ProviderOperand[locator.Count];
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Array.Clear(_operands);
            }

            public int Count => _properties.Length;

            public object this[
                int index
            ] => _operands[index]
                ?? throw Invariant("The native source cursor has no completed observed coordinate.");

            public IEnumerator<object?> GetEnumerator()
            {
                for (var index = 0; index < Count; index++)
                {
                    yield return this[index];
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            internal static NativePosition Capture(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator,
                MySqlGraphOrdinarySourceRead.Page page
            )
            {
                page.RequireCurrent(frame, source);

                return new NativePosition(frame, source, locator);
            }

            internal void MoveAfter(
                MySqlGraphOrdinarySourceRead.Page page
            )
            {
                RequireCurrent(_frame, _source, _properties);
                page.RequireCurrent(_frame, _source);

                if (page.Count == 0)
                {
                    throw Invariant("A native source cursor requires an actual final page row.");
                }

                for (var index = 0; index < _properties.Length; index++)
                {
                    _operands[index] = page
                        .ProviderOperand(page.Count - 1, _properties[index])
                        .Snapshot(_frame);
                }
            }

            internal void RequireCurrent(
                MySqlGraphMutationScope frame,

                // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator
            )
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!ReferenceEquals(frame, _frame)
                    || !ReferenceEquals(source, _source)
                    || locator.Count != _properties.Length)
                {
                    throw Invariant("The native source cursor belongs to another actual frame or source.");
                }

                frame.Validate(frame.Execution.CancellationToken);

                for (var index = 0; index < locator.Count; index++)
                {
                    if (!ReferenceEquals(locator[index], _properties[index]))
                    {
                        throw Invariant("The native source cursor lost its complete actual locator.");
                    }

                    _operands[index]
                        ?.RequireCurrent(frame);
                }
            }
        }
    }
}
