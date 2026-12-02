namespace Doka.Graph;

/// <summary>Identifies one explicitly Host-owned online rebuilding responsibility.</summary>
[PublicAPI]
public enum GraphRebuildPhaseKind
{
    /// <summary>Establishes durable capture while preserving the complete active guard.</summary>
    PrepareCapture,

    /// <summary>Copies a bounded batch of current missing owners into the captured target.</summary>
    Build,

    /// <summary>Validates and atomically publishes complete replacement coverage.</summary>
    Activate,

    /// <summary>Retires obsolete captured state after committed activation is proved.</summary>
    Cleanup,

    /// <summary>Recovers an interrupted capture without removing complete active protection.</summary>
    Abort,
}
