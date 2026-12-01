namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Chooses navigation relative to a position in the effective presentation order.</summary>
[PublicAPI]
public enum SeekDirection
{
    /// <summary>Selects entries after the position, or starts at the beginning.</summary>
    Forward,

    /// <summary>Selects entries before the position, or starts at the end.</summary>
    Backward,
}
