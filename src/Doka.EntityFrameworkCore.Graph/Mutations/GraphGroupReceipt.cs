namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports completed child operations without implying Host commit.</summary>
/// <param name="CompletedOperationCount">The number of successfully completed child operations.</param>
/// <param name="HasDirectChanges">Whether verified direct graph state changed.</param>
[PublicAPI]
public sealed record GraphGroupReceipt(
    long CompletedOperationCount,
    bool HasDirectChanges
);
