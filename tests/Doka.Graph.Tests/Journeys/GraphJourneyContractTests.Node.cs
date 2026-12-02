namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public async Task Node_BothSourceProtocols_ShareCanonicalIdentityAndIndependentlyOwnedLiteralInputs()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        GraphJourneyNodeFacts<string>[] nodes = [Node("S"), Node("T")];
        JourneyTestEdge<string>[] edges = [new(11, "S", "T", TimeSpan.Zero)];
        var source = new GraphJourneyReadSourceFixture<string>(
            nodes,
            edges,
            comparer: StringComparer.OrdinalIgnoreCase);

        var execution = Scope();

        // Act
        nodes[0] = Node("changed");
        edges[0] = new JourneyTestEdge<string>(99, "changed", "T", TimeSpan.FromTicks(50));
        var structural = await source.InspectNodeAsync("s", execution, cancellationToken);
        var temporal = await source.InspectJourneyNodeAsync("s", execution, cancellationToken);
        var missing = await source.InspectJourneyNodeAsync("missing", execution, cancellationToken);
        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            temporal.Inspection.CanonicalKey,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        var batch = await cursor.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("The literal original batch is absent.");

        var original = batch[0].Arc.EdgeKey;
        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal("S", structural.CanonicalKey);
        Assert.Equal(structural.CanonicalKey, temporal.Inspection.CanonicalKey);
        Assert.Same(StringComparer.OrdinalIgnoreCase, source.NodeComparer);
        Assert.False(missing.Inspection.Exists);
        Assert.Equal(11, original);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
