namespace Doka.Graph;

/// <summary>Distinguishes an omitted value from an explicitly present value, including null.</summary>
/// <typeparam name="T">The declared value type; use a nullable type when explicit null is permitted.</typeparam>
/// <remarks>The default value is omitted. This value does not copy or take ownership of a referenced payload.</remarks>
[PublicAPI]
public readonly struct GraphValue<T>
{
    private readonly T _value;

    /// <summary>Creates an explicitly supplied value without conflating null with omission.</summary>
    internal GraphValue(
        T value
    )
    {
        _value = value;
        IsSpecified = true;
    }

    /// <summary>Gets whether a value was explicitly supplied.</summary>
    public bool IsSpecified { get; }

    /// <summary>Gets the explicitly supplied value, preserving an explicitly supplied null.</summary>
    /// <exception cref="InvalidOperationException">This value is omitted.</exception>
    public T Value => IsSpecified
        ? _value
        : throw new InvalidOperationException("An omitted graph value has no supplied value.");
}

/// <summary>Creates typed values with explicit presence semantics.</summary>
[PublicAPI]
public static class GraphValue
{
    /// <summary>Marks a value as explicitly supplied, including an explicitly supplied null.</summary>
    /// <typeparam name="T">The declared payload type; use a nullable type when null is permitted.</typeparam>
    /// <param name="value">The supplied payload without copying or taking ownership.</param>
    /// <returns>A value whose presence is explicit.</returns>
    public static GraphValue<T> Specified<T>(
        T value
    ) => new(value);

    /// <summary>Creates an omitted value without requesting a default-value replacement.</summary>
    /// <typeparam name="T">The declared payload type.</typeparam>
    /// <returns>A value whose presence is omitted.</returns>
    public static GraphValue<T> Omitted<T>() => default;
}
