namespace Doka.Graph;

/// <summary>Evaluates an integer in Int128 until exact arithmetic requires an unbounded coefficient.</summary>
/// <remarks>
/// This candidate retains both fixed-width and BigInteger fields plus a tag. It can therefore have
/// a wider state record than the reference; fewer limb allocations alone do not prove a smaller footprint.
/// Promotion is retained after widening. No production strategy is selected by this representation.
/// </remarks>
internal readonly struct CompactInteger : IComparable<CompactInteger>, IEquatable<CompactInteger>
{
    private readonly Int128 _small;
    private readonly BigInteger _large;

    /// <summary>Creates an exact fixed-width state, including internal arithmetic boundary fixtures.</summary>
    internal CompactInteger(
        Int128 value
    )
    {
        _small = value;
        _large = default;
        IsExpanded = false;
    }

    /// <summary>Creates a widened immutable state from uncorrupted operands.</summary>
    private CompactInteger(
        BigInteger value
    )
    {
        _small = default;
        _large = value;
        IsExpanded = true;
    }

    /// <summary>Gets whether arithmetic has selected the unbounded representation.</summary>
    internal bool IsExpanded { get; }

    /// <summary>Gets the mathematical integer for final projection and cross-representation verification.</summary>
    internal BigInteger Value => IsExpanded
        ? _large
        : _small;

    /// <summary>Imports a native long without allocating an unbounded coefficient representation.</summary>
    internal static CompactInteger From(
        long value
    ) => new(value);

    /// <summary>Constructs a deliberately widened state, including equal-value representation fixtures.</summary>
    internal static CompactInteger FromBigInteger(
        BigInteger value
    ) => new(value);

    /// <summary>Adds with a preflight range proof and exact promotion before fixed-width overflow.</summary>
    internal CompactInteger Add(
        CompactInteger other
    )
    {
        // WHY: The sign-specific bounds themselves fit Int128. Proving the sum first avoids using
        // exceptions for expected promotion and never widens an already wrapped intermediate.
        if (!IsExpanded
            && !other.IsExpanded
            && !((other._small > 0 && _small > Int128.MaxValue - other._small)
                || (other._small < 0 && _small < Int128.MinValue - other._small)))
        {
            return new CompactInteger(checked(_small + other._small));
        }

        return new CompactInteger(Value + other.Value);
    }

    /// <summary>Subtracts directly so representable differences do not require an overflowing negation.</summary>
    internal CompactInteger Subtract(
        CompactInteger other
    )
    {
        // WHY: Direct subtraction can fit even when negating the subtrahend would overflow.
        if (!IsExpanded
            && !other.IsExpanded
            && !((other._small > 0 && _small < Int128.MinValue + other._small)
                || (other._small < 0 && _small > Int128.MaxValue + other._small)))
        {
            return new CompactInteger(checked(_small - other._small));
        }

        return new CompactInteger(Value - other.Value);
    }

    /// <summary>Negates exactly, promoting the fixed-width minimum before its sign changes.</summary>
    internal CompactInteger Negate()
    {
        if (!IsExpanded
            && _small != Int128.MinValue)
        {
            return new CompactInteger(checked(-_small));
        }

        return new CompactInteger(-Value);
    }

    /// <summary>Aligns a decimal coefficient by a positive power without exception-driven promotion.</summary>
    internal CompactInteger MultiplyPositive(
        Int128 factor
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(factor);

        // WHY: Division bounds are safe for a positive factor, including Int128.MinValue. The
        // original coefficient is widened before multiplication when its product cannot fit.
        if (!IsExpanded
            && _small <= Int128.MaxValue / factor
            && _small >= Int128.MinValue / factor)
        {
            return new CompactInteger(checked(_small * factor));
        }

        return new CompactInteger(Value * factor);
    }

    /// <summary>Projects only a final exact value to the declared long result domain.</summary>
    internal long ToInt64()
    {
        if (!TryToInt64(out var value))
        {
            throw new GraphCostRangeException();
        }

        return value;
    }

    /// <summary>Tests public representability without allocating a widened coefficient for a compact value.</summary>
    internal bool TryToInt64(
        out long value
    )
    {
        if (!IsExpanded)
        {
            if (_small < long.MinValue
                || _small > long.MaxValue)
            {
                value = default;

                return false;
            }

            value = (long)_small;

            return true;
        }

        return new ExactInteger(_large).TryToInt64(out value);
    }

    /// <inheritdoc />
    public int CompareTo(
        CompactInteger other
    ) => !IsExpanded && !other.IsExpanded
        ? _small.CompareTo(other._small)
        : Value.CompareTo(other.Value);

    /// <inheritdoc />
    public bool Equals(
        CompactInteger other
    ) => CompareTo(other) == 0;

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is CompactInteger other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value.GetHashCode();
}
