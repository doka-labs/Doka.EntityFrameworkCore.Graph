namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyRowEncodingTests
{
    /// <summary>Reverses physical and compact endpoints according to the same structural orientation.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void AddArc_ArcEncoding_ReversesBothEndpointRepresentations(
        bool compact,
        int orientation
    )
    {
        // Arrange
        var columns = new Columns();
        var from = new Probe([101L, 202L], 11L, 12L);
        var to = new Probe([303L, 404L], 31L, 32L);
        var arcs = GraphArcSet.Create(new GraphRules(GraphKind.Undirected), EdgeKind.Undirected, false);
        var values = new Dictionary<IProperty, object?>();
        var expectedFrom = compact switch
        {
            true when orientation == 0 => 17UL,
            true => 29UL,
            false when orientation == 0 => 11L,
            false => (object)31L,
        };

        var expectedTo = compact switch
        {
            true when orientation == 0 => 29UL,
            true => 17UL,
            false when orientation == 0 => 31L,
            false => (object)11L,
        };

        // Act
        GraphAdjacencyRowEncoding.AddArc(
            values,
            EdgeKind.Undirected,
            arcs,
            orientation,
            compact,
            17,
            29,
            new Values(columns, from),
            new Values(columns, to));

        // Assert
        Assert.Equal((byte)orientation, values[columns.P("Orientation")]);
        Assert.Equal((byte)EdgeKind.Undirected, values[columns.P("Kind")]);
        Assert.Equal(
            expectedFrom,
            values[columns.P(
                compact
                    ? "FromNode"
                    : "FromA")]);

        Assert.Equal(
            expectedTo,
            values[columns.P(
                compact
                    ? "ToNode"
                    : "ToA")]);

        Assert.Equal(
            compact
                ? 0
                : 1,
            from.CanonicalReads);

        Assert.Equal(
            compact
                ? 0
                : 1,
            to.CanonicalReads);
    }

    /// <summary>Rejects an absent orientation before adding any derived columns.</summary>
    [Fact]
    public void AddArc_InvalidOrientation_DoesNotPartiallyEncodeAnArc()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([101L, 202L], 11L, 12L);
        var arcs = GraphArcSet.Create(new GraphRules(GraphKind.Directed), EdgeKind.Directed, false);
        var values = new Dictionary<IProperty, object?>();

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddArc(
            values,
            EdgeKind.Directed,
            arcs,
            1,
            true,
            17,
            29,
            new Values(columns, probe),
            new Values(columns, probe)));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Empty(values);
        Assert.Equal(0, probe.PrincipalReads);
    }
}
