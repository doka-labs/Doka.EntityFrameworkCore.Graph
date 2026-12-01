namespace Doka.Graph.Tests;

/// <summary>Verifies arithmetic against literal numeric expectations independently of candidate parity.</summary>
public sealed partial class ExactCostTests
{
    /// <summary>Provides native boundary values independently for each arithmetic representation.</summary>
    public static TheoryData<long, bool> IntegerValues { get; } = CreateIntegerValues();

    /// <summary>Provides exact native decimal values with varied coefficient words, signs and scales.</summary>
    public static TheoryData<decimal, bool> DecimalValues { get; } = CreateDecimalValues();

    /// <summary>Provides literal, exactly representable decimal sums for both implementations.</summary>
    public static TheoryData<decimal, decimal, decimal, bool> DecimalSums { get; } = CreateDecimalSums();

    /// <summary>Observes one numeric-equality contract without sharing arithmetic with the expected values.</summary>
    private static (int Order, bool Equal, int LeftHash, int RightHash) CompareExactDecimals(
        ExactDecimal left,
        ExactDecimal right
    ) => (left.CompareTo(right), left.Equals(right), left.GetHashCode(), right.GetHashCode());

    /// <summary>Observes the same candidate contract for varied scale and representation states.</summary>
    private static (int Order, bool Equal, int LeftHash, int RightHash) CompareCompactDecimals(
        CompactDecimal left,
        CompactDecimal right
    ) => (left.CompareTo(right), left.Equals(right), left.GetHashCode(), right.GetHashCode());

    /// <summary>Builds independent native integer fixtures without hardware or random inputs.</summary>
    private static TheoryData<long, bool> CreateIntegerValues()
    {
        var inputs = new[]
        {
            long.MinValue,
            long.MaxValue,
            int.MinValue,
            int.MaxValue,
            -1L,
            0L,
            1L,
        };

        var cases = new TheoryData<long, bool>();

        foreach (var input in inputs)
        {
            cases.Add(input, false);
            cases.Add(input, true);
        }

        return cases;
    }

    /// <summary>Builds fixtures whose literal values do not depend on the production decimal decoder.</summary>
    private static TheoryData<decimal, bool> CreateDecimalValues()
    {
        var inputs = new[]
        {
            decimal.MinValue,
            decimal.MaxValue,
            0m,
            1m,
            -1m,
            0.1m,
            -0.1m,
            0.0000000000000000000000000001m,
            -0.0000000000000000000000000001m,
            12345678901234567890.123456789m,
        };

        var cases = new TheoryData<decimal, bool>();

        foreach (var input in inputs)
        {
            cases.Add(input, false);
            cases.Add(input, true);
        }

        return cases;
    }

    /// <summary>Supplies literal sums; reference/candidate agreement alone is not their oracle.</summary>
    private static TheoryData<decimal, decimal, decimal, bool> CreateDecimalSums()
    {
        var values = new (decimal Left, decimal Right, decimal Expected)[]
        {
            (0.1m, 0.2m, 0.3m),
            (1.25m, -2.5m, -1.25m),
            (decimal.MinValue, decimal.MaxValue, 0m),
            (0.0000000000000000000000000001m, -0.0000000000000000000000000001m, 0m),
            (12345.6789m, 0.0001m, 12345.679m),
        };

        var cases = new TheoryData<decimal, decimal, decimal, bool>();

        foreach (var value in values)
        {
            cases.Add(value.Left, value.Right, value.Expected, false);
            cases.Add(value.Left, value.Right, value.Expected, true);
        }

        return cases;
    }
}
