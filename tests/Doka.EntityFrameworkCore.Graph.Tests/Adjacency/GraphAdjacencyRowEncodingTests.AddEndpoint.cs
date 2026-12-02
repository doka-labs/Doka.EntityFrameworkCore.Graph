namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyRowEncodingTests
{
    /// <summary>Copies physical anchors before filling only missing canonical endpoint coordinates.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void AddEndpoint_EndpointFallback_IsLazyAndPreservesPhysicalAnchorValues(
        bool completeAnchor,
        int canonicalReads
    )
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([101L, 202L], 11L, 12L);
        var endpoint = columns.Endpoint(GraphAdjacencyEndpointSide.From, completeAnchor);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddEndpoint(values, endpoint, new Values(columns, probe));

        // Assert
        Assert.Equal(11L, values[columns.P("FromA")]);
        Assert.Equal(
            completeAnchor
                ? 12L
                : 202L,
            values[columns.P("FromB")]);

        Assert.Equal(canonicalReads, probe.CanonicalReads);
        Assert.Equal(
            completeAnchor
                ? 2
                : 1,
            probe.PrincipalReads);
    }
}
