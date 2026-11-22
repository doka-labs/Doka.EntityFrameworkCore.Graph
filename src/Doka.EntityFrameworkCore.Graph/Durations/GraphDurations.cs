namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one named duration mapping used by explicitly temporal operations.</summary>
/// <param name="Name">The nonempty mapping role name.</param>
[PublicAPI]
public sealed record GraphDurations(string Name)
{
    /// <summary>Gets the explicit role name resolved against the graph's duration declarations.</summary>
    public string Name { get; } = GraphRoleName.Validate(Name);
}
