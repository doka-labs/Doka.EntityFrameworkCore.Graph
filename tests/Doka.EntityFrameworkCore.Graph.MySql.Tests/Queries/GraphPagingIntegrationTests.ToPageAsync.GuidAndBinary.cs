namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_GuidAndBinary_SeekFollowActualNativeOrderWithoutClrComparison(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureBinaryOrder,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        Guid[] identities =
        [
            Guid.Parse("00000100-0000-0000-0000-000000000001"),
            Guid.Parse("00000001-0000-0000-0000-000000000001"),
            Guid.Parse("00010000-0000-0000-0000-000000000001"),
            Guid.Parse("01000000-0000-0000-0000-000000000001"),
        ];

        byte[][] binary = [[128, 0], [0], [255], [1, 0]];

        for (var index = 0; index < identities.Length; index++)
        {
            var entry = context.Add(
                new NativeJoinedNode
                {
                    GraphId = 7,
                    PublicId = identities[index],
                });

            entry.Property<byte[]>("SortBytes")
                .CurrentValue = binary[index];
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var nativeGuidOrder = await context
            .Set<NativeJoinedNode>()
            .OrderBy(row => row.PublicId)
            .Select(row => row.PublicId)
            .ToListAsync(cancellationToken);

        var nativeBinaryOrder = await context
            .Set<NativeJoinedNode>()
            .OrderBy(row => EF.Property<byte[]>(row, "SortBytes"))
            .Select(row => row.PublicId)
            .ToListAsync(cancellationToken);

        var scope = context
            .Graph<NativeJoinedGraph>()
            .InGraph(7)
            .Structural();

        var guids = scope.Nodes.Select(node => node.Key);
        var bytes = scope
            .Nodes
            .Join(
                context.Set<NativeJoinedNode>(),
                node => node.Key,
                row => row.PublicId,
                (node, row) => row)
            .OrderBy(row => EF.Property<byte[]>(row, "SortBytes"))
            .Select(row => row.PublicId);

        using var observation = database.Probe.Observe();

        // Act
        var guidFirst = await guids.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);
        var guidNext = await guids.ToPageAsync(
            new GraphPageRequest.Seek(guidFirst.After, SeekDirection.Forward, 2),
            cancellationToken);

        var binaryFirst = await bytes.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);
        var imported = bytes.ImportPosition(binaryFirst.After!.Export());
        var binaryNext = await bytes.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2),
            cancellationToken);

        var binaryPrevious = await bytes.ToPageAsync(
            new GraphPageRequest.Seek(binaryNext.Before, SeekDirection.Backward, 2),
            cancellationToken);

        // Assert
        Assert.Equal(nativeGuidOrder.Take(2), guidFirst.Items);
        Assert.Equal(nativeGuidOrder.Skip(2), guidNext.Items);
        Assert.Equal(nativeBinaryOrder.Take(2), binaryFirst.Items);
        Assert.Equal(nativeBinaryOrder.Skip(2), binaryNext.Items);
        Assert.Equal(binaryFirst.Items, binaryPrevious.Items);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_ConvertedScalarIdentity_RoundtripsThroughItsDeclaredPrimitiveCodec(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        context.AddRange(
            new NativeConvertedNode
            {
                GraphId = 7,
                Id = new NativeCode("alpha"),
            },
            new NativeConvertedNode
            {
                GraphId = 7,
                Id = new NativeCode("Beta"),
            },
            new NativeConvertedNode
            {
                GraphId = 7,
                Id = new NativeCode("gamma"),
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .OrderByDescending(node => node.Key)
            .Select(node => node.Key);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);
        var imported = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(new[] { new NativeCode("gamma") }, first.Items);
        Assert.Equal(new[] { new NativeCode("Beta"), new NativeCode("alpha") }, next.Items);
        Assert.Equal(3, next.TotalCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_CompositeIdentity_KeepsAllHiddenComponentsAfterDuplicateProjection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(
            new NativeCompositeInstance
            {
                Tenant = 3,
                Graph = 7,
            });

        foreach (var kind in new[] { 1, 2 })
        {
            context.Add(
                new NativeCompositeNode
                {
                    Tenant = 3,
                    Graph = 7,
                    Kind = kind,
                    Local = "a",
                });

            context.Add(
                new NativeCompositeNode
                {
                    Tenant = 3,
                    Graph = 7,
                    Kind = kind,
                    Local = "b",
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(3, 7))
            .Structural()
            .Nodes
            .Select(node => node.Key.Local);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var imported = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(s_expectedStringAb, first.Items);
        Assert.Equal(s_expectedStringAb, next.Items);
        Assert.Equal(4, first.TotalCount);
        Assert.Equal(4, next.TotalCount);
        Assert.NotEqual(first.After.Export(), next.After!.Export());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
