namespace Doka.Graph.Routing.Consumer;

/// <summary>Stores structured calendar rules and explicit clock and invalid-date policies.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingCalendarRule
{
    /// <summary>Gets or sets the unique rule identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning edge key.</summary>
    public long LinkId { get; set; }

    /// <summary>Gets or sets whether this independent rule contributes availability.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the explicit framework time zone identifier.</summary>
    public string ZoneId { get; set; } = "UTC";

    /// <summary>Gets or sets the UTC phase anchor.</summary>
    public DateTime AnchorUtc { get; set; }

    /// <summary>Gets or sets the requested original day of month.</summary>
    public int Day { get; set; } = 1;

    /// <summary>Gets or sets the policy for an absent day.</summary>
    public GraphMissingDay MissingDay { get; set; } = GraphMissingDay.Skip;

    /// <summary>Gets or sets the local clock start.</summary>
    public TimeSpan LocalStart { get; set; }

    /// <summary>Gets or sets the positive elapsed availability duration.</summary>
    public TimeSpan WindowDuration { get; set; }

    /// <summary>Gets or sets the explicit clock gap policy.</summary>
    public GraphClockGap Gap { get; set; } = GraphClockGap.SkipOccurrence;

    /// <summary>Gets or sets the explicit clock fold policy.</summary>
    public GraphClockFold Fold { get; set; } = GraphClockFold.Earlier;

    /// <summary>Gets or sets the explicit unusable-window policy.</summary>
    public GraphGeneratedWindowPolicy GeneratedWindow { get; set; } = GraphGeneratedWindowPolicy.SkipOccurrence;

    /// <summary>Gets or sets the optional logical occurrence limit.</summary>
    public long? Count { get; set; }
}
