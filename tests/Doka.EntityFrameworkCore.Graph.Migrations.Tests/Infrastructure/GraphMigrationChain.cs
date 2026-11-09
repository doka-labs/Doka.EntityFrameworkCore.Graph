namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Retains complete scaffolded migration sources and their actual compiled EF assembly.</summary>
public sealed class GraphMigrationChain
{
    internal GraphMigrationChain(
        GraphMigrationStage stage,
        IReadOnlyDictionary<string, string> sources,
        string snapshot,
        IReadOnlyList<string> migrationIds,
        Assembly assembly
    )
    {
        Stage = stage;
        Sources = sources;
        Snapshot = snapshot;
        MigrationIds = migrationIds;
        Assembly = assembly;
    }

    /// <summary>Gets the latest historical model version represented by the snapshot.</summary>
    public GraphMigrationStage Stage { get; }

    /// <summary>Gets complete generated migration and metadata sources, excluding the replaceable snapshot.</summary>
    public IReadOnlyDictionary<string, string> Sources { get; }

    /// <summary>Gets the actual latest generated snapshot source.</summary>
    public string Snapshot { get; }

    /// <summary>Gets generated migration identifiers in chain order.</summary>
    public IReadOnlyList<string> MigrationIds { get; }

    /// <summary>Gets the compiled assembly consumed by EF's actual migration assembly service.</summary>
    public Assembly Assembly { get; }

    /// <summary>Constructs a generated migration through the actual provider's migrations assembly.</summary>
    /// <param name="context">A context configured with this chain's assembly.</param>
    /// <param name="index">The zero-based generated migration position.</param>
    /// <returns>The generated migration and its real Up and Down operations.</returns>
    public Migration GetMigration(
        DbContext context,
        int index
    )
    {
        var migrations = context.GetService<IMigrationsAssembly>();

        return migrations.CreateMigration(migrations.Migrations[MigrationIds[index]], context.Database.ProviderName!);
    }
}
