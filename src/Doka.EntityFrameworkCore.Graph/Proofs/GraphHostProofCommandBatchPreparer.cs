namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks actual EF preparation without replacing entry lists, adapters or native batches.</summary>
internal sealed class GraphHostProofCommandBatchPreparer : ICommandBatchPreparer
{
    public GraphHostProofCommandBatchPreparer(
        GraphHostProofScopeState state
    )
    {
        State = state;
    }

    /// <summary>Gets the lazily resolved original from the same actual EF scope.</summary>
    internal ICommandBatchPreparer Inner => field ??=
        GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(State.Services);

    /// <summary>Gets the actual shared rental state for final topology verification.</summary>
    internal GraphHostProofScopeState State { get; }

    /// <inheritdoc />
    public IEnumerable<ModificationCommandBatch> BatchCommands(
        IList<IUpdateEntry> entries,
        IUpdateAdapter updateAdapter
    )
    {
        if (State.Index.IsEmpty)
        {
            var batches = Inner.BatchCommands(entries, updateAdapter);

            return State.SaveCommands is { } interception
                ? interception.Wrap(batches)
                : batches;
        }

        var rental = State.Rental;
        var attempt = State.CurrentAttempt;

        if (attempt is null)
        {
            CheckUnrelated(State.Index, rental, entries);
        }
        else
        {
            attempt.BindWriteSet(entries, updateAdapter);
        }

        return new CheckedBatches(
            Inner.BatchCommands(entries, updateAdapter),
            State,
            attempt,
            entries,
            rental,
            State.SaveCommands);
    }

    /// <inheritdoc />
    public IEnumerable<ModificationCommandBatch> CreateCommandBatches(
        IEnumerable<IReadOnlyModificationCommand> commandSet,
        bool moreCommandSets
    )
    {
        if (State.Index.IsEmpty)
        {
            return Inner.CreateCommandBatches(commandSet, moreCommandSets);
        }

        var rental = State.Rental;
        var attempt = State.CurrentAttempt;
        attempt?.RequireBound();

        return new CheckedBatches(
            Inner.CreateCommandBatches(commandSet, moreCommandSets),
            State,
            attempt,
            null,
            rental);
    }

    /// <inheritdoc />
    public void ResetState() => Inner.ResetState();

    /// <inheritdoc />
    public Task ResetStateAsync(
        CancellationToken cancellationToken
    ) => Inner.ResetStateAsync(cancellationToken);

    /// <summary>Binds one actual ordinary carrier to its scope without granting proof permission.</summary>
    internal static bool TryBindOrdinary(
        [NoEnumeration] IEnumerable<ModificationCommandBatch> batches,
        GraphHostProofScopeState scope
    ) => batches is CheckedBatches source && source.TryBindOrdinary(scope);

    private static void CheckUnrelated(
        GraphHostProofModelIndex index,
        GraphContextRental rental,
        IList<IUpdateEntry> entries,
        int first = 0
    )
    {
        // WHY: Keep ordered index access to check actual EF entries in their existing command order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = first; position < entries.Count; position++)
        {
            CheckUnrelated(index, rental, entries[position]);
        }
    }

    private static void CheckUnrelated(
        GraphHostProofModelIndex index,

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        GraphContextRental rental,
        IUpdateEntry entry
    )
    {
        if (!ReferenceEquals(entry.Context, rental.Context))
        {
            throw GraphHostProofSavePlan.Invalid("An ordinary save cannot consume another actual context's entry.");
        }

        if (index.Find(entry.EntityType) is { } selection
            && GraphHostMutationPlan.WritesSelected(entry, selection))
        {
            throw GraphHostProofScopeState.MissingAttempt();
        }
    }

    private sealed class CheckedBatches : IEnumerable<ModificationCommandBatch>
    {
        private readonly IList<IUpdateEntry>? _entries;

        private readonly GraphHostProofModelIndex _index;
        private readonly IEnumerable<ModificationCommandBatch> _inner;
        private readonly GraphSaveCommandsInterception? _interception;
        private readonly GraphContextRental _rental;
        private readonly GraphHostProofScopeState _scope;
        private int _checked;
        private bool _consumed;
        private bool _forwarded;

        public CheckedBatches(
            IEnumerable<ModificationCommandBatch> inner,
            GraphHostProofScopeState scope,
            GraphHostProofSaveAttempt? attempt,
            IList<IUpdateEntry>? entries,
            GraphContextRental rental,
            GraphSaveCommandsInterception? interception = null
        )
        {
            _interception = interception;
            _inner = inner;
            _scope = scope;
            Attempt = attempt;
            _entries = entries;
            _rental = rental;
            _index = scope.Index;
        }

