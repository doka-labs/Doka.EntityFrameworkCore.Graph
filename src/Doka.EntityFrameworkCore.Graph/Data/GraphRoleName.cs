namespace Doka.EntityFrameworkCore.Graph;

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
