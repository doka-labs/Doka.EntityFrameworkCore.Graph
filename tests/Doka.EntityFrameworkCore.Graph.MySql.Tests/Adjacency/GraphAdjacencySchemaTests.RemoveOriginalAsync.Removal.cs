namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Withdraws derived participation while preserving physical Host rows and isolated-node maps.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_Removal_WithdrawsDerivedParticipationWhileTheOriginalAndIsolatedNodesSurvive(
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);

        // WHY: Capture participation before the Host transition; the original row and physical
        // endpoint principals survive. Named removal must not invent caller endpoint requirements.
        await ExecuteAsync(host, "UPDATE `StoreOriginalB` SET `Enabled` = 0 WHERE `Graph` = 7", cancellationToken);

        if (named)
        {
            await ExecuteAsync(host, "UPDATE `StoreNodes` SET `Enabled` = 0 WHERE `Graph` = 7", cancellationToken);
        }

        // Act
        await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken);

        var arcs = await CountAsync(
            host,
            operation.Binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        var owners = named
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.MultiOwner,
                cancellationToken)
            : 0;

        var maps = layout is "originals" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactOriginal,
                cancellationToken)
            : 0;

        var nodes = layout is "nodes" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactNode,
                cancellationToken)
            : 0;

        var surviving = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 7 AND `Enabled` = 0",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0, arcs);
        Assert.Equal(0, owners);
        Assert.Equal(0, maps);
        Assert.Equal(
            layout is "nodes" or "both"
                ? 6
                : 0,
            nodes);

        Assert.Equal(1, surviving);
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);

        if (named)
        {
            Assert.Null(protection.From);
            Assert.Null(protection.To);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects a current source root that does not own the exact protected-before snapshot.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_Removal_RejectsASeparateCurrentRootThatDoesNotOwnTheProtectedBeforeSnapshot(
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var source = FixtureSingle(protection.Originals)
            .Source;

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            source,
            root,
            row,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The unowned snapshot was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.Equal(4, count);
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    /// <summary>
    /// Detects a missing retained nonself orientation before dispatching derived deletion.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_AMissingRetainedNonselfOrientation_IsRejectedBeforeDerivedRemoval(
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
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        await ExecuteAsync(
            host,
            $$"""
            DELETE FROM {{Table(host, operation.Binding.Descriptor, role)}}
            WHERE `Generation` = 1 AND `Orientation` = 1
            """,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        var count = await CountAsync(host, operation.Binding.Descriptor, role, cancellationToken);
        var missing = failure ?? new InvalidOperationException("A corrupt partial relation was accepted.");
        await frame.CompensateAsync(missing, CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(3, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Deletes derived rows before the original while retaining the complete relation in another scope.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_ExplicitDerivedRemoval_PrecedesExactOriginalDeleteAndPreservesAnotherScope(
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
        var otherScope = new ScopeKey(2, 11, 8);
        await SeedCoveredAsync(host, CreateBinding(host, named, otherScope), cancellationToken, otherScope);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        // Act
        await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken);

        var remainingBeforeOriginalDelete = await ScalarAsync(
            host,
            $$"""SELECT COUNT(*) FROM {{Table(host, operation.Binding.Descriptor, role)}} WHERE `S2` = 7""",
            cancellationToken);

        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = """
            DELETE FROM `StoreOriginalB` WHERE `Graph` = 7 AND `Tenant` = 11 AND `Physical` = @physical
            """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "physical";
            parameter.Value = s_original.ToString();
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var otherArcs = await ScalarAsync(
            host,
            $$"""SELECT COUNT(*) FROM {{Table(host, operation.Binding.Descriptor, role)}} WHERE `S2` = 8""",
            cancellationToken);

        var otherOriginal = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 8",
            cancellationToken);

        var removedOriginal = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 7",
            cancellationToken);

        var maps = layout is "originals" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactOriginal,
                cancellationToken)
            : 0;

        var nodes = layout is "nodes" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactNode,
                cancellationToken)
            : 0;

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0, remainingBeforeOriginalDelete);
        Assert.Equal(0, removedOriginal);
        Assert.Equal(1, otherOriginal);
        Assert.Equal(4, otherArcs);
        Assert.Equal(
            layout is "originals" or "both"
                ? 2
                : 0,
            maps);

        Assert.Equal(
            layout is "nodes" or "both"
                ? 12
                : 0,
            nodes);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
