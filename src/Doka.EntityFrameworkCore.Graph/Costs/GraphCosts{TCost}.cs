namespace Doka.EntityFrameworkCore.Graph;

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
