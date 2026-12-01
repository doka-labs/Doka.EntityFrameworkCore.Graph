namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    /// <summary>Retains only qualified complete access paths without losing shorter eligible purposes.</summary>
    /// <param name="scenario">The independently specified coverage boundary.</param>
    /// <param name="expected">The stable selected purpose positions.</param>
    [Theory]
    [InlineData("left-prefix", new[] { 1, 2 })]
    [InlineData("ineligible-longer", new[] { 0, 2 })]
    [InlineData("different-order", new[] { 0, 1 })]
    [InlineData("equal-duplicates", new[] { 0 })]
    public void Covers_ResultLookup_CoverPreservesNativeEligibilityAndColumnOrder(
        string scenario,
        int[] expected
    )
    {
        // Arrange
        IReadOnlyList<IReadOnlyList<string>> tuples = scenario switch
        {
            "different-order" => [["S0", "T0"], ["T0", "S0", "O0"]],
            "equal-duplicates" => [["K0"], ["K0"]],
            _ => [["S0", "T0"], ["S0", "T0", "O0", "K0"], ["K0"]],
        };

        bool[] eligible = scenario switch
        {
            "ineligible-longer" => [true, false, true],
            "different-order" or "equal-duplicates" => [true, true],
            _ => [true, true, true],
        };

        // Act
        var selected = GraphResultLookupLayout.Covers(tuples, eligible);

        // Assert
        Assert.Equal(expected, selected);
    }
}
