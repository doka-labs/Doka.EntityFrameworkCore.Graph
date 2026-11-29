namespace Doka.Graph;

/// <summary>Owns shared conservative spatial bounds and exact binary-coordinate comparisons.</summary>
internal static class GraphKdDistance
{
    internal static void Validate(
        ReadOnlySpan<double> coordinates
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(coordinates.Length);

        // WHY: Indexed span access validates each coordinate without allocating an enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < coordinates.Length; index++)
        {
            if (!double.IsFinite(coordinates[index]))
            {
                throw new ArgumentException("Spatial coordinates must be finite.", nameof(coordinates));
            }
        }
    }

    /// <summary>Encloses the exact squared Euclidean distance with outward-rounded binary64 bounds.</summary>
    internal static Bounds Measure(
        ReadOnlySpan<double> left,
        ReadOnlySpan<double> right
    )
    {
        double lower = 0;
        double upper = 0;

        // WHY: Every rounded operation is enclosed outwards; uncertainty falls back to exact dyadic arithmetic.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < left.Length; index++)
        {
            var term = Axis(left[index], right[index]);
            lower = Math.Max(0, double.BitDecrement(lower + term.Lower));
            upper = double.BitIncrement(upper + term.Upper);
        }

        return new Bounds(lower, upper);
    }

    /// <summary>Encloses one exact squared coordinate difference, including overflow and subnormal values.</summary>
    internal static Bounds Axis(
        double left,
        double right
    )
    {
        var difference = left - right;

        if (!double.IsFinite(difference))
        {
            return new Bounds(0, double.PositiveInfinity);
        }

        if (difference is 0

            // WHY: Only exactly equal coordinates take the exact zero bound; every other difference is
            // enclosed outwards below.
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            && left == right)
        {
            return new Bounds(0, 0);
        }

        var a = double.BitDecrement(difference);
        var b = double.BitIncrement(difference);
        var minimum = a <= 0 && b >= 0
            ? 0
            : Math.Min(Math.Abs(a), Math.Abs(b));

        var maximum = Math.Max(Math.Abs(a), Math.Abs(b));

        return new Bounds(
            Math.Max(0, double.BitDecrement(minimum * minimum)),
            double.BitIncrement(maximum * maximum));
    }

    /// <summary>Compares two distances using cheap disjoint intervals and exact arithmetic only when needed.</summary>
    internal static int Compare(
        ReadOnlySpan<double> origin,
        ReadOnlySpan<double> left,
        Bounds leftBounds,
        ReadOnlySpan<double> right,
        Bounds rightBounds
    )
    {
        if (leftBounds.Upper < rightBounds.Lower)
        {
            return -1;
        }

        if (leftBounds.Lower > rightBounds.Upper)
        {
            return 1;
        }

        return left.SequenceEqual(right)
            ? 0
            : Squared(origin, left)
                .CompareTo(Squared(origin, right));
    }

    /// <summary>Tests inclusive radius membership without rounding squared boundary values into false ties.</summary>
    internal static bool WithinRadius(
        ReadOnlySpan<double> origin,
        ReadOnlySpan<double> point,
        Bounds bounds,
        double radius
    )
    {
        var radiusBounds = Axis(radius, 0);

        if (bounds.Upper < radiusBounds.Lower)
        {
            return true;
        }

        if (bounds.Lower > radiusBounds.Upper)
        {
            return false;
        }

        var exactRadius = Scaled(radius);

        return Squared(origin, point) <= exactRadius * exactRadius;
    }

    /// <summary>Tests whether the opposite half-space can improve the current candidate or its node tie.</summary>
    internal static bool PlaneWithinPoint(
        ReadOnlySpan<double> origin,
        int axis,
        double split,
        ReadOnlySpan<double> point,
        Bounds pointBounds
    )
    {
        var plane = Axis(origin[axis], split);

        if (plane.Lower > pointBounds.Upper)
        {
            return false;
        }

        if (plane.Upper <= pointBounds.Lower)
        {
            return true;
        }

        var difference = Scaled(origin[axis]) - Scaled(split);

        return difference * difference <= Squared(origin, point);
    }

    /// <summary>Tests whether the radius can intersect the opposite closed splitting half-space.</summary>
    internal static bool PlaneWithinRadius(
        double coordinate,
        double split,
        double radius
    )
    {
        var plane = Axis(coordinate, split);
        var radiusBounds = Axis(radius, 0);

        if (plane.Lower > radiusBounds.Upper)
        {
            return false;
        }

        if (plane.Upper <= radiusBounds.Lower)
        {
            return true;
        }

        var difference = Scaled(coordinate) - Scaled(split);
        var exactRadius = Scaled(radius);

        return difference * difference <= exactRadius * exactRadius;
    }

    /// <summary>Computes a scaled display distance without squaring tiny or huge values directly.</summary>
    internal static double Display(
        ReadOnlySpan<double> left,
        ReadOnlySpan<double> right
    )
    {
        double scale = 0;
        double sum = 0;

        // WHY: Scaled sums preserve subnormal distances and avoid overflowing individual squares.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < left.Length; index++)
        {
            var difference = Math.Abs(left[index] - right[index]);

            if (double.IsPositiveInfinity(difference))
            {
                return double.PositiveInfinity;
            }

            if (difference is 0)
            {
                continue;
            }

            if (difference > scale)
            {
                var ratio = scale / difference;
                sum = 1 + sum * ratio * ratio;
                scale = difference;
            }
            else
            {
                var ratio = difference / scale;
                sum += ratio * ratio;
            }
        }

        return scale * Math.Sqrt(sum);
    }

    /// <summary>Returns exact squared distance in integer units of 2^-2148.</summary>
    private static BigInteger Squared(
        ReadOnlySpan<double> left,
        ReadOnlySpan<double> right
    )
    {
        var sum = BigInteger.Zero;

        // WHY: Every finite binary64 value is an integer multiple of 2^-1074, so squared sums are exact.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < left.Length; index++)
        {
            var difference = Scaled(left[index]) - Scaled(right[index]);
            sum += difference * difference;
        }

        return sum;
    }

    private static BigInteger Scaled(
        double value
    )
    {
        var bits = BitConverter.DoubleToUInt64Bits(value);
        var exponent = (int)((bits >> 52) & 0x7ff);
        var fraction = bits & 0x000fffffffffffff;
        var significand = exponent is 0
            ? fraction
            : fraction | 0x0010000000000000;

        // WHY: Removing the binary64 exponent bias and scaling by 2^1074 leaves exponentBits - 1 for normals.
        // Subnormal fraction bits already count those smallest representable units directly.
        var result = (BigInteger)significand << Math.Max(0, exponent - 1);

        return bits >> 63 is 0
            ? result
            : -result;
    }

    internal readonly struct Bounds
    {
        internal Bounds(
            double lower,
            double upper
        )
        {
            Lower = lower;
            Upper = upper;
        }

        internal double Lower { get; }
        internal double Upper { get; }
    }
}
