namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphOrdinarySourceRead
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    internal sealed partial class Page
    {
        /// <summary>Requires the closed reader and current epoch; releases the page and rethrows on failure.</summary>
        private static void FinishRead(
            MySqlGraphDirectQuery query,
            MySqlGraphMutationScope.NativeObservation? loan,
            MySqlDataReader? original,
            Page? page,
            Exception? failure,
            CancellationToken cancellationToken
        )
        {
            var frame = query.Frame;

            if (failure is null
                && original is { IsClosed: false })
            {
                failure = Unqualified("The ordinary source cleanup did not close its original native reader.");
            }

            var queryCleanup = GraphReadCleanup.Capture(query, null);

            if (queryCleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, queryCleanup);
            }

            if (failure is null)
            {
                try
                {
                    loan
                        .GetValueOrDefault()
                        .RequireScalarCurrent(frame, cancellationToken);

                    query.RequireDependency();
                    query.RequireSourceColumns();
                }
                catch (Exception validation)
                {
                    failure = validation;
                }
            }

            if (failure is not null)
            {
                var cleanup = GraphReadCleanup.Capture(page, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
                }

                GraphReadCleanup.Throw(failure);
            }
        }

        internal static async ValueTask<Page?> ReadAsync(
            MySqlGraphDirectQuery query,
            CancellationToken cancellationToken
        )
        {
            var frame = query.Frame;
            MySqlGraphMutationScope.NativeObservation? loan = null;
            ConcurrencyDetectorCriticalSectionDisposer? concurrency = null;
            RelationalDataReader? reader = null;
            MySqlDataReader? original = null;
            Page? page = null;
            Exception? failure = null;

            try
            {
                try
                {
                    loan = frame.BeginNativeScalarObservation(cancellationToken);
                    concurrency = EnterConcurrency(frame);
                    var dispatched = await MySqlGraphCommand
                        .ReadOrdinarySourceAsync(query, cancellationToken)
                        .ConfigureAwait(false);

                    reader = dispatched.Reader;
                    query.RequireDependency();
                    query.RequireSourceColumns();
                    var native = dispatched.NativeReader
                        ?? throw Unqualified(
                            "The ordinary source requires its genuine original native reader.");

                    original = native;
                    ValidateLayout(query, native);
                    loan
                        .GetValueOrDefault()
                        .RequireScalarCurrent(frame, cancellationToken);

                    while (await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        loan
                            .GetValueOrDefault()
                            .RequireScalarCurrent(frame, cancellationToken);

                        AcquireRow(query);
                        page ??= CreatePage(query);
                        page.Add(native);
                    }

                    if (await native
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Unqualified("The closed ordinary source returned an additional native result.");
                    }

                    query.RequireDependency();
                    query.RequireSourceColumns();
                    loan
                        .GetValueOrDefault()
                        .RequireScalarCurrent(frame, cancellationToken);
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                failure = await MySqlGraphMutationCleanup
                    .DisposeAsync(frame.Boundary, reader, failure)
                    .ConfigureAwait(false);

                FinishRead(query, loan, original, page, failure, cancellationToken);

                return page;
            }
            finally
            {
                concurrency?.Dispose();
                loan?.Dispose();
            }
        }

        /// <summary>Requires the actual source, frame and native epoch that produced this undisposed page.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(source, Source))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The ordinary native page belongs to another actual frame or source.");
            }

            frame.Validate(CancellationToken.None);
            _dependency.RequireCurrent();
            SourceColumns?.RequireCurrent(frame);
            CurrentView?.RequireCurrent(frame, _definition, source);

            if (ObservedRelation is { } relation
                && StageDomains is { } domains)
            {
                RequireStageFields(frame, _definition, source, _properties, relation, domains);
            }
        }

        /// <summary>Requires the exact published copied population behind this native stage page.</summary>
        internal void RequireObservedOwner(
            MySqlGraphObservedRelation relation
        )
        {
            RequireCurrent(Frame, Source);

            if (!ReferenceEquals(ObservedRelation, relation)
                || StageDomains is null)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native page belongs to another actual observed population.");
            }
        }

        /// <summary>Reads only the genuine stage's operational sequence, without creating a row operand.</summary>
        internal long StageSequence(
            int row
        )
        {
            RequireCurrent(Frame, Source);
            ArgumentOutOfRangeException.ThrowIfNegative(row);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, _rows.Count);

            return ObservedRelation is not null && _rows[row][_origins.Count] is long sequence
                ? sequence
                : throw Unqualified("The ordinary native page has no observed-stage sequence.");
        }
    }
}
