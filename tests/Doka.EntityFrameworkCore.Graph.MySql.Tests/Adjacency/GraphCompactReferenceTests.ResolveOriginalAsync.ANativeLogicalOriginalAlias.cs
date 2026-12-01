namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(NamedOriginalLayouts))]
    public async Task ResolveOriginalAsync_ANativeLogicalOriginalAlias_ReusesTheCompleteScopedMapWithoutRewritingIt(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: true, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named: true);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original: true);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        var first = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var index = source.Key!.Components.Single(component => component.Path[^1] is nameof(OriginalKey.Name))
            .Index;

        var property = host.Model.FindEntityType(map.EntityName)!
            .FindProperty("L" + index.ToString(CultureInfo.InvariantCulture))!;

        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                property.GetColumnName(
                    StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)
            }} SET {{column}} = @alias
            """,
            [new MySqlGraphParameter("alias", property.GetRelationalTypeMapping(), "EDGE", false)],
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var repeated = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration.Value,
            source,
            root,
            row,
            cancellationToken);

        var commands = database.Probe.Commands;
        var actual = await StringAsync(
            host,
            $$"""SELECT {{column}} FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(first, repeated);
        Assert.Equal("EDGE", actual);
        Assert.NotEqual(s_originalName, actual);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
