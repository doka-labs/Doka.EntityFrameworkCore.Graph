namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the rebuild prerequisites established by a preview.</summary>
[PublicAPI]
public enum GraphRebuildReadiness
{
    /// <summary>The inspected prerequisites were satisfied at the preview's observation.</summary>
    Ready,

    /// <summary>Known findings prevent the requested rebuild.</summary>
    Blocked,

    /// <summary>The preview could not establish every required prerequisite.</summary>
    Undetermined,

    /// <summary>The graph has no configured derived rebuild target.</summary>
    NoConfiguredTargets,
}
