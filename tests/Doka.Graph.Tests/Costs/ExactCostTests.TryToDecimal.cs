namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void TryToDecimal_ProvisionalDecimalProjection_UsesTheSameExactRepresentabilityRule(
        int scenario
    )
    {
        // Arrange
        var maximum = (BigInteger.One << 96) - 1;
        var input = scenario switch
        {
            0 => (Coefficient: maximum, Scale: (byte)0, Fits: true, Expected: decimal.MaxValue),
            1 => (Coefficient: -maximum * 10, Scale: (byte)1, Fits: true, Expected: decimal.MinValue),
            2 => (Coefficient: maximum + 1, Scale: (byte)0, Fits: false, Expected: 0m),
            3 => (Coefficient: maximum * 100 + 10, Scale: (byte)2, Fits: false, Expected: 0m),
            4 => (Coefficient: BigInteger.One, Scale: (byte)28, Fits: true,
                Expected: 0.0000000000000000000000000001m),
            5 => (Coefficient: -BigInteger.One, Scale: (byte)28, Fits: true,
                Expected: -0.0000000000000000000000000001m),
            _ => (Coefficient: BigInteger.Zero, Scale: (byte)28, Fits: true, Expected: 0m),
        };

        var exact = new ExactDecimal(input.Coefficient, input.Scale);

        // Act
        var success = exact.TryToDecimal(out var value);

        // Assert
        Assert.Equal(input.Fits, success);
        Assert.Equal(input.Expected, value);
    }

    [Fact]
    public void TryToDecimal_ProvisionalDecimalProjection_DoesNotTurnInvalidScaleConfigurationIntoFalse()
    {
        // Arrange
        var zero = BigInteger.Zero;

        // Act
        var error = Record.Exception(() => DecimalCoefficient.TryToDecimal(zero, 29, out _));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