        internal GraphHostProofSaveAttempt? Attempt { get; }

        public IEnumerator<ModificationCommandBatch> GetEnumerator()
        {
            if (_consumed)
            {
                throw GraphHostProofSavePlan.Invalid("A prepared batch sequence has only one consumer.");
            }

            _consumed = true;

            try
            {
                Validate();
                _interception?.SavingCommands();

                return new CheckedEnumerator(_inner.GetEnumerator(), this);
            }
            catch (Exception primary)
            {
                Attempt?.RecordPrimary(primary);

                throw;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal bool TryBindOrdinary(
            GraphHostProofScopeState actual
        )
        {
            if (Attempt is not null
                || !ReferenceEquals(_scope, actual)
                || _forwarded)
            {
                return false;
            }

            Validate();
            _forwarded = true;

            return true;
        }

        /// <summary>Checks the bound list completely, or only the entries appended since the last check.</summary>
        /// <remarks>
        /// Between batches only appended entries need a check: each batch checks its own entries before it runs, and
        /// the complete check before the first and after the last batch still covers every entry before the save
        /// returns. A complete check before every batch would cost the square of the entry count.
        /// </remarks>
        internal void Validate(
            bool complete = true
        )
        {
            _rental.Validate();
            var first = complete || _entries is null || _entries.Count < _checked
                ? 0
                : _checked;

            if (Attempt is not null)
            {
                Attempt.Validate();

                if (_entries is not null)
                {
                    Attempt.CheckEntries(_entries, first);
                }
            }
            else if (_entries is not null)
            {
                CheckUnrelated(_index, _rental, _entries, first);
            }

            _checked = _entries?.Count ?? 0;
        }

        internal void CheckBatch(
            ModificationCommandBatch batch
        )
        {
            CheckGraphBatch(batch);

            // WHY: The application checks after Graph, so it never sees a batch that Graph rejects.
            _interception?.ExecutingBatch(batch);
        }

        private void CheckGraphBatch(
            ModificationCommandBatch batch
        )
        {
            if (Attempt is not null)
            {
                Attempt.CheckBatch(batch);

                return;
            }

            // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < batch.ModificationCommands.Count; position++)
            {
                var actual = batch.ModificationCommands[position].Entries;

                // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < actual.Count; index++)
                {
                    CheckUnrelated(_index, _rental, actual[index]);
                }
            }
        }
    }

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    private sealed class CheckedEnumerator : IEnumerator<ModificationCommandBatch>
    {
        private readonly IEnumerator<ModificationCommandBatch> _inner;
        private readonly CheckedBatches _source;
        private ModificationCommandBatch? _current;

        private bool _disposed;

        public CheckedEnumerator(
            IEnumerator<ModificationCommandBatch> inner,
            CheckedBatches source
        )
        {
            _inner = inner;
            _source = source;
        }

        public ModificationCommandBatch Current => _current
            ?? throw new InvalidOperationException("The batch enumerator has no current admitted batch.");

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            try
            {
                _source.Validate(complete: false);
                var moved = _inner.MoveNext();

                // WHY: Native first MoveNext expands the SAME list even when no batch is yielded. The last step
                // checks the complete list once more.
                _source.Validate(complete: !moved);

                if (moved)
                {
                    var batch = _inner.Current;
                    _source.CheckBatch(batch);
                    _current = batch;
                }
                else
                {
                    _current = null;
                }

                return moved;
            }
            catch (Exception primary)
            {
                _current = null;

                if (_source.Attempt is { } attempt)
                {
                    attempt.RecordPrimary(primary);
                    Dispose();
                    attempt.RethrowPrimary();
                }
                else
                {
                    // WHY: Ordinary saves have no native Graph owner/disposition. Keep both
                    // iterator failures through the existing ordinary cleanup mechanism only.
                    _disposed = true;
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(_inner, primary));
                }

                throw;
            }
        }

        public void Reset() => throw new NotSupportedException("Prepared save enumeration cannot rewind.");

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _current = null;

            if (_source.Attempt is not { } attempt)
            {
                _inner.Dispose();

                return;
            }

            try
            {
                _inner.Dispose();
            }
            catch (Exception failure)
            {
                if (attempt.PrimaryFailure is not null)
                {
                    attempt.RecordCleanup(failure);

                    return;
                }

                attempt.RecordPrimary(failure);

                throw;
            }
        }
    }
}
