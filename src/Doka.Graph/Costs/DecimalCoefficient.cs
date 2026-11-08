namespace Doka.Graph;

/// <summary>Owns native decimal decoding, scale factors and exact projection for both arithmetic forms.</summary>
internal static class DecimalCoefficient
{
    private const byte MaximumScale = 28;
    private static readonly BigInteger s_maximumMagnitude = (BigInteger.One << 96) - BigInteger.One;
    private static readonly Int128[] s_smallPowers = CreateSmallPowers();
    private static readonly BigInteger[] s_powers = CreatePowers();

    /// <summary>Reads the native coefficient and scale without truncating the fractional component.</summary>
    internal static (Int128 Coefficient, byte Scale) Decode(
        decimal value
    )
    {
        Span<int> parts = stackalloc int[4];
        decimal.GetBits(value, parts);

        // WHY: The native magnitude has 96 bits, so its signed value always fits Int128. Decimal-to-
        // BigInteger conversion would truncate the fraction before its scale could be preserved.
        var magnitude = ((Int128)unchecked((uint)parts[2]) << 64)
            | ((Int128)unchecked((uint)parts[1]) << 32)
            | unchecked((uint)parts[0]);

        var coefficient = parts[3] < 0
            ? -magnitude
            : magnitude;

        return (coefficient, (byte)((parts[3] >> 16) & 0xff));
    }

    /// <summary>Rejects an internal scale that cannot arise from the supported native decimal profile.</summary>
    internal static void ValidateScale(
        byte scale
    )
    {
        if (scale > MaximumScale)
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }
    }

    /// <summary>Gets an immutable exact power used by the reference's scale alignment.</summary>
    internal static BigInteger Power(
        int exponent
    ) => s_powers[exponent];

    /// <summary>Gets the fixed-width power used before the compact coefficient's checked multiplication.</summary>
    internal static Int128 SmallPower(
        int exponent
    ) => s_smallPowers[exponent];

    /// <summary>Projects only an exactly representable final value to the native decimal profile.</summary>
    internal static decimal ToDecimal(
        BigInteger coefficient,
        byte scale
    ) => TryToDecimal(coefficient, scale, out var value)
        ? value
        : throw new GraphCostRangeException();

    /// <summary>Tests exact result representability without using exceptions for provisional search labels.</summary>
    internal static bool TryToDecimal(
        BigInteger coefficient,
        byte scale,
        out decimal value
    )
    {
        ValidateScale(scale);
        value = 0;

        if (coefficient.IsZero)
        {
            return true;
        }

        var negative = coefficient.Sign < 0;
        var magnitude = BigInteger.Abs(coefficient);

        // WHY: Removing only zero fractional digits can make an oversized coefficient representable
        // without changing its mathematical value. A nonzero remainder must never be rounded away.
        while (magnitude > s_maximumMagnitude
            && scale > 0)
        {
            var quotient = BigInteger.DivRem(magnitude, 10, out var remainder);

            if (!remainder.IsZero)
            {
                return false;
            }

            magnitude = quotient;
            scale--;
        }

        if (magnitude > s_maximumMagnitude)
        {
            return false;
        }

        // WHY: The range proof above bounds the magnitude to 96 bits. Extracting those words from
        // Int128 avoids a temporary byte array and does not read unwritten stack-buffer bytes.
        var bounded = (Int128)magnitude;
        var low = unchecked((int)(uint)(bounded & uint.MaxValue));
        var middle = unchecked((int)(uint)((bounded >> 32) & uint.MaxValue));
        var high = unchecked((int)(uint)(bounded >> 64));

        value = new decimal(low, middle, high, negative, scale);

        return true;
    }

    /// <summary>Produces one numeric hash for equivalent scales and either sign of zero.</summary>
    internal static int NumericHash(
        BigInteger coefficient,
        byte scale
    )
    {
        if (coefficient.IsZero)
        {
            return 0;
        }

        while (scale > 0)
        {
            var quotient = BigInteger.DivRem(coefficient, 10, out var remainder);

            if (!remainder.IsZero)
            {
                break;
            }

            coefficient = quotient;
            scale--;
        }

        return HashCode.Combine(coefficient, scale);
    }

    /// <summary>Builds the small immutable lookup once when weighted decimal arithmetic is used.</summary>
    private static Int128[] CreateSmallPowers()
    {
        var values = new Int128[MaximumScale + 1];
        values[0] = 1;

        // WHY: Each scale depends on the immediately preceding stored power, so both positions stay coupled.
        for (var index = 1; index < values.Length; index++)
        {
            values[index] = checked(values[index - 1] * 10);
        }

        return values;
    }

    /// <summary>Caches the reference scale factors rather than rebuilding them for every comparison.</summary>
    private static BigInteger[] CreatePowers()
    {
        var values = new BigInteger[MaximumScale + 1];

        // WHY: Preserve the same exponent position in the compact and exact lookup arrays.
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = s_smallPowers[index];
        }

        return values;
    }
}
