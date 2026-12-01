namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Creates the supported exact cost handles with explicit sign semantics.</summary>
[PublicAPI]
public static class GraphCosts
{
    /// <summary>Names a nonnegative exact long cost role.</summary>
    /// <param name="name">The nonempty mapping role name.</param>
    /// <returns>The typed nonnegative handle.</returns>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "D-067: This factory explicitly selects the supported exact cost number type.")]
    public static GraphCosts<long> Int64(
        string name
    ) => new(name);

    /// <summary>Names a nonnegative exact decimal cost role.</summary>
    /// <param name="name">The nonempty mapping role name.</param>
    /// <returns>The typed nonnegative handle.</returns>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "D-067: This factory explicitly selects the supported exact cost number type.")]
    public static GraphCosts<decimal> Decimal(
        string name
    ) => new(name);

    /// <summary>Names a signed exact long cost role.</summary>
    /// <param name="name">The nonempty mapping role name.</param>
    /// <returns>The typed signed handle.</returns>
    public static GraphSignedCosts<long> SignedInt64(
        string name
    ) => new(name);

    /// <summary>Names a signed exact decimal cost role.</summary>
    /// <param name="name">The nonempty mapping role name.</param>
    /// <returns>The typed signed handle.</returns>
    public static GraphSignedCosts<decimal> SignedDecimal(
        string name
    ) => new(name);
}
