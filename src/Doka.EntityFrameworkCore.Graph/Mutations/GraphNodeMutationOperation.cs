namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a node lifecycle operation for metadata-only capability inspection.</summary>
[PublicAPI]
public enum GraphNodeMutationOperation
{
    /// <summary>Reads declared version and incarnation proof without a source mutation.</summary>
    ReadVersion,

    /// <summary>Ensures explicit participation without replacing existing values.</summary>
    Ensure,

    /// <summary>Removes explicit participation only when no incident original remains.</summary>
    Remove,

    /// <summary>Atomically removes explicit participation and its incident originals.</summary>
    Detach,

    /// <summary>Coordinates actual Host addition and verifies the resulting participation.</summary>
    AddUsingHost,

    /// <summary>Coordinates actual Host removal with Restrict semantics.</summary>
    RemoveUsingHost,

    /// <summary>Coordinates actual Host removal with explicit incident-original deletion.</summary>
    DetachUsingHost,
}
