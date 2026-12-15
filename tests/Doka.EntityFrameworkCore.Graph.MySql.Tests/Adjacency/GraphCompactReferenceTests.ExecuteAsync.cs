namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ExecuteAsync_GeneratedMaps_KeepTheirCompleteNativePhysicalWitnessForeignKey(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == Role(original));
        var property = PhysicalWitness(binding.Descriptor.Adjacency, source, original);
        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(property.GetColumnName(StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            $$"""UPDATE {{Table(host, binding.Descriptor, Role(original))}} SET {{column}} = @missing""",
            [
                new MySqlGraphParameter(
                    "missing",
                    property.GetRelationalTypeMapping(),
                    new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                    false),
            ],
            cancellationToken));

        var native = await UnsignedAsync(
            host,
            $$"""
            SELECT `{{(original ? "Original" : "Node")}}`
            FROM {{Table(host, binding.Descriptor, Role(original))}}
            """,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            1452,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(id, native);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static IProperty PhysicalWitness(
        GraphAdjacencyDescriptor adjacency,
        GraphSourceDescriptor source,
        bool original
    )
    {
        IReadOnlyList<GraphPropertyDescriptor> principal;
        IReadOnlyList<GraphPropertyDescriptor> witness;

        if (original)
        {
            var selected = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));

            principal = selected.ScopedPrincipalTuple;
            witness = selected.WitnessTuple;
        }
        else
        {
            var selected = adjacency.Endpoints.Single(candidate => candidate.Side is GraphAdjacencyEndpointSide.Node);

            principal = selected.PrincipalTuple;
            witness = selected.WitnessTuple;
        }

        var position = principal
            .Select((property, index) => (property, index))
            .Single(pair => pair.property.Name is nameof(NodeRow.Physical))
            .index;

        return witness[position].Metadata;
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ExecuteAsync_ASparseSourceSelector_CannotSubstituteForTheOtherFullOriginalWitness(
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

        var id = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var other = binding.Descriptor.Adjacency!.Originals.Single(candidate
            => !candidate.SourcePaths.Contains(source.Path));

        var role = binding.Descriptor.Adjacency.Tables.Single(table
            => table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var mapping = host.Model.FindEntityType(role.EntityName)!.FindProperty("Source")!.GetRelationalTypeMapping();

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)
            }} SET `Source` = @other
            """,
            [new MySqlGraphParameter("other", mapping, other.Slot, false)],
            cancellationToken));

        var native = await UnsignedAsync(
            host,
            $$"""SELECT `Original` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            database.Target.IsMariaDb
                ? 4025
                : 3819,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(id, native);
        Assert.True(facts.CompletionValidated);
    }
}
