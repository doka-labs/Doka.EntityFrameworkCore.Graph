namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Represents an application-owned graph instance preserved across migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationInstance
{
    /// <summary>Gets or sets the stable graph identity.</summary>
    public long Id { get; set; }
}
