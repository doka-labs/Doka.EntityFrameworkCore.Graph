namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An actual host filter dependency selected through a DbSet property.</summary>
public sealed class NativeAccessRule
{
    /// <summary>Gets or sets the independent rule identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the tenant permitted to observe the node.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the permitted canonical node identity.</summary>
    public long NodeId { get; set; }
}
