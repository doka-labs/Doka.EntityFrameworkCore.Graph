namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a delivered operation on one addressed logical edge.</summary>
[PublicAPI]
public enum GraphEdgeMutationOperation
{
    /// <summary>Inspects idempotent addition with explicitly supplied original-edge structure.</summary>
    Ensure,

    /// <summary>Inspects unconditional idempotent removal of the addressed logical edge.</summary>
    Remove,

    /// <summary>Inspects reading an addressed version and incarnation proof.</summary>
    ReadVersion,

    /// <summary>Inspects atomic replacement with an explicitly named independent edge.</summary>
    ReplaceWithNamed,

    /// <summary>Inspects atomic replacement with a newly generated independent edge.</summary>
    ReplaceWithNew,

    /// <summary>Inspects removal with an explicit Host feature cleanup callback.</summary>
    RemoveUsingHost,
}
