namespace Doka.Graph;

/// <summary>Identifies complete generated-identity readback paths independently of insertion transport.</summary>
internal enum GraphGeneratedCaptureStrategy
{
    /// <summary>Resolves and validates one complete original immediately after each native insertion.</summary>
    Rowwise,

    /// <summary>Reads bounded groups of complete originals using explicit native locator/ordinal attribution.</summary>
    BundledReadback,
}
