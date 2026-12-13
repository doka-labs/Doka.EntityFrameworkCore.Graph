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
    internal bool RequireMariaDbJournal { get; set; }
    internal bool PreferChangeJournal { get; set; }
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
