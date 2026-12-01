namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports the stored effect of one explicit data mutation.</summary>
/// <param name="Outcome">Whether any selected stored value changed.</param>
[PublicAPI]
public sealed record GraphChangeReceipt(GraphChangeOutcome Outcome);
