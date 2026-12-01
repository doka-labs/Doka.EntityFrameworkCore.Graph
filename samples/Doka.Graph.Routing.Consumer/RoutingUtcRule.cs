namespace Doka.Graph.Routing.Consumer;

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
