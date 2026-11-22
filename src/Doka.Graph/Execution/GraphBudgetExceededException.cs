namespace Doka.Graph;

/// <summary>Reports an execution limit without claiming no route or an unproved optimum.</summary>
/// <remarks>Cancellation and native provider failures retain their own exception identities.</remarks>
[PublicAPI]
public sealed class GraphBudgetExceededException : GraphException
{
    private volatile bool _hasCleanupOrigin;

    /// <summary>Creates a budget failure with the resolved limits of the failed logical execution.</summary>
    /// <param name="budget">The dimension that prevented exact completion.</param>
    /// <param name="effectiveLimits">The resolved call/default limits after applying host hard caps.</param>
    /// <param name="message">The explanation of the incomplete exact operation.</param>
    /// <exception cref="ArgumentOutOfRangeException">The budget or an effective limit is invalid.</exception>
    /// <exception cref="ArgumentNullException">The effective limits or message is null.</exception>
    public GraphBudgetExceededException(
        GraphBudgetKind budget,
        GraphQueryOptions effectiveLimits,
        string message
    ) : base(GraphErrorCode.BudgetExceeded, message)
    {
        StopReason = budget switch
        {
            GraphBudgetKind.ElapsedTime => GraphStopReason.ElapsedTimeLimit,
            GraphBudgetKind.ExaminedTransitions => GraphStopReason.TransitionLimit,
            GraphBudgetKind.RetainedSearchStates => GraphStopReason.RetainedStateLimit,
            _ => throw new ArgumentOutOfRangeException(nameof(budget)),
        };

        ArgumentNullException.ThrowIfNull(effectiveLimits);
        effectiveLimits.Validate();

        Budget = budget;
        EffectiveLimits = effectiveLimits;
    }

    /// <summary>Creates an owned stop without rechecking cancellation or changing resolved limits.</summary>
    internal GraphBudgetExceededException(
        GraphBudgetKind budget,
        GraphExecutionScope executionOwner,
        GraphQueryOptions effectiveLimits
    ) : this(budget, effectiveLimits, "The configured graph execution budget was exhausted.")
    {
        ArgumentNullException.ThrowIfNull(executionOwner);
        ExecutionOwner = executionOwner;
    }

    /// <summary>Gets the independently configured budget that prevented further execution.</summary>
    public GraphBudgetKind Budget { get; }

    /// <summary>Gets the immutable resolved execution limits, not limits for a hypothetical retry.</summary>
    public GraphQueryOptions EffectiveLimits { get; }

    /// <summary>Maps a known budget failure to the shared explicit exploration stop contract.</summary>
    internal GraphStopReason StopReason { get; }

    /// <summary>Gets the actual failed execution, or null for an independently created error marker.</summary>
    internal GraphExecutionScope? ExecutionOwner { get; }

    /// <summary>Gets whether a known cleanup boundary has observed this same failure.</summary>
    internal bool HasCleanupOrigin => _hasCleanupOrigin;

    /// <summary>Preserves cleanup origin when this original failure is relayed through a later read.</summary>
    internal void MarkCleanupOrigin() => _hasCleanupOrigin = true;
}
