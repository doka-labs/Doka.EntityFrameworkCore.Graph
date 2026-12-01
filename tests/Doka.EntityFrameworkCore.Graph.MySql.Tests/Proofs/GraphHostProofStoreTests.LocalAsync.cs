namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofStoreTests
{
    /// <summary>Rejects a different graph despite an otherwise shared binding and native session.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task LocalAsync_SourceAuthority_CannotRebindTheSameFrameToAnUnprotectedGraphOperand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (8)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `HostSaveOwners` (`Id`,`Revision`,`Incarnation`) VALUES (8,'other-owner',2001)""",
            cancellationToken);

        var access = context.Graph<GraphHostSaveTestModel.Graph>();
        var original = access
            .InGraph(7L)
            .Mutations()
            .Binding;

        var other = access
            .InGraph(8L)
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<long, long, SimpleEdgeKey<long>>(
            other,
            new SimpleEdgeKey<long>(11L, 11L, EdgeKind.Directed),
            new EdgeInput<long>(11L, 11L),
            default);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(original.Options, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            original.HostBinding,
            execution,
            facts,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(scope);
        await guard.ProtectAsync(ProofRequests(original.HostBinding, 7L), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.LocalAsync(scope, request, guard, cancellationToken);
        });

        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        guard.Complete(scope);

        // WHY: The Act phase deliberately closes guard and scope before await host.RollbackAsync(cancellationToken);
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the scope before the rollback and assertions; the using declaration only covers failure
        // paths.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(original.HostBinding, other.HostBinding);
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
