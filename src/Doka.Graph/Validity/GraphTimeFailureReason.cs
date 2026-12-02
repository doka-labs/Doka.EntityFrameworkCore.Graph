namespace Doka.Graph;

/// <summary>Classifies invalid graph time input without relying on a human-readable message.</summary>
[PublicAPI]
public enum GraphTimeFailureReason
{
    /// <summary>The converted UTC start is later than the converted UTC end.</summary>
    ReversedWindow,

    /// <summary>The converted UTC bounds are equal before reducing stored precision.</summary>
    EmptyWindow,

    /// <summary>A positive interval becomes empty after reducing its stored precision.</summary>
    CollapsedWindow,

    /// <summary>A finer stored value was supplied under an explicit exact-precision policy.</summary>
    PrecisionLoss,

    /// <summary>An explicitly configured input converter returned a value without UTC kind.</summary>
    ConverterDidNotReturnUtc,
}
