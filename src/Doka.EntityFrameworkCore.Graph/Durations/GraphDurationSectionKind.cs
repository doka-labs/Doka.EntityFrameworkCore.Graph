namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes explicitly mapped constant and linear duration-section rows.</summary>
[PublicAPI]
public enum GraphDurationSectionKind
{
    /// <summary>Use one nonnegative duration throughout the departure interval.</summary>
    Constant,

    /// <summary>Evaluate the explicit exact rational rate from the mapped UTC origin.</summary>
    Linear,
}
