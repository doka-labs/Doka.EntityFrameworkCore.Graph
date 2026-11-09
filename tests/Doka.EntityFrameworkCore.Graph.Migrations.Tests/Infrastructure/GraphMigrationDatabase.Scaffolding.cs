namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationDatabase
{
    /// <summary>Scaffolds a complete migration and compiles its real sources with the current snapshot.</summary>
    /// <param name="stage">The historical model to compare against the preceding generated snapshot.</param>
    /// <param name="name">The generated migration's descriptive name.</param>
    /// <param name="priorChain">The preceding generated migrations and snapshot, or null initially.</param>
    /// <param name="cancellationToken">Cancels compiler IO and its owned process without abandoning cleanup.</param>
    /// <returns>A complete compiled migration chain.</returns>
    public async Task<GraphMigrationChain> ScaffoldAsync(
        GraphMigrationStage stage,
        string name,
        GraphMigrationChain? priorChain,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var context = CreateContext(stage, priorChain?.Assembly);
        using var services = CreateDesignServices(context);
        var migration = services
            .GetRequiredService<IMigrationsScaffolder>()
            .ScaffoldMigration(name, "Graph.Generated", "Migrations", "C#");

        var sources = priorChain is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(priorChain.Sources, StringComparer.Ordinal);

        sources.Add(migration.MigrationId + ".cs", migration.MigrationCode);
        sources.Add(migration.MigrationId + ".Designer.cs", migration.MetadataCode);
        var compilationSources = new Dictionary<string, string>(sources, StringComparer.Ordinal)
        {
            ["GraphMigrationContextModelSnapshot.cs"] = migration.SnapshotCode,
        };

        using var compiler = new GraphCompilerDriver();
        var result = await compiler.CompileAsync(
            compilationSources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken);

        if (result.ExitCode is not 0)
        {
            throw new InvalidOperationException(
                "Actual scaffolded migration sources did not compile:\n" + result.Output);
        }

        var migrationIds = priorChain?.MigrationIds.ToList() ?? [];
        migrationIds.Add(migration.MigrationId);

        // WHY: Load bytes rather than retain a compiler-owned file handle; the temporary driver can then
        // remove every generated source and binary while the actual migration assembly remains available.
        var bytes = await File.ReadAllBytesAsync(result.AssemblyPath, cancellationToken);
        using var stream = new MemoryStream(bytes, writable: false);
        var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);

        return new GraphMigrationChain(stage, sources, migration.SnapshotCode, migrationIds, assembly);
    }

    /// <summary>Applies or reverses the actual generated chain through EF's migrator and migration history.</summary>
    /// <param name="chain">The complete compiled chain.</param>
    /// <param name="cancellationToken">Cancels the migration operation according to the provider contract.</param>
    /// <param name="target">An explicit migration identifier, or null for the chain's latest migration.</param>
    /// <returns>A task that completes after actual migration execution.</returns>
    public async Task MigrateAsync(
        GraphMigrationChain chain,
        CancellationToken cancellationToken,
        string? target = null
    )
    {
        await using var context = CreateContext(chain.Stage, chain.Assembly);

        try
        {
            await context
                .GetService<IMigrator>()
                .MigrateAsync(target, cancellationToken);
        }
        catch (Exception primary)
        {
            CaptureMigrationFailure(context, chain, primary);

            throw;
        }
    }

    private static void CaptureMigrationFailure(
        GraphMigrationContext context,
        GraphMigrationChain chain,
        Exception primary
    )
    {
        string? directoryPath = null;

        try
        {
            var directory = Directory.CreateTempSubdirectory("doka-graph-migration-failure-");
            directoryPath = directory.FullName;
            primary.Data["GraphMigrationArtifacts"] = directory.FullName;
            File.WriteAllText(Path.Combine(directory.FullName, "Snapshot.cs.txt"), chain.Snapshot);

            foreach (var (name, source) in chain.Sources)
            {
                File.WriteAllText(Path.Combine(directory.FullName, name + ".txt"), source);
            }

            TestContext.Current.TestOutputHelper?.WriteLine("Migration failure artifacts: " + directory.FullName);
            var previous = chain.MigrationIds.Count > 1
                ? chain.MigrationIds[^2]
                : Migration.InitialDatabase;

            var migrator = context.GetService<IMigrator>();
            File.WriteAllText(
                Path.Combine(directory.FullName, "latest-up.sql"),
                migrator.GenerateScript(previous, chain.MigrationIds[^1]));

            File.WriteAllText(
                Path.Combine(directory.FullName, "latest-down.sql"),
                migrator.GenerateScript(chain.MigrationIds[^1], previous));
        }
        catch (Exception diagnostic)
        {
            if (directoryPath is null)
            {
                return;
            }

            try
            {
                File.WriteAllText(
                    Path.Combine(directoryPath, "diagnostic-generation-error.txt"),
                    diagnostic.ToString());
            }
            catch (Exception)
            {
                // WHY: Capturing diagnostic IO or SQL-generation failure must never replace the migration failure.
            }
        }
    }

    private ServiceProvider CreateDesignServices(
        GraphMigrationContext context
    )
    {
        var services = new ServiceCollection();
        services.AddDbContextDesignTimeServices(context);
        var provider = Assembly.Load(context.Database.ProviderName!);
        var attribute = provider.GetCustomAttribute<DesignTimeProviderServicesAttribute>()
            ?? throw new InvalidOperationException("The actual provider declares no design-time services.");

        var type = provider.GetType(attribute.TypeName, throwOnError: true)!;
        var providerServices = (IDesignTimeServices)Activator.CreateInstance(type)!;
        providerServices.ConfigureDesignTimeServices(services);
        services.AddEntityFrameworkDesignTimeServices();

        // WHY: Keep EF's own monotonic ID generator alive across scaffolds in one chain. Independent
        // service roots must not reorder rapid migrations that share a wall-clock timestamp.
        _migrationIds ??= context.GetService<IMigrationsIdGenerator>();
        services.AddSingleton(_migrationIds);
        _configureDesignServices?.Invoke(services, context);

        return services.BuildServiceProvider();
    }
}
