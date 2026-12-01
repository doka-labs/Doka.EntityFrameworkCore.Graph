namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofStoreTests
{
    /// <summary>Preserves native utf8mb4 aliases while binding all roots to one real operation operand.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task OpenSourceReadAsync_SourceAuthority_UsesNativeCaseInsensitiveScopeAndOneBorrowedOperand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureText,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `TextProofOwners` (`Id`,`Revision`,`Incarnation`) VALUES ('Main','opaque',1001)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `TextProofNodes` (`GraphId`,`Id`) VALUES ('Main',11)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<TextGraph>()
            .InGraph("mAiN")
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<string, long, SimpleEdgeKey<long>>(
            binding,
            new SimpleEdgeKey<long>(11L, 11L, EdgeKind.Directed),
            new EdgeInput<long>(11L, 11L),
            default);

        var execution = new GraphExecutionScope(binding.Options, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(scope);
        await guard.ProtectAsync(ProofRequests(binding.HostBinding, "MAIN"), cancellationToken);
        using var protection = await MySqlGraphWriteProtection.LocalAsync(scope, request, guard, cancellationToken);
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);

        // Act
        var read = await guard.OpenSourceReadAsync(protection, source, cancellationToken);
        var page = await guard.ObserveSourceBeforeAsync(
            read,
            [new MySqlGraphHostDomainProtection.SourceAddress(source, ["Main", 11L])],
            cancellationToken);

        var participates = page.Participates(0);
        var sameOperand = ReferenceEquals(protection.GraphKey, read.GraphOperand);
        page.Dispose();
        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        guard.Complete(scope);

        // WHY: The Act phase deliberately closes protection, guard and scope before await
        // host.RollbackAsync(cancellationToken); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();

        // WHY: Act closes the guard before the rollback and assertions; the using declaration only covers failure
        // paths.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the scope before the rollback and assertions; the using declaration only covers failure
        // paths.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(participates);
        Assert.True(sameOperand);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
