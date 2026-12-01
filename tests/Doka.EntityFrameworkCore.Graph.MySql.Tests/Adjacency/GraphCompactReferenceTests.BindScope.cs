namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task BindScope_CompilerDeduplicatedDirectAliases_ShareOneActualNativeNodeMapping(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, aliases: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var sources = binding
            .Descriptor
            .Sources
            .Where(source => source.Kind
                is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        List<ulong> ids = [];
        using var observation = database.Probe.Observe();

        // Act
        foreach (var source in sources)
        {
            using var root = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                protection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var rows = await root.ReadAsync(execution, 8, cancellationToken);
            var row = Assert
                .IsType<MySqlGraphRows<object?[]>>(rows)[0];

            ids.Add(
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row,
                    cancellationToken));
        }

        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken);
        var inserts = database.Probe.Commands.Count(command => command.Sql.StartsWith(
            "INSERT INTO ",
            StringComparison.Ordinal));

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(2, sources.Length);
        Assert.Single(
            binding.Descriptor.Adjacency!.Endpoints,
            endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node);

        Assert.Equal(ids[0], ids[1]);
        Assert.True(ids[0] > 0);
        Assert.Equal(1L, count);
        Assert.Equal(1, inserts);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task BindScope_LiteralNodeFamiliesWithOnePhysicalRow_KeepDistinctFullCanonicalMaps(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, families: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var sources = binding
            .Descriptor
            .Sources
            .Where(candidate => candidate.Kind
                is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        List<ulong> ids = [];
        List<object?> physical = [];

        // Act
        foreach (var source in sources)
        {
            using var root = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                protection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var rows = await root.ReadAsync(execution, 8, cancellationToken);
            var row = Assert
                .IsType<MySqlGraphRows<object?[]>>(rows)[0];

            physical.Add(root.Value(row, source.Metadata.FindProperty(nameof(NodeRow.Physical))!));
            ids.Add(
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row,
                    cancellationToken));
        }

        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(2, sources.Length);
        Assert.Equal(physical[0], physical[1]);
        Assert.NotEqual(ids[0], ids[1]);
        Assert.All(ids, id => Assert.True(id > 0));
        Assert.Equal(2L, count);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
