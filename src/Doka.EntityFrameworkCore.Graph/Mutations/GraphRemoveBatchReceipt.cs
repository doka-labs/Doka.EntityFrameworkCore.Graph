namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports the number of logical originals removed within one atomic mutation.</summary>
/// <param name="Removed">The actual logical original count, independently of physical orientations.</param>
[PublicAPI]
public sealed record GraphRemoveBatchReceipt(long Removed);
