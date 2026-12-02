namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeEndpointColumnDomainTests
{
    /// <summary>Compares complete raw values without narrowing to the opposite private field's capacity.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public async Task InspectAsync_ReverseEndpointRelation_KeepsSourceFacetsAndNativeNonmatch(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var relation = domain is "varchar"
            ? await ArrangeRelationAsync<GraphPrivateProofEndpointDomainTests.StringGraph>(
                resources,
                target,
                domain,
                "short",
                new string('x', 40),
                new string('x', 32),
                cancellationToken)
            : await ArrangeRelationAsync<GraphPrivateProofEndpointDomainTests.DecimalGraph>(
                resources,
                target,
                domain,
                1.12m,
                1.123m,
                1.12m,
                cancellationToken);

        using var observation = relation.Database.Probe.Observe();

        // Act
        var observed = await ReadReverseRelationAsync(relation, cancellationToken);

        // Assert
        AssertReverseRelation(relation, observed);
    }
}
