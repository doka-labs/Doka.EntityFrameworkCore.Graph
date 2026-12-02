namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    /// <summary>Preserves genuine shared-row aliases in actual native-model preflight metadata.</summary>
    /// <remarks>This control does not execute or qualify the shared-table Host-save route.</remarks>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CaptureEntries_ATrueTable_SplitAliasKeepsTheCoveredOwnerInItsActualNativeModelPlan(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSplit,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerB` (`Id`,`Version`,`Incarnation`) VALUES (7,'B-initial',2001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualSplitRows` (`Id`,`GraphId`,`Enabled`) VALUES (11,7,1)""",
            cancellationToken);

        var alias = await context
            .Set<SplitAlias>()
            .SingleAsync(cancellationToken);

        alias.Enabled = false;
        var definition = GraphBinding.Create(context, typeof(SplitGraph));
        var execution = new GraphExecutionScope(definition.QueryOptions, cancellationToken);
        using var plan = GraphHostMutationPlan.Create(context, execution);

        // Act
        plan.CaptureEntries();
        var domains = plan.Domains.ToArray();
        var principal = context.Model.FindEntityType(typeof(SplitPrincipal))
            ?? throw new InvalidOperationException("The actual split principal is missing.");

        var actualAlias = context.Model.FindEntityType(typeof(SplitAlias))
            ?? throw new InvalidOperationException("The actual split alias is missing.");

        // Assert
        Assert.NotSame(principal.GetRootType(), actualAlias.GetRootType());
        Assert.Equal(principal.GetTableName(), actualAlias.GetTableName());
        Assert.Equal(2, domains.Length);
        Assert.All(
            domains,
            domain =>
            {
                Assert.Equal(typeof(OwnerB), domain.Binding.Proof.OwnerSource?.Metadata.ClrType);
                Assert.Equal(typeof(SplitPrincipal), domain.Binding.Source?.Metadata.ClrType);
                Assert.Equal(7L, Assert.Single(domain.Components));
                Assert.Same(
                    actualAlias.FindProperty(nameof(SplitAlias.GraphId)),
                    domain.Binding.Properties[
                        principal.FindProperty(nameof(SplitPrincipal.GraphId))
                        ?? throw new InvalidOperationException("The principal graph coordinate is missing.")]);

                Assert.Contains(
                    actualAlias.FindProperty(nameof(SplitAlias.Enabled)),
                    domain.Binding.SelectedWriteProperties);
            });

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
