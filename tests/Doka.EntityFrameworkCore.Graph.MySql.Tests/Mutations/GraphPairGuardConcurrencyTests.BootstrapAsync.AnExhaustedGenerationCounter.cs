namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_AnExhaustedGenerationCounter_CannotWrapOrDispatchATarget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding
            .HostBinding;

        var role = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Scope);
        var mapping = host.Model.FindEntityType(role.EntityName)!.FindProperty("NextGeneration")!
            .GetRelationalTypeMapping();

        await ExecuteSetupAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} SET `NextGeneration` = @next
            """,
            [new MySqlGraphParameter("next", mapping, ulong.MaxValue, false)],
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.BootstrapAsync(
                frame,
                binding,
                s_scope,
                cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var generations = await CountRoleAsync(
            host,
            binding.Descriptor,
            GraphAdjacencyTableRole.Generation,
            cancellationToken);

        var targets = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} WHERE `TargetGeneration` IS NOT NULL
            """,
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(2L, generations);
        Assert.Equal(0L, targets);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }
}
