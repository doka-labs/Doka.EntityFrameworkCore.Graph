namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects one typed data terminal for metadata inspection.</summary>
[PublicAPI]
public enum GraphDataMutationOperation
{
    /// <summary>Replaces explicitly supplied mapped values.</summary>
    Replace,

    /// <summary>Updates selected mapped fields.</summary>
    Update,
}
