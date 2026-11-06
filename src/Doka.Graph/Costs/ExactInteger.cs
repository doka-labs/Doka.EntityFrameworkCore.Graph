namespace Doka.Graph;

/// <summary>Provides the unbounded integer reference for exact path-cost accumulation.</summary>
internal readonly struct ExactInteger : IComparable<ExactInteger>, IEquatable<ExactInteger>
{
    /// <summary>Creates an internal exact state without restricting intermediate magnitudes.</summary>
    internal ExactInteger(
        BigInteger value
    )
    {
        Value = value;
    }

    /// <summary>Gets the exact integer used by arithmetic verification and qualified state projection.</summary>
    internal BigInteger Value { get; }

    /// <summary>Imports one native signed integer weight without conversion through decimal.</summary>
    internal static ExactInteger From(
        long value
    ) => new(value);

    /// <summary>Adds two exact states without applying the public result range.</summary>
    internal ExactInteger Add(
        ExactInteger other
    ) => new(Value + other.Value);

    /// <summary>Subtracts exact states, including prefixes outside the final result range.</summary>
    internal ExactInteger Subtract(
        ExactInteger other
    ) => new(Value - other.Value);

    /// <summary>Negates without losing the magnitude of a minimum fixed-width integer.</summary>
    internal ExactInteger Negate() => new(-Value);

    /// <summary>Projects a proved result to its declared native type without rounding or saturation.</summary>
    internal long ToInt64()
    {
        if (!TryToInt64(out var value))
        {
            throw new GraphCostRangeException();
        }

        return value;
    }

    /// <summary>Tests final representability without throwing for an ordinary provisional label.</summary>
    internal bool TryToInt64(
        out long value
    )
    {
        if (Value < long.MinValue
            || Value > long.MaxValue)
        {
            value = default;

            return false;
        }

        value = (long)Value;

        return true;
    }

    /// <inheritdoc />
    public int CompareTo(
        ExactInteger other
    ) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public bool Equals(
        ExactInteger other
    ) => Value.Equals(other.Value);

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is ExactInteger other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value.GetHashCode();
}
