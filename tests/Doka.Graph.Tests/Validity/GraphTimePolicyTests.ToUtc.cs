namespace Doka.Graph.Tests;

public sealed partial class GraphTimePolicyTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void ToUtc_AQueryInstant_KeepsTicksEvenUnderMicrosecondStoragePolicy(
        int fineTicks
    )
    {
        // Arrange
        var input = s_originUtc.AddTicks(fineTicks);

        // Act
        var result = GraphTimePolicy.Microseconds.ToUtc(input);

        // Assert
        Assert.Equal(input.Ticks, result.Ticks);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void ToUtc_DefaultInputInterpretation_MatchesTheFrameworkContract(
        DateTimeKind kind
    )
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc.AddTicks(7), kind);
        var expected = input.ToUniversalTime();

        // Act
        var result = GraphTimePolicy.Ticks.ToUtc(input);

        // Assert
        Assert.Equal(expected.Ticks, result.Ticks);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void ToUtc_AlreadyUtcInput_BypassesCustomInterpretation()
    {
        // Arrange
        var policy = new GraphTimePolicy(
            inputConverter: static _ =>
                throw new InvalidOperationException("A definite UTC instant must not be reinterpreted."));

        var input = s_originUtc.AddTicks(7);

        // Act
        var result = policy.ToUtc(input);

        // Assert
        Assert.Equal(input, result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Theory]
    [InlineData(-330)]
    [InlineData(0)]
    [InlineData(330)]
    public void ToUtc_OffsetInput_RetainsItsMomentAndTicks(
        int offsetMinutes
    )
    {
        // Arrange
        var input = new DateTimeOffset(s_originUtc.AddTicks(7)).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

        // Act
        var result = GraphTimePolicy.ToUtc(input);

        // Assert
        Assert.Equal(s_originUtc.AddTicks(7), result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void ToUtc_CustomInterpretation_ReceivesTheOriginalNonUtcInputExactlyOnce()
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc.AddTicks(7), DateTimeKind.Unspecified);
        List<DateTime> calls = [];
        var policy = new GraphTimePolicy(
            inputConverter: value =>
            {
                calls.Add(value);

                return DateTime.SpecifyKind(value, DateTimeKind.Utc);
            });

        // Act
        var result = policy.ToUtc(input);

        // Assert
        Assert.Equal(s_originUtc.AddTicks(7), result);
        Assert.Equal(input, Assert.Single(calls));
        Assert.Equal(DateTimeKind.Unspecified, calls[0].Kind);
    }

    [Fact]
    public void ToUtc_ConverterFailure_PreservesTheOriginalException()
    {
        // Arrange
        var failure = new InvalidOperationException("Explicit converter failure.");
        var input = DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified);
        var policy = new GraphTimePolicy(inputConverter: _ => throw failure);

        // Act
        var error = Record.Exception(() => policy.ToUtc(input));

        // Assert
        Assert.Same(failure, error);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ToUtc_ConverterOutput_MustBeExplicitlyUtc(
        DateTimeKind outputKind
    )
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified);
        var converted = DateTime.SpecifyKind(s_originUtc.AddHours(-2), outputKind);
        var policy = new GraphTimePolicy(inputConverter: _ => converted);

        // Act
        var error = Record.Exception(() => policy.ToUtc(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.ConverterDidNotReturnUtc, failure.Reason);
        Assert.Equal(input, failure.OriginalValue);
        Assert.Equal(converted, failure.EffectiveValue);
        Assert.Equal(
            outputKind,
            Assert.IsType<DateTime>(failure.EffectiveValue)
                .Kind);
    }
}
