namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores the complete Host graph address.</summary>
public sealed class FeatureInstance
{
    /// <summary>Gets or sets the tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the graph.</summary>
    public long Graph { get; set; }
}
