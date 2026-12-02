namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A mapped composite graph population.</summary>
public sealed class NativeCompositeInstance : INativeHostEntity
{
    /// <summary>Gets or sets the tenant component.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the local graph component.</summary>
    public long Graph { get; set; }
}
