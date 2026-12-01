namespace Doka.Graph;

/// <summary>Retains canonical immutable rule values independently of execution bindings.</summary>
internal sealed class PreparedGraphRecurrence
{
    /// <summary>Creates a validated UTC descriptor after shared policy interpretation.</summary>
    internal PreparedGraphRecurrence(
        GraphTimeWindow firstWindow,
        long periodTicks,
        GraphRecurrenceBounds bounds
    )
    {
        FirstWindow = firstWindow;
        PeriodTicks = periodTicks;
        Bounds = bounds;
    }

    /// <summary>Gets the raw source's actual finite endpoints or actual infinities.</summary>
    internal GraphTimeWindow FirstWindow { get; }

    /// <summary>Gets the positive exact elapsed period.</summary>
    internal long PeriodTicks { get; }

    /// <summary>Gets normalized independent rule bounds.</summary>
    internal GraphRecurrenceBounds Bounds { get; }

    /// <summary>Opens a new bounded operation without capturing its source or execution in model metadata.</summary>
    internal GraphRecurrenceCursor Open(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        IGraphRecurrenceExceptionSource? exceptions = null
    ) => new(this, coverage, execution, exceptions);
}
