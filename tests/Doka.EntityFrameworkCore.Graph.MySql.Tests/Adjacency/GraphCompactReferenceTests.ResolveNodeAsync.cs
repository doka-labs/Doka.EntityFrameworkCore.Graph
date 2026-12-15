namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task ResolveNodeAsync_ASeparatelyBoxedScope_CannotLendAnotherRootsInternalProvenance(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);

        // WHY: These are real current rows, but this cursor was not lent the protection's operand.
        // Value equality remains valid publicly; this internal scope authority must be borrowed explicitly.
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCompactReferences.ResolveNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken));

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task ResolveNodeAsync_AForeignGeneration_IsRejectedBeforeAnyCompactMapIo(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => await MySqlGraphCompactReferences.ResolveNodeAsync(
                protection,
                999UL,
                source,
                root,
                row,
                cancellationToken));

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task ResolveNodeAsync_MissingCovered_IsolateMapsAreReportedAsCorruptionWithoutAutomaticRepair(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        var source = operation.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var nameIndex = source.Key!.Components.Single(component => component.Path[^1] is nameof(NodeKey.Name))
            .Index;

        var map = operation.Binding.Descriptor.Adjacency!.Tables.Single(table
            => table.Role is GraphAdjacencyTableRole.CompactNode);

        var metadata = host.Model.FindEntityType(map.EntityName)!;
        var nameProperty = metadata.FindProperty("N" + nameIndex.ToString(CultureInfo.InvariantCulture))!;
        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(nameProperty.GetColumnName(StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        // WHY: Corrupt only the isolated mapping; the first/required pair still has healthy maps,
        // allowing the local factory to reach B2's explicit covered-isolate read contract.
        await ExecuteAsync(
            host,
            $$"""
            DELETE FROM {{
                Table(
                    host,
                    operation.Binding.Descriptor,
                    GraphAdjacencyTableRole.CompactNode)
            }} WHERE `Generation` = 1 AND {{column}} = @name
            """,
            [new MySqlGraphParameter("name", nameProperty.GetRelationalTypeMapping(), IsolateName, false)],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)
            .Rows
            .Single(row => Equals(root.Value(row, source.Metadata.FindProperty(nameof(NodeRow.Physical))!), s_isolate));

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveNodeAsync(
                protection,
                1UL,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
    }
}
