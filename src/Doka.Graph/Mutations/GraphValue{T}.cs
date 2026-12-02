namespace Doka.Graph;

/// <summary>Distinguishes an omitted value from an explicitly present value, including null.</summary>
/// <typeparam name="T">The declared value type; use a nullable type when explicit null is permitted.</typeparam>
/// <remarks>The default value is omitted. This value does not copy or take ownership of a referenced payload.</remarks>
[PublicAPI]
public readonly struct GraphValue<T>
{
    /// <summary>Creates an explicitly supplied value without conflating null with omission.</summary>
    internal GraphValue(
        T value
    )
    {
        Value = value;
        IsSpecified = true;
    }

    /// <summary>Gets whether a value was explicitly supplied.</summary>
    public bool IsSpecified { get; }

    /// <summary>Gets the explicitly supplied value, preserving an explicitly supplied null.</summary>
    /// <exception cref="InvalidOperationException">This value is omitted.</exception>
    public T Value => IsSpecified
        ? field
        : throw new InvalidOperationException("An omitted graph value has no supplied value.");
}
