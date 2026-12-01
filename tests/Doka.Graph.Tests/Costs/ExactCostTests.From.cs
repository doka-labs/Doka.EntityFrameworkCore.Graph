namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Fact]
    public void From_DecimalInputs_RetainActualScaleInsteadOfExpandingEveryValueTo28()
    {
        // Arrange
        const decimal input = 1.25m;

        // Act
        var result = (Reference: ExactDecimal.From(input)
            .Scale, Candidate: CompactDecimal.From(input)
            .Scale);

        // Assert
        Assert.Equal(2, result.Reference);
        Assert.Equal(2, result.Candidate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void From_NativeMagnitudeBoundary_FitsTheCandidatesInitialInt128Form(
        bool negative
    )
    {
        // Arrange
        var input = negative
            ? decimal.MinValue
            : decimal.MaxValue;

        // Act
        var result = CompactDecimal.From(input);

        // Assert
        Assert.False(result.Coefficient.IsExpanded);
        Assert.Equal(input, result.ToDecimal());
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(29, true)]
    [InlineData(255, false)]
    [InlineData(255, true)]
    public void From_UnsupportedInternalDecimalScale_IsRejected(
        byte scale,
        bool compact
    )
    {
        // Arrange
        var coefficient = BigInteger.One;

        // Act
        var error = Record.Exception(() => compact
            ? new CompactDecimal(CompactInteger.From(1), scale)
            : new ExactDecimal(coefficient, scale));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
