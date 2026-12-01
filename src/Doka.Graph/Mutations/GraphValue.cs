namespace Doka.Graph;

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
