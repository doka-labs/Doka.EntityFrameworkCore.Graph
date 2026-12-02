namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofStoreTests
{
    /// <summary>Uses actual column equality and complete stored addresses for opaque stamps.</summary>
    [Theory]
    [MemberData(nameof(Compositions))]
    public async Task CompareCurrentAsync_NativeStampComparisonAndOwnerIdentity_UseTheActualLockedRow(
        string target,
        bool combined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(
            _fixture,
            target,
            combined,
            cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(GraphHostSaveTestModel.Graph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var domain = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of(7L));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        scope.BindHostDefinitions([binding]);

        // Act
        var equal = await domain.Version.CompareCurrentAsync(
            scope,
            domain.Version.Property,
            "state-1001",
            cancellationToken);

        var unequal = await domain.Version.CompareCurrentAsync(
            scope,
            domain.Version.Property,
            "state-other",
            cancellationToken);

        var current = equal.Current ?? throw new InvalidOperationException("The seeded native owner is absent.");
        var first = new MySqlGraphHostProofStore.OwnerAddress(
            current.Owner.Metadata,
            current.Owner.Store,
            current.Owner.Database,
            current.Owner.Properties,
            current.Owner.Values);

        var foreign = new MySqlGraphHostProofStore.OwnerAddress(
            current.Owner.Metadata,
            current.Owner.Store,
            current.Owner.Database,
            current.Owner.Properties,
            [8L]);

        var sameOwner = await MySqlGraphHostProofStore.SameOwnerAsync(scope, first, current.Owner, cancellationToken);
        var foreignOwner = await MySqlGraphHostProofStore.SameOwnerAsync(
            scope,
            foreign,
            current.Owner,
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(equal.Matches);
        Assert.False(unequal.Matches);
        Assert.Equal("state-1001", current.Value);
        Assert.True(sameOwner);
        Assert.False(foreignOwner);
        Assert.Equal(combined, ReferenceEquals(domain.Version, domain.Incarnation));
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
