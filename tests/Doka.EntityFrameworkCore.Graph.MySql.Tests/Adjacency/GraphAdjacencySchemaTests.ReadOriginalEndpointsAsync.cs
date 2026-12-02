namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>
    /// Releases repeated bounded principal owners while retaining independent original snapshots.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task
        ReadOriginalEndpointsAsync_RepeatedTemporaryEndpointOwners_PreserveIndependentlyHeldOriginalWitnesses(
            string target,
            string layout,
            bool named
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: true);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        var before = FixtureRetained(execution);
        List<(object? Physical, long? Retained)> results = [];
        var physical = original.Source.Metadata.FindProperty(nameof(OriginalB.Physical))
            ?? throw new InvalidOperationException("The original fixture lost its physical key.");

        // Act
        for (var index = 0; index < 16; index++)
        {
            using (await protection.ReadOriginalEndpointsAsync(
                original.Source,
                original.Root,
                original.Values,
                cancellationToken))
            {
                // WHY: Each iteration deliberately ends the temporary owner before examining the
                // independent protected original and actual retained ledger.
            }

            results.Add((original.Value(physical), execution.RetainedRecords));
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(16, results.Count);
        Assert.All(
            results,
            result =>
            {
                Assert.Equal(s_original, Assert.IsType<Guid>(result.Physical));
                Assert.Equal(before, result.Retained);
            });

        Assert.Equal(before, execution.RetainedRecords);
        Assert.Same(original, Assert.Single(protection.Originals));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Reuses the actual complete physical scope barrier while preserving every current principal read.
    /// </summary>
    [Theory]
    [MemberData(nameof(EndpointBindings))]
    public async Task
        ReadOriginalEndpointsAsync_BootstrapScopeProtection_AvoidsRedundantEndpointGuardsButKeepsCurrentAdmissionReads(
            string target,
            string layout,
            bool named,
            string mode
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken, mode: mode);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var setup = database.Probe.Commands.ToArray();
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        var physical = host
                .Model
                .FindEntityType(typeof(NodeRow))
                ?.FindProperty(nameof(NodeRow.Physical))
            ?? throw new InvalidOperationException("The actual node fixture lost its physical identity.");

        var guardPrefix = $$"""
            FROM `StoreNodes` {{(database.Target.IsMariaDb ? "FORCE INDEX" : "USE INDEX")}} (
            """;

        var before = FixtureRetained(execution);
        using var observation = database.Probe.Observe();
        object? from;
        object? to;

        // Act
        using (var principals = await protection.ReadOriginalEndpointsAsync(source, root, row, cancellationToken))
        {
            from = principals.From.Value(physical);
            to = principals.To.Value(physical);
        }

        var commands = database.Probe.Commands.ToArray();
        var catalogs = commands.Count(command => command.Sql.StartsWith(
                "SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,",
                StringComparison.Ordinal)
            && command.Sql.Contains("FROM information_schema.STATISTICS ", StringComparison.Ordinal));

        var guards = commands.Count(command => command.Sql.Contains(guardPrefix, StringComparison.Ordinal));

        var captures = commands.Count(command => command.Sql.Contains(" FROM (\n", StringComparison.Ordinal)
            && command.Sql.Contains("FROM `StoreNodes` AS p WHERE (", StringComparison.Ordinal));

        var after = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Contains(
            setup,
            command => command.Sql.Contains(
                    guardPrefix,
                    StringComparison.Ordinal)
                && command.Sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal));

        Assert.Equal(0, catalogs);
        Assert.Equal(0, guards);
        Assert.Equal(
            mode is "aliases"
                ? 4
                : 2,
            captures);

        Assert.Equal(s_first, Assert.IsType<Guid>(from));
        Assert.Equal(s_second, Assert.IsType<Guid>(to));
        Assert.Equal(before, after);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
