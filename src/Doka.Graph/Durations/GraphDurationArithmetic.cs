namespace Doka.Graph;

/// <summary>Evaluates one duration function exactly and owns its single rounding and native projection rules.</summary>
internal static class GraphDurationArithmetic
{
    /// <summary>Validates a direct constant without constructing a profile or section array.</summary>
    internal static Int128 ConstantTicks(
        TimeSpan value
    )
    {
        if (value.Ticks < 0)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NegativeDuration);
        }

        return value.Ticks;
    }

    /// <summary>Creates the same canonical function representation used by prepared affine sections.</summary>
    internal static GraphDurationFunction Constant(
        TimeSpan value
    ) => new(ConstantTicks(value), 0, 1);

    /// <summary>Retains signed raw constant data before generated-domain masks decide relevance.</summary>
    internal static GraphDurationFunction RawConstant(
        TimeSpan value
    ) => new(value.Ticks, 0, 1);

    /// <summary>Evaluates a translated raw function without narrowing generated origins or products.</summary>
    internal static BigInteger RawNumerator(
        in GraphDurationFunction function,
        BigInteger departure,
        BigInteger originShift
    ) => function.Intercept + function.ChangeTicks * (departure - originShift);

    /// <summary>Rejects a surviving raw negative and ceilings the complete rational value once.</summary>
    internal static BigInteger EvaluateTicks(
        in GraphDurationFunction function,
        BigInteger departure,
        BigInteger originShift
    )
    {
        var numerator = RawNumerator(in function, departure, originShift);

        if (numerator.Sign < 0)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NegativeDuration);
        }

        var whole = BigInteger.DivRem(numerator, function.ElapsedTicks, out var remainder);

        return remainder.IsZero
            ? whole
            : whole + 1;
    }

    /// <summary>Compares exact translated raw values on one discrete shared departure.</summary>
    internal static bool EqualAt(
        in GraphDurationContribution left,
        in GraphDurationContribution right,
        BigInteger departure
    ) => RawNumerator(left.Function, departure, left.OriginShift) * right.Function.ElapsedTicks
        == RawNumerator(right.Function, departure, right.OriginShift) * left.Function.ElapsedTicks;

    /// <summary>Proves full translated function equality before merging a multi-tick overlap.</summary>
    internal static bool Equivalent(
        in GraphDurationContribution left,
        in GraphDurationContribution right
    ) => (BigInteger)left.Function.ChangeTicks * right.Function.ElapsedTicks
        == (BigInteger)right.Function.ChangeTicks * left.Function.ElapsedTicks
        && (left.Function.Intercept - left.Function.ChangeTicks * left.OriginShift)
        * right.Function.ElapsedTicks
        == (right.Function.Intercept - right.Function.ChangeTicks * right.OriginShift)
        * left.Function.ElapsedTicks;

    /// <summary>Normalizes an affine rate once while preserving its exact reference value.</summary>
    internal static GraphDurationFunction Affine(
        TimeSpan baseDuration,
        DateTime originUtc,
        long changeTicks,
        long elapsedTicks
    )
    {
        if (elapsedTicks <= 0)
        {
            throw new GraphDurationException(GraphDurationFailureReason.InvalidRate);
        }

        // WHY: Widen before taking the magnitude: long.MinValue has no positive long counterpart.
        var magnitude = changeTicks < 0
            ? -(Int128)changeTicks
            : changeTicks;

        var divisor = GreatestCommonDivisor(magnitude, elapsedTicks);
        var numerator = (long)(changeTicks / divisor);
        var denominator = (long)(elapsedTicks / divisor);
        var intercept = checked((Int128)baseDuration.Ticks * denominator - (Int128)numerator * originUtc.Ticks);

        return new GraphDurationFunction(intercept, numerator, denominator);
    }

    /// <summary>Computes a raw numerator before rounding; its denominator belongs to the immutable function.</summary>
    internal static Int128 RawNumerator(
        in GraphDurationFunction function,
        long departureTicks
    ) => checked(function.Intercept + (Int128)function.ChangeTicks * departureTicks);

    /// <summary>Rejects raw negatives and rounds a complete nonnegative duration once to a .NET tick.</summary>
    internal static Int128 EvaluateTicks(
        in GraphDurationFunction function,
        long departureTicks
    )
    {
        var numerator = RawNumerator(in function, departureTicks);

        if (numerator < 0)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NegativeDuration);
        }

        return Ceiling(numerator, function.ElapsedTicks);
    }

    /// <summary>Keeps a computed arrival exact rather than clamping it to DateTime or TimeSpan.</summary>
    internal static Int128 ArrivalTicks(
        in GraphDurationFunction function,
        long departureTicks
    ) => checked((Int128)departureTicks + EvaluateTicks(in function, departureTicks));

    /// <summary>Compares raw values at one tick without overflowing a cross product of full numerators.</summary>
    internal static bool EqualAt(
        in GraphDurationFunction left,
        in GraphDurationFunction right,
        long departureTicks
    )
    {
        var first = RawNumerator(in left, departureTicks);
        var second = RawNumerator(in right, departureTicks);
        var firstWhole = first / left.ElapsedTicks;
        var secondWhole = second / right.ElapsedTicks;

        if (firstWhole != secondWhole)
        {
            return false;
        }

        // WHY: Raw values are nonnegative on prepared domains. Remainders are smaller than positive
        // long denominators, so these products fit Int128 even when the full numerator products do not.
        return checked(first % left.ElapsedTicks * right.ElapsedTicks)
            == checked(second % right.ElapsedTicks * left.ElapsedTicks);
    }

    /// <summary>Tests native representability without exceptions for valid large intermediate durations.</summary>
    internal static bool TryProject(
        Int128 ticks,
        out TimeSpan value
    )
    {
        if (ticks < 0)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NegativeDuration);
        }

        if (ticks > long.MaxValue)
        {
            value = default;

            return false;
        }

        value = TimeSpan.FromTicks((long)ticks);

        return true;
    }

    /// <summary>Projects only an explicitly requested native result, preserving a classified range failure.</summary>
    internal static TimeSpan Project(
        Int128 ticks
    )
    {
        if (!TryProject(ticks, out var value))
        {
            throw new GraphDurationException(GraphDurationFailureReason.NotRepresentable);
        }

        return value;
    }

    /// <summary>Rounds after division without a potentially overflowing numerator-plus-denominator temporary.</summary>
    private static Int128 Ceiling(
        Int128 numerator,
        long denominator
    )
    {
        var whole = numerator / denominator;

        return numerator % denominator == 0
            ? whole
            : checked(whole + 1);
    }

    /// <summary>Reduces signed rates without allocating arbitrary-precision arithmetic.</summary>
    private static Int128 GreatestCommonDivisor(
        Int128 magnitude,
        Int128 denominator
    )
    {
        while (denominator != 0)
        {
            var remainder = magnitude % denominator;
            magnitude = denominator;
            denominator = remainder;
        }

        return magnitude;
    }
}

/// <summary>Stores a reduced rate and its exact intercept, independent of a reference-origin representation.</summary>
internal readonly record struct GraphDurationFunction(
    Int128 Intercept,
    long ChangeTicks,
    long ElapsedTicks
);
