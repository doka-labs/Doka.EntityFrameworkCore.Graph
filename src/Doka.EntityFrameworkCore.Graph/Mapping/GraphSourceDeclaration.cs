namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Holds common roles and feature-specific declarations for one existing host source.</summary>
internal sealed class GraphSourceDeclaration
{
    internal GraphSourceDeclaration(
        Type entityType,
        GraphSourceKind kind,
        string? entityTypeName = null
    )
    {
        EntityType = entityType;
        Kind = kind;
        EntityTypeName = entityTypeName;
    }

    internal Type EntityType { get; }
    internal GraphSourceKind Kind { get; }
    internal string? EntityTypeName { get; }

    /// <summary>Keeps ordinary paths stable while distinguishing explicitly selected EF roots.</summary>
    internal string Identity => EntityTypeName is { } name
        ? EntityType.FullName
        + "#"
        + name.Length.ToString(CultureInfo.InvariantCulture)
        + ":"
        + name
        : EntityType.FullName ?? EntityType.Name;

    internal bool GraphOwned { get; set; }
    internal GraphSelection? GraphKey { get; set; }
    internal GraphSelection? Version { get; set; }
    internal GraphSelection? Incarnation { get; set; }
    internal List<LambdaExpression> SourcePredicates { get; private set; } = [];
    internal List<GraphDataDeclaration> Data { get; private set; } = [];
    internal GraphPrivateProofDeclaration? PrivateProofs { get; set; }
    internal GraphNodeDeclaration? Node { get; set; }
    internal GraphEdgeDeclaration? Edge { get; set; }
    internal GraphWindowDeclaration? Window { get; set; }
    internal GraphRecurrenceDeclaration? Recurrence { get; set; }
    internal GraphDurationRowDeclaration? DurationSection { get; set; }

    internal GraphSourceDeclaration Clone()
    {
        var copy = (GraphSourceDeclaration)MemberwiseClone();
        copy.SourcePredicates = [.. SourcePredicates];
        copy.Data = Data.ConvertAll(data => data.Clone());
        copy.PrivateProofs = PrivateProofs?.Clone();
        copy.Node = Node?.Clone();
        copy.Edge = Edge?.Clone();
        copy.Window = Window?.Clone();
        copy.Recurrence = Recurrence?.Clone();
        copy.DurationSection = DurationSection?.Clone();

        return copy;
    }
}
