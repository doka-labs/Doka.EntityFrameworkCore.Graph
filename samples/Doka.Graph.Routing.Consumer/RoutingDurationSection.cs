namespace Doka.Graph.Routing.Consumer;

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
