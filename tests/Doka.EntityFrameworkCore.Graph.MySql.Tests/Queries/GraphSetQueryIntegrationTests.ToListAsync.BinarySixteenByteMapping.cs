namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_BinarySixteenByteMapping_PreservesShortValuesInVisibleHiddenAndEntityOutputs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model
                    .Entity<BinaryOutputNode>()
                    .ToTable("BinaryOutputNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<BinaryOutputNode>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model
                    .Entity<BinaryOutputNode>()
                    .Property(row => row.Bytes)
                    .HasColumnType("varbinary(16)");

                model.HasGraph<BinaryOutputGraph>(graph =>
                {
                    graph
                        .HasIdentity("native.binary.output")
                        .IsDirected();

                    graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<BinaryOutputNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .HasEntity(row => row)
                        .DefaultOrder(order => order.Ascending(row => row.Bytes)));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        byte[][] original = [[128, 0], [0], [255], [1, 0]];

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            for (var index = 0; index < original.Length; index++)
            {
                seed.Add(
                    new BinaryOutputNode
                    {
                        Id = index + 1,
                        GraphId = 7,
                        Bytes = original[index],
                    });
            }

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<BinaryOutputGraph>()
            .InGraph(7)
            .Structural();

        var query = scope
            .Nodes
            .Join(
                context
                    .Set<BinaryOutputNode>()
                    .AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (_, row) => row.Bytes)
            .OrderBy(bytes => bytes);

        // Act
        var visible = await query.ToListAsync(cancellationToken);
        var entities = await scope
            .Nodes
            .SelectEntities<BinaryOutputNode>()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        var first = await scope
            .Nodes
            .Select(node => node.Key)
            .ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);

        var imported = scope
            .Nodes
            .Select(node => node.Key)
            .ImportPosition(first.After!.Export());

        var second = await scope
            .Nodes
            .Select(node => node.Key)
            .ToPageAsync(new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2), cancellationToken);

        // Assert
        Assert.Equal(s_expectedString0001008000Ff, visible.Select(Convert.ToHexString));
        Assert.Equal(original.Select(Convert.ToHexString), entities.Select(row => Convert.ToHexString(row.Bytes)));
        Assert.Equal(new long[] { 2, 4 }, first.Items);
        Assert.Equal(new long[] { 1, 3 }, second.Items);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_InstalledResultFrontiers_UseScopedRowsAndLeaveNoTemporaryOrOwnedRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("NativeSet"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var layout = scope.Binding.Descriptor.Workset;
        using var observation = database.Probe.Observe();

        // Act
        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1 || node.Key == 3)
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var count = await scope.Nodes.LongCountAsync(cancellationToken);
        var remaining = await context
            .Set<Dictionary<string, object>>(layout.OwnerEntityName)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(6, pairs.Count);
        Assert.Equal(6, count);
        Assert.Equal(0, remaining);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("NativeSetResultNext", StringComparison.Ordinal)
                && command.Sql.StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_InstalledResultSchemaDrift_RejectsWithoutATemporaryFallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("NativeSet"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE `NativeSetResultNext` MODIFY `K0` bigint NOT NULL DEFAULT 0",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => scope.Nodes.ToListAsync(cancellationToken));
        var hostCount = await context
            .Set<NativeNode>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(6, hostCount);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_OutputAndTraversalGraphKeys_KeepActualNativeInstanceEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                model
                    .Entity<AliasInstance>()
                    .ToTable("AliasInstances")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<AliasInstance>()
                    .Property(row => row.Id)
                    .HasMaxLength(64)
                    .UseCollation("utf8mb4_general_ci");

                model
                    .Entity<AliasNode>()
                    .ToTable("AliasNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<AliasNode>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model
                    .Entity<AliasNode>()
                    .Property(row => row.GraphId)
                    .HasMaxLength(64)
                    .UseCollation("utf8mb4_general_ci");

                model.HasGraph<AliasGraph>(graph =>
                {
                    graph
                        .HasIdentity("native.alias.output")
                        .IsDirected();

                    graph.Instances<AliasInstance>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<AliasNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new AliasInstance { Id = "alpha" });
            seed.Add(
                new AliasNode
                {
                    Id = 1,
                    GraphId = "alpha",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<AliasGraph>()
            .InGraph("ALPHA")
            .Structural();

        // Act
        var population = await scope
            .Nodes
            .Where(node => node.Graph.Key == "aLpHa")
            .ToListAsync(cancellationToken);

        var reachable = await scope
            .WhereTraversalNodes(node => node.Graph.Key == "aLpHa")
            .ReachableFrom(1)
            .IncludingAnchor()
            .Where(node => node.Graph.Key == "aLpHa")
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(population)
                .Key);

        Assert.Equal(
            "ALPHA",
            Assert.Single(population)
                .Graph.Key);

        Assert.Equal(
            1,
            Assert.Single(reachable)
                .Key);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
