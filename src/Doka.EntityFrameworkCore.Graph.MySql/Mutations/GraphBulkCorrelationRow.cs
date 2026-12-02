namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Provides only the two native scalar columns of a requested correlation relation.</summary>

// WHY: SqlQueryRaw materializes this row from the native correlation columns.
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphBulkCorrelationRow<TCorrelation>
    where TCorrelation : notnull
{
    public long Ordinal { get; set; }
    public TCorrelation Value { get; set; } = default!;
}
