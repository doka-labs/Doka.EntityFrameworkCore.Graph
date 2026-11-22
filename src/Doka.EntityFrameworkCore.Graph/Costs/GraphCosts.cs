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

/// <summary>Identifies one named nonnegative long or decimal cost role.</summary>
/// <typeparam name="TCost">The exact numeric type supplied by the supported factory.</typeparam>
[PublicAPI]
public sealed class GraphCosts<TCost>
    where TCost : struct
{
    internal GraphCosts(
        string name
    )
    {
        Name = GraphRoleName.Validate(name);
    }

    /// <summary>Gets the explicit role name, independently of any host property name.</summary>
    public string Name { get; }
}

/// <summary>Identifies one named signed long or decimal cost role.</summary>
/// <typeparam name="TCost">The exact numeric type supplied by the supported signed factory.</typeparam>
[PublicAPI]
public sealed class GraphSignedCosts<TCost>
    where TCost : struct
{
    internal GraphSignedCosts(
        string name
    )
    {
        Name = GraphRoleName.Validate(name);
    }

    /// <summary>Gets the explicit signed role name.</summary>
    public string Name { get; }
}
