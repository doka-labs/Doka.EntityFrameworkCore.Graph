namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyRowEncodingTests
{
    /// <summary>Copies complete strict compact witnesses through the selected native principal reader.</summary>
    [Fact]
    public void AddWitnessExact_StrictWitnessEncoding_PreservesPrincipalOrderAndValues()
    {
        // Arrange
        var columns = new Columns();
        var decoder = columns.Original([columns.P("W0"), columns.P("W1")]);
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddWitnessExact(
            values,
            decoder.ScopedPrincipalTuple,
            decoder.WitnessTuple,
            decoder.PrincipalTable,
            new Values(columns, probe));

        // Assert
        Assert.Equal(31L, values[columns.P("W0")]);
        Assert.Equal(41L, values[columns.P("W1")]);
        Assert.Equal(2, probe.PrincipalReads);
        Assert.Equal(0, probe.CanonicalReads);
    }

    /// <summary>Retains duplicate witness-coordinate rejection instead of silently collapsing a malformed
    /// tuple.</summary>
    [Fact]
    public void AddWitnessExact_StrictWitnessEncoding_RejectsDuplicateSelectedColumns()
    {
        // Arrange
        var columns = new Columns();
        var decoder = columns.Original([columns.P("W0"), columns.P("W0")]);
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddWitnessExact(
            values,
            decoder.ScopedPrincipalTuple,
            decoder.WitnessTuple,
            decoder.PrincipalTable,
            new Values(columns, probe)));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Single(values);
        Assert.Equal(31L, values[columns.P("W0")]);
    }
}
