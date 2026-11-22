namespace Doka.Graph;

/// <summary>Reports an exact final cost outside its declared long or decimal result domain.</summary>
/// <remarks>Large intermediate values remain valid; only the selected result is projected.</remarks>
[PublicAPI]
public sealed class GraphCostRangeException : GraphException
{
    /// <summary>Creates the classified exact-result failure without embedding numeric data in its message.</summary>
    internal GraphCostRangeException()
        : base(
            GraphErrorCode.ResultNotRepresentable,
            "The exact graph cost cannot be represented by its declared result type.") { }
}
