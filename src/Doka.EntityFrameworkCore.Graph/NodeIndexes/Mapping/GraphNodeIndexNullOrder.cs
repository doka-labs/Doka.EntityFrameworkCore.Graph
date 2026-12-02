namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Defines explicit placement of null components in an ordered index.</summary>
[PublicAPI]
public enum GraphNodeIndexNullOrder
{
    /// <summary>Does not admit nullable sort components.</summary>
    Unspecified,

    /// <summary>Places null before every nonnull component.</summary>
    First,

    /// <summary>Places null after every nonnull component.</summary>
    Last,
}
