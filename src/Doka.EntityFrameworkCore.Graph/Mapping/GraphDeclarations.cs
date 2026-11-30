namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains configuration only until the model compiler publishes immutable descriptors.</summary>
internal sealed class GraphDefinitionDeclaration
{
    internal GraphDefinitionDeclaration(
        Type accessType
    )
    {
        AccessType = accessType;
    }

    internal Type AccessType { get; }
    internal string? Identity { get; set; }
    internal GraphKind? Kind { get; set; }
    internal bool IsMultigraph { get; set; }
    internal bool AllowSelfEdges { get; set; }
    internal GraphFixedInstanceDeclaration? FixedInstance { get; set; }
    internal GraphPrivateProofDeclaration? PrivateInstanceProofs { get; set; }
    internal GraphTimeDeclaration? Time { get; set; }
    internal GraphWorksetDeclaration? Workset { get; set; }
    internal GraphAdjacencyDeclaration? Adjacency { get; set; }
    internal List<GraphSourceDeclaration> Sources { get; private set; } = [];
    internal List<GraphHostReadProofDeclaration> HostReadProofs { get; private set; } = [];

    internal GraphDefinitionDeclaration Clone()
    {
        var copy = (GraphDefinitionDeclaration)MemberwiseClone();
        copy.PrivateInstanceProofs = PrivateInstanceProofs?.Clone();
        copy.Time = Time?.Clone();
        copy.Sources = Sources.ConvertAll(source => source.Clone());

        // WHY: Published declarations are never mutated; replacing this list keeps HasGraph rollback atomic.
        copy.HostReadProofs = [.. HostReadProofs];

        return copy;
    }

    internal GraphSourceDeclaration Source(
        Type entityType,
        GraphSourceKind kind,
        string? entityTypeName = null
    ) => GraphSourceSelection.Get(Sources, entityType, kind, entityTypeName);
}

/// <summary>Distinguishes physical source roles without collapsing participation into host population.</summary>
internal enum GraphSourceKind { Instance, Node, HostNode, Edge, Window, Recurrence, DurationSection }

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

/// <summary>Uses one source identity rule for main and nested declarations.</summary>
internal static class GraphSourceSelection
{
    internal static GraphSourceDeclaration Get(
        List<GraphSourceDeclaration> sources,
        Type entityType,
        GraphSourceKind kind,
        string? entityTypeName = null
    )
    {
        var existing = sources.Find(item => item.EntityType == entityType
            && item.Kind == kind
            && string.Equals(item.EntityTypeName, entityTypeName, StringComparison.Ordinal));

        if (existing is not null)
        {
            return existing;
        }

        var source = new GraphSourceDeclaration(entityType, kind, entityTypeName);
        sources.Add(source);

        return source;
    }
}

/// <summary>Preserves the canonical type and typed value of an explicitly fixed instance.</summary>
internal abstract record GraphFixedInstanceDeclaration(Type KeyType)
{
    internal abstract GraphInstanceKey Instance { get; }
}

/// <summary>Retains the actual key value without a serialized or hashed identity surrogate.</summary>
internal sealed record GraphFixedInstanceDeclaration<TKey>(TKey Key)
    : GraphFixedInstanceDeclaration(typeof(TKey))
    where TKey : notnull
{
    internal override GraphInstanceKey Instance => field ??= GraphInstanceKey.Of(Key);
}

/// <summary>Owns the single transient model annotation consumed and removed by finalization.</summary>
internal static class GraphDeclarationStore
{
    internal const string AnnotationName = "Doka:Graph:Declarations";

    internal static IReadOnlyList<GraphDefinitionDeclaration> Get(
        IMutableModel model
    ) => model.FindAnnotation(AnnotationName)
            ?.Value as IReadOnlyList<GraphDefinitionDeclaration>
        ?? [];

    internal static void Set(
        IMutableModel model,
        GraphDefinitionDeclaration declaration
    )
    {
        var definitions = new List<GraphDefinitionDeclaration>(Get(model));
        var index = definitions.FindIndex(item => item.AccessType == declaration.AccessType);

        if (index < 0)
        {
            definitions.Add(declaration);
        }
        else
        {
            definitions[index] = declaration;
        }

        model.SetAnnotation(AnnotationName, definitions.AsReadOnly());
    }
}

/// <summary>Rejects conflicting repeated roles while allowing structurally equivalent expressions.</summary>
internal static class GraphDeclarationMerge
{
    internal static T Select<T>(
        T? current,
        T next,
        string role
    )
        where T : class
    {
        ArgumentNullException.ThrowIfNull(next);

        if (current is not null
            && !Equivalent(current, next))
        {
            throw new InvalidOperationException($"The graph role '{role}' is already configured differently.");
        }

        return current ?? next;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static bool Equivalent(
        object? left,
        object? right
    ) => (left, right) switch
    {
        (LambdaExpression first, LambdaExpression second) =>
            ExpressionEqualityComparer.Instance.Equals(first, second),
        (GraphSelection first, GraphSelection second) => first.EquivalentTo(second),
        _ => Equals(left, right),
    };
}
