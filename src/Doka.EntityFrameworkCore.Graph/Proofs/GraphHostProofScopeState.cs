using System.Runtime.ExceptionServices;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Binds state lazily to one actual rental; construction and unused reset do no model or native work.
/// </summary>
internal sealed class GraphHostProofScopeState : IResettableService, IDisposable
{
    private GraphHostProofSaveAttempt? _attempt;
    private GraphHostProofModelIndex? _index;
    private IDisposable? _participation;

    private GraphContextRental? _rental;

    public GraphHostProofScopeState(
        IServiceProvider services
    )
    {
        Services = services;
    }

    /// <summary>Lazily binds the actual rental and its model-wide selection without creating save authority.</summary>
    internal GraphHostProofModelIndex Index
    {
        get
        {
            var context = Services.GetRequiredService<ICurrentDbContext>()
                .Context;

            if (_rental is { } rental)
            {
                rental.Validate();

                if (!ReferenceEquals(rental.Context, context))
                {
                    throw new InvalidOperationException("The proof state belongs to another actual EF scope.");
                }

                return _attempt?.Plan.Index
                    ?? _index ?? throw new InvalidOperationException("The rental has no bound proof index.");
            }

            var model = context.Model;
            _rental = GraphContextRental.Capture(context, model);
            _index = GraphModelMapping.GetHostProofIndex(model);

            return _index;
        }
    }

    /// <summary>Gets the existing context scope used to resolve preserved native originals.</summary>
    internal IServiceProvider Services { get; }

    /// <summary>Gets the existing actual rental without creating another scope or native authority.</summary>
    internal GraphContextRental Rental
    {
        get
        {
            _ = Index;

            return _rental ?? throw new InvalidOperationException("The proof rental has not been bound.");
        }
    }

    /// <summary>Gets only an actual installed prepared attempt; absence does not authorize selected writes.</summary>
    internal GraphHostProofSaveAttempt? CurrentAttempt
    {
        get
        {
            _ = Index;
            _attempt?.Validate();

            return _attempt;
        }
    }

    /// <summary>Detaches normal nonpooled scopes through the single concrete DI disposal owner.</summary>
    public void Dispose() => ResetState();

    /// <inheritdoc />
    public void ResetState()
    {
        var attempt = _attempt;
        var participation = _participation;
        _attempt = null;
        _participation = null;
        _index = null;
        _rental = null;

        // WHY: Pool reset revokes this rental. The preparer's per-save reset never calls this path.
        Exception? failure = null;

        try
        {
            attempt?.Dispose();
        }
        catch (Exception cleanup)
        {
            if (attempt?.PrimaryFailure is not null)
            {
                attempt.RecordCleanup(cleanup);
                failure = attempt.PrimaryFailure;
            }
            else
            {
                attempt?.RecordPrimary(cleanup);
                failure = cleanup;
            }
        }

        try
        {
            participation?.Dispose();
        }
        catch (Exception cleanup)
        {
            if ((failure ?? attempt?.PrimaryFailure) is { } primary)
            {
                attempt?.RecordCleanup(cleanup);
                failure = primary;
            }
            else
            {
                attempt?.RecordPrimary(cleanup);
                failure = cleanup;
            }
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo
                .Capture(failure)
                .Throw();
        }
    }

    /// <inheritdoc />
    public Task ResetStateAsync(
        CancellationToken cancellationToken
    )
    {
        ResetState();

        return Task.CompletedTask;
    }

    /// <summary>Installs only an actual prepared attempt; the immutable index alone grants no permission.</summary>
    internal void Install(
        GraphHostProofSaveAttempt attempt
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);

        var index = Index;
        var rental = _rental ?? throw new InvalidOperationException("The proof rental has not been bound.");

        if (_attempt is not null
            || !attempt.Plan.Index.BelongsTo(index, rental.Context.Model)
            || !ReferenceEquals(rental.Context, attempt.Plan.Rental.Context))
        {
            throw GraphHostProofSavePlan.Invalid("A different prepared attempt or rental already owns this save.");
        }

        attempt.Validate();
        _attempt = attempt;
    }

    /// <summary>Requires the installed real prepared attempt for the current rental and execution.</summary>
    internal GraphHostProofSaveAttempt RequireAttempt() => CurrentAttempt ?? throw MissingAttempt();

    /// <summary>Creates the shared selected-write rejection without inventing native proof state.</summary>
    internal static GraphQueryException MissingAttempt() =>
        new(
            GraphQueryFailureReason.MissingExecutor,
            "A selected Host-proof save requires its actual prepared native coordinator.");

    /// <summary>Revokes only the exact installed attempt while retaining rental participation across saves.</summary>
    internal void Release(
        GraphHostProofSaveAttempt attempt
    )
    {
        if (!ReferenceEquals(_attempt, attempt))
        {
            throw GraphHostProofSavePlan.Invalid("A different attempt cannot release this save state.");
        }

        _attempt = null;
        attempt.Dispose();
    }

    /// <summary>Retains one actual native rental participation without turning it into save authority.</summary>
    internal void BindNativeParticipation(
        IDisposable participation
    )
    {
        ArgumentNullException.ThrowIfNull(participation);
        _ = Index;

        if (_participation is not null
            && !ReferenceEquals(_participation, participation))
        {
            throw GraphHostProofSavePlan.Invalid("Another native participation already belongs to this rental.");
        }

        _participation = participation;
    }

    /// <summary>Detaches only the exact participation supplied by the actual native owner.</summary>
    internal void ReleaseNativeParticipation(
        IDisposable participation
    )
    {
        if (!ReferenceEquals(_participation, participation))
        {
            throw GraphHostProofSavePlan.Invalid("A different native participation cannot detach this rental.");
        }

        _participation = null;
        participation.Dispose();
    }
}

/// <summary>Forwards pool reset without returning the disposable state through a second DI alias.</summary>
internal sealed class GraphHostProofPoolReset : IResettableService
{
    public GraphHostProofPoolReset(
        GraphHostProofScopeState state
    )
    {
        State = state;
    }

    /// <summary>Gets the single disposable state owner to which this nondisposable adapter forwards.</summary>
    internal GraphHostProofScopeState State { get; }

    /// <inheritdoc />
    public void ResetState() => State.ResetState();

    /// <inheritdoc />
    public Task ResetStateAsync(
        CancellationToken cancellationToken
    ) =>
        State.ResetStateAsync(cancellationToken);
}
