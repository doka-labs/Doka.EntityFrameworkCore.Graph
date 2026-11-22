namespace Doka.Graph.Tests;

/// <summary>Verifies scalar cost rules against native expectations and their existing arc consumers.</summary>
public sealed class GraphScalarCostRulesTests
{
    /// <summary>Includes zero, exact native limits and explicitly permitted negative integers.</summary>
    public static TheoryData<long, bool> AcceptedIntegers { get; } = new()
    {
        { 0, true },
        { 1, true },
        { long.MaxValue, true },
        { -1, false },
        { long.MinValue, false },
    };

    /// <summary>Includes exact fractional values and both native decimal limits.</summary>
    public static TheoryData<decimal, bool> AcceptedDecimals { get; } = new()
    {
        { 0m, true },
        { 0.0000000000000000000000000001m, true },
        { decimal.MaxValue, true },
        { -0.0000000000000000000000000001m, false },
        { decimal.MinValue, false },
    };

    /// <summary>Requires missing-value precedence independently of payload and sign policy.</summary>
    public static TheoryData<bool, long, bool, GraphCostFailureReason> InvalidIntegers { get; } = new()
    {
        { false, 0, true, GraphCostFailureReason.MissingValue },
        { false, -1, true, GraphCostFailureReason.MissingValue },
        { false, long.MinValue, false, GraphCostFailureReason.MissingValue },
        { true, -1, true, GraphCostFailureReason.NegativeValue },
        { true, long.MinValue, true, GraphCostFailureReason.NegativeValue },
    };

    /// <summary>Requires the same missing/sign contract for exact decimal values.</summary>
    public static TheoryData<bool, decimal, bool, GraphCostFailureReason> InvalidDecimals { get; } = new()
    {
        { false, 0m, true, GraphCostFailureReason.MissingValue },
        { false, -0.1m, true, GraphCostFailureReason.MissingValue },
        { false, decimal.MinValue, false, GraphCostFailureReason.MissingValue },
        { true, -0.1m, true, GraphCostFailureReason.NegativeValue },
        { true, decimal.MinValue, true, GraphCostFailureReason.NegativeValue },
    };

    /// <summary>Preserves native integer values without structural identities in the scalar entry.</summary>
    [Theory]
    [MemberData(nameof(AcceptedIntegers))]
    public void Cost_ScalarAndArcIntegerValues_PreserveExactNativeValues(
        long value,
        bool requireNonnegative
    )
    {
        // Arrange
        var arc = new GraphCostArc<int, int, long>(
            2,
            9,
            EdgeKind.Directed,
            value,
            true,
            false,
            true,
            true,
            false);

        // Act
        var scalar = GraphCostRules.Cost<long, ExactInteger, GraphLongCostArithmetic>(
            true,
            value,
            requireNonnegative);

        var projected = GraphCostRules.Cost<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            in arc,
            requireNonnegative);

        // Assert
        Assert.Equal(value, scalar.ToInt64());
        Assert.Equal(value, projected.ToInt64());
    }

    /// <summary>Retains decimal precision and sign independently of a neighboring node or edge.</summary>
    [Theory]
    [MemberData(nameof(AcceptedDecimals))]
    public void Cost_ScalarAndArcDecimalValues_PreserveExactNativeValues(
        decimal value,
        bool requireNonnegative
    )
    {
        // Arrange
        var arc = new GraphCostArc<int, int, decimal>(
            2,
            9,
            EdgeKind.Directed,
            value,
            true,
            false,
            true,
            true,
            false);

        // Act
        var scalar = GraphCostRules.Cost<decimal, ExactDecimal, GraphDecimalCostArithmetic>(
            true,
            value,
            requireNonnegative);

        var projected = GraphCostRules.Cost<int, int, decimal, ExactDecimal, GraphDecimalCostArithmetic>(
            in arc,
            requireNonnegative);

        // Assert
        Assert.Equal(value, scalar.ToDecimal());
        Assert.Equal(value, projected.ToDecimal());
    }

    /// <summary>Rejects missing integers before considering the unused payload's sign.</summary>
    [Theory]
    [MemberData(nameof(InvalidIntegers))]
    public void Cost_ScalarAndArcIntegerFailures_KeepTheOriginalReason(
        bool hasValue,
        long value,
        bool requireNonnegative,
        GraphCostFailureReason expected
    )
    {
        // Arrange
        var arc = new GraphCostArc<int, int, long>(
            2,
            9,
            EdgeKind.Directed,
            value,
            hasValue,
            false,
            true,
            true,
            false);

        // Act
        var scalar = Record.Exception(() => GraphCostRules.Cost<long, ExactInteger, GraphLongCostArithmetic>(
            hasValue,
            value,
            requireNonnegative));

        var projected = Record.Exception(() =>
            GraphCostRules.Cost<int, int, long, ExactInteger, GraphLongCostArithmetic>(in arc, requireNonnegative));

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphCostContractException>(scalar)
                .CostReason);

        Assert.Equal(
            expected,
            Assert.IsType<GraphCostContractException>(projected)
                .CostReason);
    }

    /// <summary>Preserves the same exact missing/negative error contract for decimal projections.</summary>
    [Theory]
    [MemberData(nameof(InvalidDecimals))]
    public void Cost_ScalarAndArcDecimalFailures_KeepTheOriginalReason(
        bool hasValue,
        decimal value,
        bool requireNonnegative,
        GraphCostFailureReason expected
    )
    {
        // Arrange
        var arc = new GraphCostArc<int, int, decimal>(
            2,
            9,
            EdgeKind.Directed,
            value,
            hasValue,
            false,
            true,
            true,
            false);

        // Act
        var scalar = Record.Exception(() => GraphCostRules.Cost<decimal, ExactDecimal, GraphDecimalCostArithmetic>(
            hasValue,
            value,
            requireNonnegative));

        var projected = Record.Exception(() =>
            GraphCostRules.Cost<int, int, decimal, ExactDecimal, GraphDecimalCostArithmetic>(
                in arc,
                requireNonnegative));

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphCostContractException>(scalar)
                .CostReason);

        Assert.Equal(
            expected,
            Assert.IsType<GraphCostContractException>(projected)
                .CostReason);
    }
}
