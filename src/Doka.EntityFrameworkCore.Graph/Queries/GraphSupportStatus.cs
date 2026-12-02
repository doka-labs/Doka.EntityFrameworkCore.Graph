namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies qualification of the complete provider, mapping, terminal and options combination.</summary>
[PublicAPI]
public enum GraphSupportStatus
{
    /// <summary>The complete combination has no remaining reported prerequisites.</summary>
    Supported,

    /// <summary>The combination requires the reported host or native conditions at execution.</summary>
    Conditional,

    /// <summary>The complete combination cannot execute through a qualified implementation.</summary>
    Unsupported,

    /// <summary>Available metadata cannot establish qualification of this combination.</summary>
    Undetermined,
}
