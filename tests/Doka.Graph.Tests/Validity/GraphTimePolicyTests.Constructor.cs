namespace Doka.Graph.Tests;

public sealed partial class GraphTimePolicyTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownPrecision_IsRejectedAtConfigurationBoundary(
        int rawPrecision
    )
    {
        // Arrange
        var precision = (GraphTimePrecision)rawPrecision;

        // Act
        var error = Record.Exception(() => new GraphTimePolicy(precision));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("precision", failure.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownPrecisionLossPolicy_IsRejectedAtConfigurationBoundary(
        int rawPrecisionLoss
    )
    {
        // Arrange
        var precisionLoss = (GraphTimePrecisionLoss)rawPrecisionLoss;

        // Act
        var error = Record.Exception(() => new GraphTimePolicy(precisionLoss: precisionLoss));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("precisionLoss", failure.ParamName);
    }
}
