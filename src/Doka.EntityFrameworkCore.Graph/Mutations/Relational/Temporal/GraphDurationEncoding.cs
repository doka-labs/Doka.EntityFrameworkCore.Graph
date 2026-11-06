namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Recovers an exact native affine reference without approximating the canonical rational function.</summary>
internal static class GraphDurationEncoding
{
    internal static (DateTime Origin, TimeSpan Duration) Reference(
        GraphDurationFunction function,
        GraphTimePolicy policy
    )
    {
        var quantum = policy.Precision is GraphTimePrecision.Microseconds
            ? TimeSpan.TicksPerMicrosecond
            : 1;

        var change = (Int128)function.ChangeTicks;
        var elapsed = (Int128)function.ElapsedTicks;
        var coefficient = change * quantum;
        var (gcd, inverse) = Inverse(coefficient, elapsed);
        var target = -function.Intercept;

        if (target % gcd != 0)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "The exact affine function has no reference origin at the declared stored time precision.");
        }

        var period = elapsed / gcd;
        var first = Mod(Mod(target / gcd, period) * Mod(inverse, period), period);
        var maximum = DateTime.MaxValue.Ticks / quantum;
        if (first > maximum)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "The exact affine function has no stored reference origin on the UTC axis.");
        }

        var high = (maximum - first) / period;
        var low = (Int128)0;
        var baseTicks = (function.Intercept + coefficient * first) / elapsed;
        var step = coefficient / gcd;

        if (step > 0)
        {
            low = Int128.Max(low, Ceiling(long.MinValue - baseTicks, step));
            high = Int128.Min(high, Floor(long.MaxValue - baseTicks, step));
        }
        else
        {
            low = Int128.Max(low, Ceiling(baseTicks - long.MaxValue, -step));
            high = Int128.Min(high, Floor(baseTicks - long.MinValue, -step));
        }

        if (first > maximum
            || low > high)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "The exact affine function has no representable mapped reference pair.");
        }

        var origin = checked((long)((first + low * period) * quantum));
        var duration = checked((long)(baseTicks + low * step));

        return (new DateTime(origin, DateTimeKind.Utc), TimeSpan.FromTicks(duration));
    }

    private static (Int128 Gcd, Int128 Inverse) Inverse(
        Int128 value,
        Int128 modulus
    )
    {
        var a = Mod(value, modulus);
        var b = modulus;
        var x = (Int128)1;
        var y = (Int128)0;

        while (b != 0)
        {
            var quotient = a / b;
            (a, b) = (b, a - quotient * b);
            (x, y) = (y, x - quotient * y);
        }

        return (a, x);
    }

    private static Int128 Mod(
        Int128 value,
        Int128 modulus
    )
    {
        var result = value % modulus;

        return result < 0
            ? result + modulus
            : result;
    }

    private static Int128 Floor(
        Int128 value,
        Int128 divisor
    )
    {
        var quotient = value / divisor;

        return value % divisor < 0
            ? quotient - 1
            : quotient;
    }

    private static Int128 Ceiling(
        Int128 value,
        Int128 divisor
    ) => -Floor(-value, divisor);
}
