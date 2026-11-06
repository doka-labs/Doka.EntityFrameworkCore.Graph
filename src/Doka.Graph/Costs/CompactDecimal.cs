namespace Doka.Graph;

/// <summary>Combines exact decimal scale with the checked, losslessly widening integer coefficient candidate.</summary>
internal readonly struct CompactDecimal : IComparable<CompactDecimal>, IEquatable<CompactDecimal>
{
    /// <summary>Creates a supported scaled state without constraining its intermediate magnitude.</summary>
    internal CompactDecimal(
        CompactInteger coefficient,
        byte scale
    )
    {
        DecimalCoefficient.ValidateScale(scale);
        Coefficient = coefficient;
        Scale = scale;
    }

    /// <summary>Gets the coefficient; its fixed-width or widened representation has the same numeric meaning.</summary>
    internal CompactInteger Coefficient { get; }

    /// <summary>Gets the actual base-ten scale required by the accumulated values.</summary>
    internal byte Scale { get; }

    /// <summary>Imports a native decimal using the same authoritative decoder as the reference.</summary>
    internal static CompactDecimal From(
        decimal value
    )
    {
        var decoded = DecimalCoefficient.Decode(value);

        return new CompactDecimal(new CompactInteger(decoded.Coefficient), decoded.Scale);
    }

    /// <summary>Adds after lossless alignment, expanding before multiplication or addition overflows.</summary>
    internal CompactDecimal Add(
        CompactDecimal other
    )
    {
        var scale = Math.Max(Scale, other.Scale);

        return new CompactDecimal(
            Align(scale)
                .Add(other.Align(scale)),
            scale);
    }

    /// <summary>Subtracts after lossless alignment and preserves compensated large prefixes.</summary>
    internal CompactDecimal Subtract(
        CompactDecimal other
    )
    {
        var scale = Math.Max(Scale, other.Scale);

        return new CompactDecimal(
            Align(scale)
                .Subtract(other.Align(scale)),
            scale);
    }

    /// <summary>Negates through the single fixed-width coefficient arithmetic owner.</summary>
    internal CompactDecimal Negate() => new(Coefficient.Negate(), Scale);

    /// <summary>Projects only an exactly representable final value through the shared native result rule.</summary>
    internal decimal ToDecimal() => DecimalCoefficient.ToDecimal(Coefficient.Value, Scale);

    /// <inheritdoc />
    public int CompareTo(
        CompactDecimal other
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
        CompactDecimal other
    ) => CompareTo(other) == 0;

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is CompactDecimal other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => DecimalCoefficient.NumericHash(Coefficient.Value, Scale);

    /// <summary>Uses the common coefficient owner rather than duplicating fixed-width overflow rules.</summary>
    private CompactInteger Align(
        byte scale
    ) => Scale == scale
        ? Coefficient
        : Coefficient.MultiplyPositive(DecimalCoefficient.SmallPower(scale - Scale));
}
