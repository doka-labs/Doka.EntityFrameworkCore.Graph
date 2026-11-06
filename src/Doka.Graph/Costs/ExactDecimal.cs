namespace Doka.Graph;

/// <summary>Represents a finite exact decimal sum as an integer coefficient and its actual scale.</summary>
internal readonly struct ExactDecimal : IComparable<ExactDecimal>, IEquatable<ExactDecimal>
{
    /// <summary>Creates an exact state while retaining a supported scale and an unrestricted coefficient.</summary>
    internal ExactDecimal(
        BigInteger coefficient,
        byte scale
    )
    {
        DecimalCoefficient.ValidateScale(scale);
        Coefficient = coefficient;
        Scale = scale;
    }

    /// <summary>Gets the complete coefficient without applying the final decimal range.</summary>
    internal BigInteger Coefficient { get; }

    /// <summary>Gets the actual base-ten scale rather than forcing all states to scale 28.</summary>
    internal byte Scale { get; }

    /// <summary>Imports a native decimal weight without native-decimal intermediate arithmetic.</summary>
    internal static ExactDecimal From(
        decimal value
    )
    {
        var decoded = DecimalCoefficient.Decode(value);

        return new ExactDecimal(decoded.Coefficient, decoded.Scale);
    }

    /// <summary>Adds after exact alignment to the larger required scale.</summary>
    internal ExactDecimal Add(
        ExactDecimal other
    )
    {
        var scale = Math.Max(Scale, other.Scale);

        return new ExactDecimal(Align(scale) + other.Align(scale), scale);
    }

    /// <summary>Subtracts without losing a small value adjacent to a large prefix.</summary>
    internal ExactDecimal Subtract(
        ExactDecimal other
    )
    {
        var scale = Math.Max(Scale, other.Scale);

        return new ExactDecimal(Align(scale) - other.Align(scale), scale);
    }

    /// <summary>Negates the exact coefficient while keeping its scale.</summary>
    internal ExactDecimal Negate() => new(-Coefficient, Scale);

    /// <summary>Projects a final value only when it is exactly representable as decimal.</summary>
    internal decimal ToDecimal() => DecimalCoefficient.ToDecimal(Coefficient, Scale);

    /// <summary>Tests final representability without exceptions for provisional candidate costs.</summary>
    internal bool TryToDecimal(
        out decimal value
    ) => DecimalCoefficient.TryToDecimal(Coefficient, Scale, out value);

    /// <inheritdoc />
    public int CompareTo(
        ExactDecimal other
    )
    {
        if (Scale == other.Scale)
        {
            return Coefficient.CompareTo(other.Coefficient);
        }

        var scale = Math.Max(Scale, other.Scale);

        return Align(scale)
            .CompareTo(other.Align(scale));
    }

    /// <inheritdoc />
    public bool Equals(
        ExactDecimal other
    ) => CompareTo(other) == 0;

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is ExactDecimal other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => DecimalCoefficient.NumericHash(Coefficient, Scale);

    /// <summary>Scales only the operand that needs alignment, preserving the original immutable state.</summary>
    private BigInteger Align(
        byte scale
    ) => Scale == scale
        ? Coefficient
        : Coefficient * DecimalCoefficient.Power(scale - Scale);
}
