namespace Doka.Graph.Routing.Consumer;

/// <summary>Cuts only the addressed calendar rule without removing its owner.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingCalendarExceptionRow
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete calendar rule identity.</summary>
    public long RuleId { get; set; }

    /// <summary>Gets or sets the inclusive exception start.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive exception end.</summary>
    public DateTime? EndUtc { get; set; }
}
