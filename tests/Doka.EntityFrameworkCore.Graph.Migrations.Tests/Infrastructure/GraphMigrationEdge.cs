namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Represents an application-owned edge preserved across migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationEdge
{
    /// <summary>Gets or sets the application-assigned edge identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the owning graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the source node identity.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the target node identity.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets application data that must survive schema evolution.</summary>
    public string Payload { get; set; } = string.Empty;
}
