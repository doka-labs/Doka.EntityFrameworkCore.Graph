namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves canonical order separately from the subset of real native source columns.</summary>
internal sealed record GraphBoundKeyComponent(
    int Index,
    IReadOnlyList<string> Path,
    Type ClrType,
    IConventionProperty? Property,
    GraphConstantValue? Literal
)
{
    internal GraphNativeValueFacts? NativeValue { get; set; }
}
