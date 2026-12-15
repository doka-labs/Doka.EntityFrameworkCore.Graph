namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns one actual locking-table reader and its one-use native participation receipt.</summary>
/// <remarks>Only successful native dispatch, consumption and reader cleanup can establish the marker.</remarks>
internal sealed partial class MySqlGraphNativeProtectionRead : IAsyncDisposable
{
    private readonly MySqlGraphMutationScope _scope;
    private readonly MySqlGraphMutationTable _table;
    private string? _accessIndex;
    private IReadOnlyList<IProperty>? _accessPrefix;
    private Dictionary<IProperty, string?>? _alternativePrefixBindings;
    private CleanupState _cleanup;
    private CompletionState _completion;
    private bool _consumed;
    private bool _countedRange;
    private MySqlGraphJournalLease? _journal;
    private Prefix? _nativePrefix;
    private MySqlDataReader? _nativeReader;
    private Dictionary<IProperty, string?>? _prefixBindings;
    private bool _qualified;
    private RelationalDataReader? _reader;

    private MySqlGraphNativeProtectionRead(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        _scope = scope;
        _table = table;
    }

    /// <summary>Gets the actual reader whose required scalar consumption belongs to its producer.</summary>
    internal RelationalDataReader Reader => _reader
        ?? throw Invariant("The actual native protection reader is not owned by this producer.");

    /// <summary>Closes this actual reader once without certifying failed or abandoned consumption.</summary>
    /// <remarks>Successful closure retains the pending frame until this exact native receipt completes.</remarks>
    public async ValueTask DisposeAsync()
    {
        if (_cleanup is CleanupState.Completed or CleanupState.Failed)
        {
            return;
        }

        if (_cleanup is CleanupState.Pending)
        {
            throw Invariant("The actual native protection reader is still performing its original cleanup.");
        }

        _cleanup = CleanupState.Pending;

        try
        {
            if (_reader is { } reader)
            {
                await reader
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }

            _cleanup = CleanupState.Completed;
        }
        catch
        {
            _cleanup = CleanupState.Failed;

            throw;
        }
    }

    /// <summary>Requires the original driver reader while retaining EF's independent cleanup owner.</summary>
    internal MySqlDataReader RequireNativeReader() => _nativeReader
        ?? throw Invariant("The physical source requires its genuine original native protection reader.");

    /// <summary>Advances only the original native stream, retaining its failure before independent cleanup.</summary>
    internal ValueTask<bool> ReadNativeAsync(
        CancellationToken cancellationToken
    )
    {
        var (owner, native) = RequireNativeStream();

        return AdvanceAsync(owner, native, cancellationToken);
    }

    /// <summary>Drains the selected locking statement without projecting values or calling Host code.</summary>
    internal async ValueTask DrainRangeAsync(
        CancellationToken cancellationToken
    )
    {
        var (owner, native) = RequireNativeStream();
        var execution = _scope.Execution;
        if (_countedRange)
        {
            if (!await AdvanceAsync(owner, native, cancellationToken)
                    .ConfigureAwait(false)
                || native.FieldCount != 1
                || native.IsDBNull(0)
                || native.GetInt64(0) < 0
                || await AdvanceAsync(owner, native, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A counted physical range must return one nonnegative count.");
            }

            RequireNativeStream();
            execution.Checkpoint(cancellationToken);

            return;
        }

        var validateEachRow = execution.HasElapsedTimeLimit
            || execution.Observations is not null
            || execution.RemainingTransitions is not null
            || execution.RemainingRetainedRecords is not null;

        while (true)
        {
            var pending = AdvanceAsync(owner, native, cancellationToken);
            var buffered = pending.IsCompletedSuccessfully;

            if (!await pending.ConfigureAwait(false))
            {
                RequireNativeStream();

                return;
            }

            // WHY: Charge every physical row, even those excluded by a later participation filter.
            execution.AcquireTransition();
            execution.Checkpoint(cancellationToken);

            // WHY: No Host callback or suspension separates buffered rows on the ordinary path.
            // Revalidate ownership across I/O and at EOF, and per row for clock, budget or observation scopes.
            if (!buffered || validateEachRow)
            {
                RequireNativeStream();
            }
        }
    }

    private async ValueTask<bool> AdvanceAsync(
        RelationalDataReader owner,
        MySqlDataReader native,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            ObserveNativeStreamFailure(owner, native, primary);

            throw;
        }
    }

    /// <summary>Observes late native result failures without attributing Host getters or cleanup to ADO.</summary>
    internal async ValueTask<bool> NextNativeResultAsync(
        CancellationToken cancellationToken
    )
    {
        var (owner, native) = RequireNativeStream();

        try
        {
            return await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            ObserveNativeStreamFailure(owner, native, primary);

            throw;
        }
    }

    private (RelationalDataReader Owner, MySqlDataReader Native) RequireNativeStream()
    {
        RequirePendingTable(_scope, _table);

        if (_cleanup is not CleanupState.NotStarted)
        {
            throw Invariant("The original native protection stream is already closing or closed.");
        }

        return (Reader, RequireNativeReader());
    }

    private void ObserveNativeStreamFailure(
        RelationalDataReader owner,
        MySqlDataReader native,
        Exception primary
    )
    {
        if (!ReferenceEquals(owner, _reader)
            || !ReferenceEquals(native, _nativeReader)
            || _cleanup is not CleanupState.NotStarted)
        {
            return;
        }

        try
        {
            _scope.Lease.ValidateNativeTransaction();

            if (MySqlGraphNativeCommandFailure.Capture(_scope.Lease, owner.CommandId, primary) is { } failure)
            {
                _scope.Boundary.RecordNativeCommandFailure(failure);
            }
        }
        catch
        {
            // WHY: Optional origin evidence must not replace the native primary when its lease changed.
        }
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Describes one native mapped comparison without accepting arbitrary SQL projections.</summary>
    internal sealed record Comparison(
        IProperty Column,
        IProperty ExpectedProperty,
        object? Value
    );

    private enum CleanupState : byte
    {
        NotStarted,
        Pending,
        Completed,
        Failed,
    }

    private enum CompletionState : byte
    {
        NotStarted,
        Pending,
        Completed,
        LocatorCompleted,
        Failed,
    }
}
