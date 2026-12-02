namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_Decoder_ReadsAll96MagnitudeBitsAndTheIndependentSign(
        bool negative
    )
    {
        // Arrange
        var input = new decimal(-1, -1, -1, negative, 28);
        var magnitude = ((Int128)1 << 96) - 1;
        var expected = negative
            ? -magnitude
            : magnitude;

        // Act
        var decoded = DecimalCoefficient.Decode(input);

        // Assert
        Assert.Equal(expected, decoded.Coefficient);
        Assert.Equal(28, decoded.Scale);
    }
}
