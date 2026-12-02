namespace Doka.Graph;

/// <summary>
/// Binds the two actual native cost profiles to exact reference arithmetic without a public numeric plugin.
/// </summary>
internal interface IGraphCostArithmetic<TCost, TExact>
    where TCost : struct
    where TExact : struct
{
    /// <summary>Gets the exact additive identity.</summary>
    static abstract TExact Zero { get; }

    /// <summary>Imports one native value without applying intermediate result limits.</summary>
    static abstract TExact Import(
        TCost value
    );

    /// <summary>Adds exact values without rounding or fixed-width overflow.</summary>
    static abstract TExact Add(
        TExact left,
        TExact right
    );

    /// <summary>Recovers one exact edge difference while composing a reversed immutable suffix.</summary>
    static abstract TExact Subtract(
        TExact left,
        TExact right
    );

    /// <summary>Compares mathematical costs independently of representation.</summary>
    static abstract int Compare(
        TExact left,
        TExact right
    );

    /// <summary>Projects only a selected finite winner to its declared native type.</summary>
    static abstract TCost Project(
        TExact value
    );

    /// <summary>Tests provisional result representability without exceptions or a second numeric rule.</summary>
    static abstract bool TryProject(
        TExact exact,
        out TCost value
    );
}
