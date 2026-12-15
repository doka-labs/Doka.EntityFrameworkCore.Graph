namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    private static void ConfigureCollisionGraph(
        ModelBuilder model
    )
    {
        ConfigureLiteralStorage(model);
        var alternate = model
            .Entity<OtherNode>()
            .ToTable("OtherNodes")
            .UseStorageEngine("InnoDB");

        alternate.HasKey(row => new
        {
            row.Partition,
            row.StorageId,
        });

        alternate
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        alternate
            .Property(row => row.Partition)
            .ValueGeneratedNever();

        alternate
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model.HasGraph<CollisionGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceFixture.Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.HostNodes<OtherNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<MaintenanceFixture.Original>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasEdgeKey(row => row.StorageId));
        });
    }

    private async Task<NativeDatabase> CreateAliasDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigureLiteralStorage(model);
                model.HasGraph<AliasGraph>(graph =>
                {
                    graph
                        .IsDirected()
                        .IsMultigraph();

                    graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
                    graph.Nodes<MaintenanceFixture.Node>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .WhereSource(row => row.Enabled));

                    graph.HostNodes<MaintenanceFixture.Node>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .WhereSource(row => row.Enabled));

                    graph.Edges<MaintenanceFixture.Original>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To)
                        .HasEdgeKey(row => row.StorageId));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
                VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
                (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok')
                """,
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
                VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', 'D', 1)
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void ConfigureUnicodeLiteralGraph(
        ModelBuilder model
    )
    {
        ConfigureLiteralStorage(model);
        var key = GraphKey.Components(
            (UnicodeNodeKey value) => new
            {
                value.Family,
                value.Id,
            },
            parts => new UnicodeNodeKey(parts.Family, parts.Id));

        model.HasGraph<UnicodeLiteralGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceFixture.Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Family = "R\u00e9sum\u00e9",
                        row.Id,
                    })
                .WhereSource(row => row.Enabled));

            graph.Edges<MaintenanceFixture.Original>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(
                    key,
                    row => new
                    {
                        Family = "RESUME",
                        Id = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Family = "RESUME",
                        Id = row.To,
                    })
                .HasEdgeKey(row => row.StorageId));
        });
    }

    private static void ConfigureLiteralGraph(
        ModelBuilder model
    )
    {
        ConfigureLiteralStorage(model);
        var key = GraphKey.Components(
            (LiteralNodeKey value) => new
            {
                value.Family,
                value.Id,
            },
            parts => new LiteralNodeKey(parts.Family, parts.Id));

        model.HasGraph<LiteralGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceFixture.Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Family = (byte)3,
                        row.Id,
                    })
                .WhereSource(row => row.Enabled));

            graph.Edges<MaintenanceFixture.Original>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(
                    key,
                    row => new
                    {
                        Family = (byte)3,
                        Id = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Family = (byte)3,
                        Id = row.To,
                    })
                .HasEdgeKey(row => row.StorageId));
        });
    }

    private static void ConfigureLiteralStorage(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<MaintenanceFixture.Instance>()
            .ToTable("MaintGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<MaintenanceFixture.Instance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<MaintenanceFixture.Node>()
            .ToTable("MaintNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<MaintenanceFixture.Node>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<MaintenanceFixture.Node>()
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<MaintenanceFixture.Original>()
            .ToTable("MaintOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.From)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.To)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.Kind)
            .HasMaxLength(1)
            .IsRequired();
    }

    private static async ValueTask DrainNodeScopeAsync(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        MySqlGraphMutationTable table,
        bool wide,
        CancellationToken cancellationToken
    )
    {
        var scope = new Dictionary<IProperty, object?>
        {
            [source.GraphKey!.Properties.Single()
                .Metadata] = 7L,
        };

        var index = await MySqlGraphNativeIndexQualification.QualifyIndexAsync(
            frame,
            table,
            scope.Keys.ToArray(),
            cancellationToken);

        MySqlGraphNativeProtectionRead? read = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphNativeProtectionRead.OpenAsync(
                frame,
                table,
                wide
                    ? table.Properties
                    : null,
                scope,
                index,
                MySqlGraphWriterLock.Update,
                cancellationToken);

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                frame.Execution.AcquireTransition();
                frame.Execution.Checkpoint(cancellationToken);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup.DisposeAsync(frame.Boundary, read, failure);
        GraphReadCleanup.Throw(failure);
        await (read ?? throw new InvalidOperationException("The authentic reference read was not created."))
            .CompleteAsync(cancellationToken);
    }

    // WHY: Mapped text adds charset roundtrip predicates before the actual native equality.
    private static bool IsLiteralEquality(
        string sql
    ) => sql.StartsWith("SELECT (", StringComparison.Ordinal)
        && sql.Contains("@literal0", StringComparison.Ordinal)
        && sql.Contains("<=>", StringComparison.Ordinal);

    private static async Task InitializeAsync(
        NativeContext context,
        bool named,
        CancellationToken cancellationToken
    )
    {
        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
    }

    private static async Task<(bool BeforeValid, long Findings, bool AfterValid,
        bool HasNodeTarget, bool HasEdgeTarget)> RepairAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var before = await graph.ValidateAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var after = await graph.ValidateAsync(cancellationToken);

        return (before.IsValid,
            before.TotalFindingCount.Value
            ?? throw new InvalidOperationException("Completed native validation must report its actual finding count."),
            after.IsValid,
            before.Findings.Any(finding => finding.Target is GraphIssueTarget<long, string, TEdgeKey>.Node),
            before.Findings.Any(finding => finding.Target is GraphIssueTarget<long, string, TEdgeKey>.Edge));
    }
}
