namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task GetNodeAsync_ReadOnlyNodeResolution_NeverRepairsAMissingMappingEvenInAnOwnedTarget(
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
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken));

        var commands = database.Probe.Commands;
        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken);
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

        Assert.Equal(0L, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task GetNodeAsync_ExistingNodeIds_AreResolvedWithinEachActualRetainedGeneration(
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
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var source = operation.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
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
        var first = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            1UL,
            source,
            root,
            row,
            cancellationToken);

        var second = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            2UL,
            source,
            root,
            row,
            cancellationToken);

        var commands = database.Probe.Commands;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(first > 0);
        Assert.True(second > 0);
        Assert.NotEqual(first, second);
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task GetNodeAsync_NativeCollationAliases_ResolveTheSameExistingNodeIdWithoutReallocation(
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

        var source = Source(binding.Descriptor, original: false);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var original = await MySqlGraphCompactReferences.ResolveNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var (property, column) = NodeNameColumn(host, binding.Descriptor, source);

        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
            }} SET {{column}} = @alias
            """,
            [new MySqlGraphParameter("alias", property.GetRelationalTypeMapping(), "RESUME", false)],
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var id = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration.Value,
            source,
            root,
            row,
            cancellationToken);

        var commands = database.Probe.Commands;
        var alias = await StringAsync(
            host,
            $$"""SELECT {{column}} FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)}}""",
            cancellationToken);

        var collation = await StringAsync(
            host,
            """
            SELECT COLLATION_NAME FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'MapNodes' AND COLUMN_NAME = 'Name'
            """,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(original, id);
        Assert.Equal("RESUME", alias);
        Assert.NotEqual(FirstName, alias);
        Assert.Equal("utf8mb4_unicode_ci", collation);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static (IProperty Property, string Column) NodeNameColumn(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source
    )
    {
        var map = descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactNode);

        var index = source.Key!.Components.Single(component => component.Path[^1] is nameof(NodeKey.Name))
            .Index;

        var property =
            host.Model.FindEntityType(map.EntityName)!.FindProperty(
                "N" + index.ToString(CultureInfo.InvariantCulture))!;

        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(property.GetColumnName(StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        return (property, column);
    }
}
