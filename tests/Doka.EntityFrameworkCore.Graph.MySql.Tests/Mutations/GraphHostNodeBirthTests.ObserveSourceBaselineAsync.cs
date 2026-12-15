namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostNodeBirthTests
{
    /// <summary>Rejects an unregistered lifecycle registry before it can retain proofs outside operation
    /// cleanup.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveSourceBaselineAsync_UnregisteredLifecycleEvidence_CannotCaptureOrRetainASourceBaseline(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureKnown,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host
            .Graph<KnownBirthGraph>()
            .InGraph(7L)
            .RebuildAsync(cancellationToken);

        var binding = GraphBinding.Create(host, typeof(KnownBirthGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
        var protection = maintenance.Protection;
        var source = binding.Descriptor.Sources.First(candidate
            => candidate.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        var unregistered = new MySqlGraphWriteProtection.LifecycleEvidence(protection);
        var retained = execution.RetainedRecords;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => unregistered
            .ObserveSourceBaselineAsync(source, cancellationToken)
            .AsTask());

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(retained, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
