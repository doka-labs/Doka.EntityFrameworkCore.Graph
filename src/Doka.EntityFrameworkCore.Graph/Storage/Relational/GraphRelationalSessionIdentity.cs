namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks provider-owned physical session identity without interpreting native connection state.</summary>
internal abstract class GraphRelationalSessionIdentity
{
    /// <summary>Rejects a replaced physical session or a provider-specific invalid native state.</summary>
    internal abstract void Validate();
}
