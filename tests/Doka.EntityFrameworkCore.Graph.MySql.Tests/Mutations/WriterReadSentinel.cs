namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A Host-owned row whose committed presence/value exposes whole-transaction rollback.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadSentinel : INativeHostEntity
{
    /// <summary>Gets or sets the independently addressed sentinel or barrier identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the ordinary Host write used by transaction-outcome controls.</summary>
    public string Value { get; set; } = string.Empty;
}
