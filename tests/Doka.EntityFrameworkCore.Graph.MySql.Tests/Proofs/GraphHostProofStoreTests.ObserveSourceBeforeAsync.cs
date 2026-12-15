namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofStoreTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Uses a genuine WP operand, all declared proofs and a bounded ordinary participation page.</summary>
    [Theory]
    [MemberData(nameof(Compositions))]
    public async Task ObserveSourceBeforeAsync_SourceBeforeMembership_IsSealedBeforeEffectsAndKeepsItsActualOwner(
        string target,
        bool union
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(
            _fixture,
            target,
            false,
            cancellationToken,
            sourceUnion: union);

        await using var context = database.CreateContext(tenant: 7);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<long, long, SimpleEdgeKey<long>>(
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
        await guard.ProtectAsync(ProofRequests(binding.HostBinding, 7L), cancellationToken);
        using var protection = await MySqlGraphWriteProtection.LocalAsync(scope, request, guard, cancellationToken);
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var read = await guard.OpenSourceReadAsync(protection, source, cancellationToken);
        var addresses = new[] { new MySqlGraphHostDomainProtection.SourceAddress(source, [101L]) };

        // Act
        var page = await guard.ObserveSourceBeforeAsync(read, addresses, cancellationToken);
        var count = page.Count;
        var member = page.Participates(0);
        var protectedProofs = read.Observations.Count;
        var sameOperand = ReferenceEquals(protection.GraphKey, read.GraphOperand);
        var edgeSource = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var wrongSource = Record.Exception(() => read.ValidateCurrent(scope, edgeSource));
        using var otherGuard = new MySqlGraphNativeProofGuard(scope);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var wrongGuard = Record.Exception(() => protection.ValidateSourceGuard(

            // WHY: Record.Exception reads scope synchronously, before the captured resources are disposed.
            // ReSharper disable once AccessToDisposedClosure
            scope,

            // WHY: Record.Exception reads the other guard synchronously, before the captured resources are disposed.
            // ReSharper disable once AccessToDisposedClosure
            otherGuard));

        // WHY: Release otherGuard before the following parent proof/frame finalization (var heldPage =
        // Record.Exception(guard.SealSourceBefore);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        otherGuard.Dispose();
        var heldPage = Record.Exception(guard.SealSourceBefore);
        page.Dispose();
        guard.SealSourceBefore();

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var currentRead = Record.Exception(() => read.ValidateCurrent(scope, source));
        var lateBefore = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await guard.ObserveSourceBeforeAsync(read, addresses, cancellationToken);
        });

        await guard.VerifyUnchangedAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        guard.Complete(scope);

        // WHY: The Act phase deliberately closes protection and guard before var expired = Record.Exception(() =>
        // read.ValidateCurrent(scope, source)); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();

        // WHY: Act closes the guard before the expiry check; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var expired = Record.Exception(() => read.ValidateCurrent(scope, source));

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, count);
        Assert.True(member);
        Assert.Equal(
            union
                ? 2
                : 1,
            protectedProofs);

        Assert.IsType<GraphMutationRejectedException>(heldPage);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongSource)
                .Reason);

        Assert.IsType<InvalidOperationException>(wrongGuard);
        Assert.Null(currentRead);
        Assert.IsType<GraphMutationRejectedException>(lateBefore);
        Assert.IsType<ObjectDisposedException>(expired);
        Assert.True(sameOperand);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
