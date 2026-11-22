namespace Doka.Graph.Routing.Consumer;

/// <summary>Keeps Host stop data independent of typed graph references.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingStop
{
    /// <summary>Gets or sets the complete stop identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the Host display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the required minimum transfer time.</summary>
    public TimeSpan MinimumTransfer { get; set; }

    /// <summary>Gets or sets the optional per-visit stay limit.</summary>
    public TimeSpan? MaximumWait { get; set; }
}

/// <summary>Stores original directed links and their explicitly selected graph roles.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingLink
{
    /// <summary>Gets or sets the logical original edge key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the source stop identity.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the target stop identity.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets the retained Host description.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the nonnegative integer cost.</summary>
    public long Cost { get; set; }

    /// <summary>Gets or sets the nonnegative decimal fare.</summary>
    public decimal Fare { get; set; }

    /// <summary>Gets or sets the signed integer balance.</summary>
    public long Balance { get; set; }

    /// <summary>Gets or sets the signed decimal adjustment.</summary>
    public decimal Adjustment { get; set; }

    /// <summary>Gets or sets the optional exact cost; null is not zero.</summary>
    public long? OptionalCost { get; set; }

    /// <summary>Gets or sets the elapsed duration, including zero.</summary>
    public TimeSpan Duration { get; set; }

    /// <summary>Gets or sets the explicit edge traversal availability rule.</summary>
    public GraphEdgeAvailabilityRule AvailabilityRule { get; set; }
}

/// <summary>Stores graph-owned stop availability independently of stop existence.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingStopWindow
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning stop key.</summary>
    public long StopId { get; set; }

    /// <summary>Gets or sets the inclusive UTC start; null is unbounded.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive UTC end; null is unbounded.</summary>
    public DateTime? EndUtc { get; set; }
}

/// <summary>Stores graph-owned edge availability independently of edge existence.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingLinkWindow
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning edge key.</summary>
    public long LinkId { get; set; }

    /// <summary>Gets or sets the inclusive UTC start; null is unbounded.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive UTC end; null is unbounded.</summary>
    public DateTime? EndUtc { get; set; }
}

/// <summary>Stores complete constant or affine duration sections with exact rational rates.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingDurationSection
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning edge key.</summary>
    public long LinkId { get; set; }

    /// <summary>Gets or sets the inclusive UTC departure start.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive UTC departure end.</summary>
    public DateTime? EndUtc { get; set; }

    /// <summary>Gets or sets the constant or linear function kind.</summary>
    public GraphDurationSectionKind Kind { get; set; }

    /// <summary>Gets or sets the exact duration at the selected origin.</summary>
    public TimeSpan BaseDuration { get; set; }

    /// <summary>Gets or sets the explicit UTC affine origin.</summary>
    public DateTime OriginUtc { get; set; }

    /// <summary>Gets or sets the signed change numerator in ticks.</summary>
    public long ChangeTicks { get; set; }

    /// <summary>Gets or sets the positive elapsed tick denominator.</summary>
    public long ElapsedTicks { get; set; } = 1;
}

/// <summary>Stores structured elapsed-period recurrence data with explicit deletion on clear.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingUtcRule
{
    /// <summary>Gets or sets the unique rule identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning edge key.</summary>
    public long LinkId { get; set; }

    /// <summary>Gets or sets the first inclusive UTC boundary.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the first exclusive UTC boundary.</summary>
    public DateTime? EndUtc { get; set; }

    /// <summary>Gets or sets the positive elapsed recurrence period.</summary>
    public TimeSpan Period { get; set; }

    /// <summary>Gets or sets the optional logical occurrence limit.</summary>
    public long? Count { get; set; }

    /// <summary>Gets or sets the optional exclusive contribution end.</summary>
    public DateTime? UntilUtc { get; set; }
}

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

/// <summary>Cuts only the addressed UTC recurrence rule; sibling contributions remain independent.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingUtcExceptionRow
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete UTC rule identity.</summary>
    public long RuleId { get; set; }

    /// <summary>Gets or sets the inclusive exception start.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive exception end.</summary>
    public DateTime? EndUtc { get; set; }
}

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
