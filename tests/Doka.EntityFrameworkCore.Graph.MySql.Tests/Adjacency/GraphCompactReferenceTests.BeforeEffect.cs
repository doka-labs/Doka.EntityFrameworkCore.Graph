namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task BeforeEffect_ARealNewOriginal_IsCorrelatedToTheHeldIdentityInEveryRetainedGeneration(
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
        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

        // Act
        protection.BeforeEffect();
        await PutOriginalAsync(host, s_originalName, cancellationToken);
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
            1UL,
            source,
            root,
            row,
            cancellationToken);

        var second = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            2UL,
            source,
            root,
            row,
            cancellationToken);

        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Empty(protection.Originals);
        Assert.True(first > 0);
        Assert.True(second > 0);
        Assert.NotEqual(first, second);
        Assert.Equal(2L, count);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
