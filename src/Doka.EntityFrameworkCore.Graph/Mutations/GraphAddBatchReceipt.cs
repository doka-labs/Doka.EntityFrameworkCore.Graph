namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Counts exact named input outcomes under one atomic boundary.</summary>
/// <param name="Added">The number of newly added identities.</param>
/// <param name="AlreadyPresent">The number of matching existing identities.</param>
[PublicAPI]
public sealed record GraphAddBatchReceipt(
    long Added,
    long AlreadyPresent
);
