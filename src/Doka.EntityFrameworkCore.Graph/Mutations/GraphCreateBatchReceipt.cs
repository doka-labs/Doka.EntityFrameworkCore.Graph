namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Counts newly created independent originals.</summary>
/// <param name="Created">The number of exact native creations.</param>
[PublicAPI]
public sealed record GraphCreateBatchReceipt(long Created);
