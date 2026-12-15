namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task Add_GeneratedNodeMaps_PreserveIsolatesAndReuseTheirUnsignedNativeIdentity(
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
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        List<ulong> generated = [];
        using var observation = database.Probe.Observe();

        // Act
        for (var index = 0; index < batch.Count; index++)
        {
            generated.Add(
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    batch[index],
                    cancellationToken));
        }

        var repeated = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            batch[0],
            cancellationToken);

        var inserts = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal))
            .ToArray();

        var nodeCount = await CountAsync(
            host,
            binding.Descriptor,
            GraphAdjacencyTableRole.CompactNode,
            cancellationToken);

        var arcCount = await CountAsync(
            host,
            binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT SUM(`CoverageValidated`) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        var rowCount = batch.Count;
        batch.Dispose();

        // WHY: Release compact source/protection ownership before frame compensation or completion and retained-state
        // checks.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // WHY: Protection is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(2, rowCount);
        Assert.Equal(
            2,
            generated
                .Distinct()
                .Count());

        Assert.All(generated, value => Assert.True(value > 0));
        Assert.Equal(generated[0], repeated);
        Assert.Equal(2L, nodeCount);
        Assert.Equal(0L, arcCount);
        Assert.Equal(0L, coverage);
        Assert.Equal(2, inserts.Length);
        Assert.All(inserts, command => Assert.DoesNotContain("`Node`", command.Sql, StringComparison.Ordinal));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("LAST_INSERT_ID", StringComparison.OrdinalIgnoreCase));

        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
