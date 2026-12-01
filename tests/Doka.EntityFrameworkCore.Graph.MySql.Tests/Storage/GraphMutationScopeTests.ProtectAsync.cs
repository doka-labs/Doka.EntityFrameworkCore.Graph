namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ProtectAsync_AFailedMarker_OpenPreservesItsPrimaryAndReleasesTheAcquiredNativeOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var faults = new MarkerFaults { FailCreate = true };
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var primary = await Record.ExceptionAsync(async () =>
            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken));

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before await using (var fresh = await
        // MySqlGraphSessionLease.OpenAsync( and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using (var fresh = await MySqlGraphSessionLease.OpenAsync(
            binding.Rental,
            execution,
            host,
            cancellationToken))
        {
            fresh.ValidateNativeTransaction();
        }

        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(faults.CreateFailure, primary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.LeaseAcquired);
        Assert.True(facts.EntryTransactionActive);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
