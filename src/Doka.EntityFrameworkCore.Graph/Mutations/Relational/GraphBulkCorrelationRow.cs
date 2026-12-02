namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies the genuine native correlation relation joined to generated output ordinals.</summary>

// WHY: SqlQueryRaw materializes this row from the native correlation columns.
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphBulkCorrelationRow<TCorrelation>(
    long Ordinal,
    TCorrelation Value
)
    where TCorrelation : notnull;
