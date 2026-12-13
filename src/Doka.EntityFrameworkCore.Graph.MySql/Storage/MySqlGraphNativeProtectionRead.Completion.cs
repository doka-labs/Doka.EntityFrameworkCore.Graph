namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Publishes one-use native completion receipts only after their original reader and cleanup finish.</summary>
internal sealed partial class MySqlGraphNativeProtectionRead
{
    private async Task AbortAsync(
        Exception primary
    ) => await MySqlGraphMutationCleanup
        .DisposeAsync(_scope.Boundary, this, primary)
        .ConfigureAwait(false);

    /// <summary>Establishes the shared boundary only after successful required reading and disposal.</summary>
    internal async Task CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        BeginCompletion();

        // WHY: The original producer remains pending across cleanup and this handoff.
        // An earlier ready marker cannot authorize effects while its native work is unfinished.
        MySqlGraphMutationScope.ProtectionCompletion? pending = null;

        try
        {
            pending = _scope.BeginProtectionCompletion(this, cancellationToken);
            await MySqlGraphNativeTableFacts
                .RequireProtectedInnoDbTableAsync(_scope, _table, cancellationToken)
                .ConfigureAwait(false);

            await EstablishCompletionAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
        finally
        {
            pending?.Dispose();
            ReleaseClosedOwner();
        }
    }

    /// <summary>Completes only the actual access prefix and index qualified by this range producer.</summary>
    internal ValueTask<MySqlGraphNativeLocator> CompleteLocatorAsync(
        CancellationToken cancellationToken
    )
    {
        var prefix = _accessPrefix ?? throw Invariant("The native range has no actual qualified access prefix.");
        var index = _accessIndex ?? throw Invariant("The native range has no actual qualified access index.");

        return CompleteLocatorAsync(prefix, index, cancellationToken);
    }

    /// <summary>Returns actual post-MDL locator proof only after the same native receipt completes.</summary>
    internal async ValueTask<MySqlGraphNativeLocator> CompleteLocatorAsync(
        IReadOnlyList<IProperty> prefix,
        string index,
        CancellationToken cancellationToken
    )
    {
        BeginCompletion();
        MySqlGraphMutationScope.ProtectionCompletion? pending = null;

        try
        {
            pending = _scope.BeginProtectionCompletion(this, cancellationToken);

            if (_accessPrefix is { } actual)
            {
                if (actual.Count != prefix.Count
                    || !StringComparer.Ordinal.Equals(_accessIndex, index))
                {
                    throw Invariant("The native locator completion differs from its actual qualified access path.");
                }

                // WHY: CompleteLocatorAsync checks actual in stored order and stops at the first invalid coordinate.
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var position = 0; position < actual.Count; position++)
                {
                    if (!ReferenceEquals(actual[position], prefix[position]))
                    {
                        throw Invariant("The native locator completion substituted its actual access prefix.");
                    }
                }
            }

            await MySqlGraphNativeTableFacts
                .RequireProtectedInnoDbTableAsync(_scope, _table, cancellationToken)
                .ConfigureAwait(false);

            var locator = await MySqlGraphNativeLocator
                .QualifyAsync(
                    _scope,
                    _table,
                    prefix,
                    index,
                    this,
                    cancellationToken)
                .ConfigureAwait(false);

            await EstablishCompletionAsync(cancellationToken)
                .ConfigureAwait(false);

            _completion = CompletionState.LocatorCompleted;

            return locator;
        }
        catch (Exception primary)
        {
            await AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
        finally
        {
            pending?.Dispose();
            ReleaseClosedOwner();
        }
    }

    private void BeginCompletion()
    {
        if (_completion is not CompletionState.NotStarted
            || _cleanup is CleanupState.Pending)
        {
            throw Invariant("The actual native protection reader has already attempted completion.");
        }

        _completion = CompletionState.Pending;
    }

    private async Task EstablishCompletionAsync(
        CancellationToken cancellationToken
    )
    {
        _scope.Validate(cancellationToken);
        _qualified = true;
        await _scope
            .EstablishRollbackMarkerAsync(this, cancellationToken)
            .ConfigureAwait(false);

        _completion = CompletionState.Completed;
    }

