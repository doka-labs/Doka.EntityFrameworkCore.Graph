namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a named typed data role over existing mapped destinations.</summary>
/// <typeparam name="TData">The creation or update payload shape, independent of the host entity.</typeparam>
/// <param name="Name">The explicit role name resolved within a graph source.</param>
[PublicAPI]
public sealed record GraphData<TData>(string Name)
{
    /// <summary>Gets the nonempty role name; it is not an inferred host property name.</summary>
    public string Name { get; } = GraphRoleName.Validate(Name);
}

/// <summary>Validates shared named-role syntax without changing case-sensitive role identity.</summary>
internal static class GraphRoleName
{
    internal static string Validate(
        string name
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return name;
    }
}
