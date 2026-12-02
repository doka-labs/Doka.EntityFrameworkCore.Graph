namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyRowEncodingTests
{
    /// <summary>Preserves logical identity and physical witnesses without overwriting the graph scope.</summary>
    [Fact]
    public void AddOriginalHeader_OriginalEncoding_PreservesScopeAndDistinctLogicalAndPhysicalCoordinates()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var reader = new Values(columns, probe);
        var decoder = columns.Original([columns.P("S0"), columns.P("W1")]);
        var values = new Dictionary<IProperty, object?> { [columns.P("S0")] = 7L };

        // Act
        GraphAdjacencyRowEncoding.AddOriginalHeader(values, true, null, null, decoder, reader);
        GraphAdjacencyRowEncoding.AddOriginalWitness(values, decoder, reader);

        // Assert
        Assert.Equal(7L, values[columns.P("S0")]);
        Assert.Equal(901L, values[columns.P("L0")]);
        Assert.Equal(902L, values[columns.P("L1")]);
        Assert.Equal(41L, values[columns.P("W1")]);
        Assert.Equal(4, values[columns.P("Source")]);
        Assert.Equal(1, probe.CanonicalReads);
        Assert.Equal(2, probe.PrincipalReads);
    }

    /// <summary>Keeps rebuild headers free of model-value copies of native original witnesses.</summary>
    [Fact]
    public void AddOriginalHeader_HeaderOnlyEncoding_DoesNotReadOriginalPrincipalValues()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var reader = new Values(columns, probe);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            false,
            null,
            null,
            columns.Original([columns.P("W0"), columns.P("W1")]),
            reader);

        // Assert
        Assert.Equal(4, values[columns.P("Source")]);
        Assert.False(values.ContainsKey(columns.P("W0")));
        Assert.Equal(0, probe.PrincipalReads);
        Assert.Equal(0, probe.CanonicalReads);
    }

    /// <summary>Uses compact identities without manufacturing a source witness or absent role column.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AddOriginalHeader_CompactHeader_RespectsLogicalOwnerAndOptionalReferenceColumns(
        bool named,
        bool referenceColumn
    )
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            named,
            33,
            referenceColumn
                ? columns.P("Original")
                : null,
            null,
            new Values(columns, probe));

        // Assert
        Assert.Equal(referenceColumn, values.ContainsKey(columns.P("Original")));
        Assert.False(values.ContainsKey(columns.P("Source")));
        Assert.Equal(named, values.ContainsKey(columns.P("L0")));
        Assert.Equal(
            named
                ? 1
                : 0,
            probe.CanonicalReads);

        Assert.Equal(0, probe.PrincipalReads);
    }
}
