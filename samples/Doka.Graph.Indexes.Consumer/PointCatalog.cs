namespace Doka.Graph.Indexes.Consumer;

/// <summary>Owns one independent catalog without inheriting any graph base class.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PointCatalog
{
    /// <summary>Gets or sets the complete graph-instance identity.</summary>
    public long Id { get; set; }
}
