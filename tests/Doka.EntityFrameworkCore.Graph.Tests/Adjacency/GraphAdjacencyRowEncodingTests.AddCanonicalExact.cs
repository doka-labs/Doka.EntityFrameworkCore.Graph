namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyRowEncodingTests
{
    /// <summary>Keeps compact canonical bounds tied to the declared key rather than surplus row components.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AddCanonicalExact_StrictCanonicalEncoding_UsesTheDeclaredComponentCount(
        int componentCount
    )
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();
        object?[] parts = [101L, 202L, 303L];

        // Act
        GraphAdjacencyRowEncoding.AddCanonicalExact(values, "L", componentCount, parts, new Values(columns, probe));

        // Assert
        Assert.Equal(componentCount, values.Count);
        Assert.Equal(101L, values[columns.P("L0")]);
        Assert.Equal(componentCount == 2, values.ContainsKey(columns.P("L1")));
        Assert.Equal(0, probe.CanonicalReads);
    }

    /// <summary>Retains strict duplicate-coordinate rejection for compact canonical maps.</summary>
    [Fact]
    public void AddCanonicalExact_StrictCanonicalEncoding_RejectsAPreexistingCoordinate()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?> { [columns.P("L0")] = -1L };

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            "L",
            2,
            [101L, 202L],
            new Values(columns, probe)));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(-1L, values[columns.P("L0")]);
        Assert.False(values.ContainsKey(columns.P("L1")));
    }

    /// <summary>Does not silently shorten a declared key when its native component array is incomplete.</summary>
    [Fact]
    public void AddCanonicalExact_StrictCanonicalEncoding_RequiresEveryDeclaredComponent()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            "L",
            2,
            [101L],
            new Values(columns, probe)));

        // Assert
        Assert.IsType<IndexOutOfRangeException>(error);
        Assert.Equal(101L, values[columns.P("L0")]);
        Assert.False(values.ContainsKey(columns.P("L1")));
    }
}
