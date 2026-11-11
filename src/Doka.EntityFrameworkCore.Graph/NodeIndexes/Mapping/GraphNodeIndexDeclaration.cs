namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains explicit per-source roles until immutable index descriptors are captured.</summary>
internal sealed class GraphNodeIndexDeclaration
{
    internal GraphNodeIndexDeclaration(
        string name,
        GraphNodeIndexKind kind,
        Type? sortKeyType
    )
    {
        Name = name;
        Kind = kind;
        SortKeyType = sortKeyType;
    }

    internal string Name { get; }
    internal GraphNodeIndexKind Kind { get; }
    internal Type? SortKeyType { get; }
    internal GraphNodeIndexStorage? Storage { get; set; }
    internal GraphNodeIndexVisibility? Visibility { get; set; }
    internal LambdaExpression? Membership { get; set; }
    internal List<LambdaExpression> Coordinates { get; private set; } = [];
    internal GraphSelection? SortKey { get; set; }
    internal bool Descending { get; set; }
    internal GraphNodeIndexNullOrder NullOrder { get; set; }
    internal string? TablePrefix { get; set; }
    internal string? Schema { get; set; }

    /// <summary>Compares complete declarations without invoking selectors or erasing their ordered axes.</summary>
    internal bool EquivalentTo(
        GraphNodeIndexDeclaration other
    )
    {
        if (Name != other.Name
            || Kind != other.Kind
            || SortKeyType != other.SortKeyType
            || Storage != other.Storage
            || Visibility != other.Visibility
            || Descending != other.Descending
            || NullOrder != other.NullOrder
            || TablePrefix != other.TablePrefix
            || Schema != other.Schema
            || !GraphDeclarationMerge.Equivalent(Membership, other.Membership)
            || !GraphDeclarationMerge.Equivalent(SortKey, other.SortKey)
            || Coordinates.Count != other.Coordinates.Count)
        {
            return false;
        }

        // WHY: Equal coordinate sets in a different axis order describe a different index contract.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var axis = 0; axis < Coordinates.Count; axis++)
        {
            if (!GraphDeclarationMerge.Equivalent(Coordinates[axis], other.Coordinates[axis]))
            {
                return false;
            }
        }

        return true;
    }

    internal GraphNodeIndexDeclaration Clone()
    {
        var copy = (GraphNodeIndexDeclaration)MemberwiseClone();
        copy.Coordinates = [.. Coordinates];

        return copy;
    }
}
