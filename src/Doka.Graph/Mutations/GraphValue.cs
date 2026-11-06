namespace Doka.Graph;

/// <summary>Distinguishes an omitted mutation input from an explicitly supplied value, including null.</summary>
/// <typeparam name="T">The declared value type; use a nullable type when explicit null is permitted.</typeparam>
/// <remarks>The default value is omitted. This value does not copy or take ownership of a referenced payload.</remarks>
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
    /// <exception cref="InvalidOperationException">This input is omitted.</exception>
    public T Value =>
        IsSpecified
            ? _value
            : throw new InvalidOperationException("An omitted graph input has no supplied value.");
}

/// <summary>Creates typed mutation inputs with explicit presence semantics.</summary>
public static class GraphValue
{
    /// <summary>Marks a value as explicitly supplied, including an explicitly supplied null.</summary>
    /// <typeparam name="T">The declared payload type; use a nullable type when null is permitted.</typeparam>
    /// <param name="value">The supplied payload without copying or taking ownership.</param>
    /// <returns>An input whose value is explicitly present.</returns>
    public static GraphValue<T> Specified<T>(
        T value
    ) => new(value);

    /// <summary>Creates an omitted input without requesting a default-value replacement.</summary>
    /// <typeparam name="T">The declared payload type.</typeparam>
    /// <returns>An input without a supplied value.</returns>
    public static GraphValue<T> Omitted<T>() => default;
}
