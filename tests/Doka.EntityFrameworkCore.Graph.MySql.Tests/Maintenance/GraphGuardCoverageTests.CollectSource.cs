namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>
    /// Metadata inquiry grants only a conditional real read requirement from the complete declared union.
    /// </summary>
    [Theory]
    [MemberData(nameof(SourceFootprints))]
    public async Task CollectSource_SourceInquiry_RequiresCompleteActualRootCoverageAndAStableOperationBasis(
        string target,
        string mode,
        bool qualified
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureFootprint(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var binding = GraphBinding.Create(context, typeof(FootprintGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        GraphSupport? support = null;
        using var observation = database.Probe.Observe();

        // Act
        var entities = GraphRelationalSourceDependencies.CollectSource(source);
        var failure = Record.Exception(() => support = MySqlGraphWriterSourceQuery.InspectShape(binding, source));

        // Assert
        if (qualified)
        {
            Assert.Null(failure);
            Assert.Equal(GraphSupportStatus.Conditional, support?.Status);
            Assert.Contains(
                support?.Requirements ?? [],
                requirement =>
                    requirement.Code == "ActualProtectedSourceReadRequired");
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(support);
        }

        if (mode is "covered-skip" or "missing-skip-join" or "union")
        {
            Assert.Contains(entities, entity => entity.ClrType == typeof(FootprintTag));
            Assert.Contains(entities, entity => entity.ClrType == typeof(FootprintLink));
        }

        if (mode is "covered-nav" or "missing-nav" or "clock" or "dependency-clock" or "union")
        {
            Assert.Contains(entities, entity => entity.ClrType == typeof(FootprintRule));
        }

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
