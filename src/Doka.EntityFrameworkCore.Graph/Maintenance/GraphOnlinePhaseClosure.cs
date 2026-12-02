namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the runner-return observation while started work is drained asynchronously.</summary>
internal readonly record struct GraphOnlinePhaseClosure(
    Task Pending,
    bool Started,
    bool WasRunning
);
