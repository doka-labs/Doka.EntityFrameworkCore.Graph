namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads bounded current scalar pages while retaining the original cursor and loan ownership.</summary>
internal static partial class MySqlGraphWriterSourceQuery
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
            RequireReadable(execution, maximum);

            MySqlGraphRows<object?[]>? batch = null;
            MySqlGraphDirectQuery? direct = null;
            MySqlGraphOrdinarySourceRead.Page? native = null;
            MySqlGraphMutationScope.NativeObservation? processing = null;

            try
            {
                GraphReadCleanup.Throw(ReleaseReadPage());
                ValidateSources(cancellationToken);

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
                var failure = EndRead(direct, batch, native, primary);
                processing?.Dispose();
                GraphReadCleanup.Throw(failure);

                throw;
            }
        }

        private void RequireReadable(
            GraphExecutionScope execution,

            // WHY: Every read of the writer root requires a positive page bound.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            int maximum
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
        }

        private void ValidateSources(
            CancellationToken cancellationToken
        )
        {
            _frame.Validate(cancellationToken);
            _sourceRead?.ValidateCurrent(_frame, _source);
            _canonical?.ValidateCurrent(_frame, _source);
            _hostRange?.ValidateCurrent(_frame, _source);
            _dependency.RequireCurrent(_frame, _definition);
        }

        /// <summary>Releases every read owner and the cursor position after a failed read.</summary>
        private Exception? EndRead(
            MySqlGraphDirectQuery? direct,
            MySqlGraphRows<object?[]>? batch,
            MySqlGraphOrdinarySourceRead.Page? native,
            Exception primary
        )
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

            return failure;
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

        private void RequireSourceBasis() => _ = SourceColumns;
    }
}
