namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Represents an application-owned node preserved across migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationNode
{
    /// <summary>Gets or sets the application-assigned node identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the owning graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets application data that must survive schema evolution.</summary>
    public string Payload { get; set; } = string.Empty;
}