    /// <summary>Requires the actual new producer before it reserves this frame's existing pending owner.</summary>
    internal void RequireOpeningOwner(
        MySqlGraphMutationScope scope
    )
    {
        RequireTableOwner(scope, _table);

        if (_reader is not null
            || _cleanup is not CleanupState.NotStarted
            || _completion is not CompletionState.NotStarted)
        {
            throw Invariant("The actual protection producer cannot reserve another native read lifetime.");
        }
    }

    /// <summary>Requires the exact still-pending native producer for read-aware catalog preparation.</summary>
    internal void RequirePendingTable(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        RequireTableOwner(scope, table);
        scope.RequirePendingProtectionRead(this);

        if (_consumed
            || _completion is CompletionState.Completed
                or CompletionState.LocatorCompleted
                or CompletionState.Failed)
        {
            throw Invariant("The actual native protection producer no longer owns pending table observation.");
        }
    }

    /// <summary>Requires original-reader cleanup while the same table producer is still pending.</summary>
    internal void RequireClosedTable(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        RequirePendingTable(scope, table);
        RequireClosedNativeReader(scope);
    }

    /// <summary>Requires completed native proof on its unchanged frame without retaining driver buffers.</summary>
    internal void RequireCompletedTable(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        RequireTableOwner(scope, table);

        if (_completion is not (CompletionState.Completed or CompletionState.LocatorCompleted)
            || !_consumed
            || !_qualified
            || _cleanup is not CleanupState.Completed)
        {
            throw Invariant("The native table producer has not completed its genuine protection receipt.");
        }

        scope.Validate(CancellationToken.None);
    }

    private void RequireTableOwner(
        MySqlGraphMutationScope scope,

        // WHY: The caller presents the table it will use; the check rejects one that is not this read's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        MySqlGraphMutationTable table
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ReferenceEquals(_table.Metadata, table.Metadata)
            || !_table.Store.Equals(table.Store)
            || !ReferenceEquals(_table.Metadata.Model, scope.Lease.Context.Model))
        {
            throw Invariant("The actual native protection table belongs to another frame or mapped table.");
        }

        // WHY: A limited probe certifies native prefix operands, never the full physical range.
        // Every replay, including a borrowed Host prefix, needs the original anchor witness.
        _journal?.Validate(scope);
    }

    /// <summary>Requires this once-started closed producer before the scope lends its completion lifetime.</summary>
    internal void RequireCompletionOwner(
        MySqlGraphMutationScope scope
    )
    {
        RequireClosedNativeReader(scope);

        if (_completion is not CompletionState.Pending)
        {
            throw Invariant("The native protection producer has not begun its own completion attempt.");
        }
    }

    /// <summary>Consumes this real completed producer once on its unchanged native frame.</summary>
    internal void Consume(
        MySqlGraphMutationScope scope
    )
    {
        RequireClosedNativeReader(scope);

        if (_completion is not CompletionState.Pending
            || !_qualified)
        {
            throw Invariant("The native protection reader has not completed actual physical-table qualification.");
        }

        _consumed = true;
    }

    private void RequireClosedNativeReader(
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || _consumed
            || _cleanup is not CleanupState.Completed
            || _nativeReader is not { IsClosed: true })
        {
            throw Invariant("The rollback boundary requires its genuine completed native protection reader.");
        }

        scope.Validate(CancellationToken.None);
    }

    /// <summary>Abandons only a finished cleanup; successful closure stays pending for its typed completion.</summary>
    internal void Abandon()
    {
        if (_cleanup is not (CleanupState.Completed or CleanupState.Failed))
        {
            return;
        }

        _completion = CompletionState.Failed;
        _prefixBindings = null;
        _alternativePrefixBindings = null;
        _nativePrefix = null;
        ReleaseClosedOwner();
        _scope.EndProtectionRead(this);
    }

    private void ReleaseClosedOwner()
    {
        if (_cleanup is CleanupState.Completed or CleanupState.Failed)
        {
            _reader = null;
            _nativeReader = null;
            _accessPrefix = null;
            _accessIndex = null;
        }
    }
}
