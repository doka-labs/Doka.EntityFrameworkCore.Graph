namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns the finite observed populations of one actual operation until its async quiescence.</summary>
internal sealed class MySqlGraphObservedRelations : IAsyncDisposable
{
    private readonly GraphBinding _binding;
    private readonly MySqlGraphMutationScope _frame;
    private readonly List<MySqlGraphObservedRelation> _relations = [];
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private bool _disposed;

    /// <summary>Registers this concrete owner with the caller before any population starts native effects.</summary>
    internal MySqlGraphObservedRelations(
        MySqlGraphWriteProtection.MaintenanceScope scope
    )
    {
        var protection = scope.Protection;
        protection.Frame.Execution.Retain(1);
        _scope = scope;
        _frame = protection.Frame;
        _binding = protection.Binding;
    }

    /// <summary>Closes actual populations in reverse construction order before outer compensation.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        for (var index = _relations.Count - 1; index >= 0; index--)
        {
            var cleanup = await GraphReadCleanup
                .CaptureAsync(_relations[index], null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
            }
        }

        var retained = checked(1L + _relations.Count);
        _relations.Clear();
        GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, retained, failure));
    }

    /// <summary>Shares only the exact preselected purpose; matching CLR types do not merge populations.</summary>
    internal async ValueTask<MySqlGraphObservedRelation> GetAsync(
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
        CancellationToken cancellationToken
    )
    {
        RequireCurrent(cancellationToken);
        purpose.ValidateOwner(_scope.Protection);

        // WHY: Reuse only the relation with the same purpose instance, validating its current frame before
        // returning it.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _relations.Count; index++)
        {
            var relation = _relations[index];

            if (ReferenceEquals(relation.Purpose, purpose))
            {
                relation.RequireCurrent(_frame, _binding.Descriptor);

                return relation;
            }
        }

        return await MySqlGraphObservedRelation
            .BuildAsync(_scope, purpose, _relations.Count, this, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Returns an already published population without starting IO during expression composition.</summary>
    internal MySqlGraphObservedRelation Require(
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose
    )
    {
        RequireCurrent(CancellationToken.None);
        purpose.ValidateOwner(_scope.Protection);

        // WHY: Return only current relation evidence that belongs to the same captured purpose instance.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _relations.Count; index++)
        {
            var relation = _relations[index];

            if (ReferenceEquals(relation.Purpose, purpose))
            {
                relation.RequireCurrent(_frame, _binding.Descriptor);

                return relation;
            }
        }

        throw Invalid("The canonical population has not completed its actual observed acquisition.");
    }

    /// <summary>Keeps the actual building owner before its first workspace CREATE or copy effect.</summary>
    internal void RegisterBuilding(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphObservedRelation relation
    )
    {
        RequireCurrent(CancellationToken.None);

        if (!ReferenceEquals(scope, _scope)
            || !ReferenceEquals(relation.Frame, _frame)
            || !ReferenceEquals(relation.Binding, _binding)
            || _relations.Contains(relation))
        {
            throw Invalid("The observed population belongs to another actual async cleanup owner.");
        }

        _frame.Execution.Retain(1);

        try
        {
            _relations.EnsureCapacity(checked(_relations.Count + 1));
            _relations.Add(relation);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, 1, primary));

            throw;
        }
    }

    /// <summary>Reobserves every original captured header and predecessor before a completed report.</summary>
    internal async Task ObserveAllAsync(
        CancellationToken cancellationToken
    )
    {
        RequireCurrent(cancellationToken);

        // WHY: ObserveAllAsync walks _relations in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _relations.Count; index++)
        {
            await _relations[index]
                .ObserveCapturedAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        RequireCurrent(cancellationToken);
    }

    private void RequireCurrent(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var protection = _scope.Protection;
        _frame.Validate(cancellationToken);

        if (!ReferenceEquals(protection.Frame, _frame)
            || !ReferenceEquals(protection.Binding, _binding))
        {
            throw Invalid("The observed populations lost their actual scope or captured binding.");
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
