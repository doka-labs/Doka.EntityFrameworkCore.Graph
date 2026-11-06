namespace Doka.Graph;

/// <summary>Reports proved contribution coverage without claiming that an unbounded rule sequence has ended.</summary>
/// <param name="Requested">The finite representable UTC tick range requested by this operation.</param>
/// <param name="ProvenUntilExclusive">The prefix whose surviving ranges have already been handed off.</param>
/// <param name="IsComplete">Whether the entire requested range, rather than the mathematical source, is proved.</param>
internal readonly record struct GraphRecurrenceCoverage(
    GraphTickRange Requested,
    long ProvenUntilExclusive,
    bool IsComplete
);
