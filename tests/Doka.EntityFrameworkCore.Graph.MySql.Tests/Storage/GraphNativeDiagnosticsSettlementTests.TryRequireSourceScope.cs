namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeDiagnosticsSettlementTests
{
    /// <summary>A completed same-table prefix cannot authorize another graph operand on the same frame.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task TryRequireSourceScope_ForeignCatalogReceipt_CannotReplaceTheCurrentGraphScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(target, null, false, false, cancellationToken);
        await using var context = database.CreateContext();
        context.AddRange(new NativeGraphInstance { Id = 702L }, new NativeGraphInstance { Id = 703L });
        await context.SaveChangesAsync(cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var first = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 702L, cancellationToken);
        using var second = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 703L, cancellationToken);
        var source = binding.Descriptor.Sources.First(value => value.Kind is GraphSourceKind.Instance);
        var firstProtection = first.Protection;
        var secondProtection = second.Protection;
        var original = secondProtection.TryRequireSourceScope(source);
        var prefix = firstProtection.TryRequireSourceScope(source);
        Assert.NotNull(original);
        Assert.NotNull(prefix);
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        prefix.RequireCurrent(frame, table);
        var firstCatalog = PrivateField(firstProtection, "_sourceWitnesses");
        var secondCatalog = PrivateField(secondProtection, "_sourceWitnesses");
        var firstWitnesses = Assert.IsType<IDictionary>(PrivateField(firstCatalog, "_witnesses"), exactMatch: false);

        var secondWitnesses = Assert.IsType<IDictionary>(PrivateField(secondCatalog, "_witnesses"), exactMatch: false);

        var ownWitness = secondWitnesses[source];
        Exception? failure;

        // Act
        try
        {
            // WHY: Inject the genuine same-frame/same-table receipt through the private memo,
            // bypassing only acquisition. The public consumption boundary must still reject it.
            secondWitnesses[source] = firstWitnesses[source];
            failure = Record.Exception(() => secondProtection.TryRequireSourceScope(source));
        }
        finally
        {
            secondWitnesses[source] = ownWitness;
        }

        Assert.Same(original, secondProtection.TryRequireSourceScope(source));

        // WHY: Release second and first before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();

        // WHY: The first owner is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        await frame.CompleteAsync(cancellationToken);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.CloseCompleted);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(boundary.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
    }
}
