namespace Doka.EntityFrameworkCore.Graph;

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
