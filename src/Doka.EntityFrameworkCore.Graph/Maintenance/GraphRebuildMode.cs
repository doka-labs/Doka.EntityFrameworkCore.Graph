namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the explicitly requested rebuild procedure.</summary>
[PublicAPI]
public enum GraphRebuildMode
{
    /// <summary>Uses a qualified scope-specific write pause.</summary>
    WritePaused,

    /// <summary>Uses separately qualified capture, shadow-build, activation and recovery phases.</summary>
    Online,
}
