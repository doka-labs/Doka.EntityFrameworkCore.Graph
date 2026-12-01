namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains an owned scalar projection without borrowing a context or an entity.</summary>
internal sealed class GraphVersionState
{
    internal GraphVersionState(
        GraphVersionRole role,
        GraphReferenceDomain domain,
        IReadOnlyList<GraphVersionField> graph,
        string source,
        IReadOnlyList<GraphVersionField> address,
        GraphVersionProof version,
        GraphVersionProof incarnation,
        GraphVersionProof? instanceIncarnation = null,
        IReadOnlyList<GraphVersionIdentity>? logicalIdentity = null,
        EdgeKind? kind = null
    )
    {
        Role = role;
        Domain = domain;
        Graph = Copy(graph);
        Source = source;
        Address = Copy(address);
        Version = CopyProof(version);
        Incarnation = CopyProof(incarnation);
        InstanceIncarnation = instanceIncarnation is null
            ? null
            : CopyProof(instanceIncarnation);

        LogicalIdentity = Array.AsReadOnly(
            (logicalIdentity ?? [])
            .Select(identity => identity with
            {
                Values = Copy(identity.Values),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

        Kind = kind;
    }

    internal GraphVersionRole Role { get; }
    internal GraphReferenceDomain Domain { get; }
    internal IReadOnlyList<GraphVersionField> Graph { get; }
    internal string Source { get; }
    internal IReadOnlyList<GraphVersionField> Address { get; }
    internal GraphVersionProof Version { get; }
    internal GraphVersionProof Incarnation { get; }
    internal GraphVersionProof? InstanceIncarnation { get; }
    internal IReadOnlyList<GraphVersionIdentity> LogicalIdentity { get; }
    internal EdgeKind? Kind { get; }

    private static ReadOnlyCollection<GraphVersionField> Copy(
        IReadOnlyList<GraphVersionField> values
    ) => Array.AsReadOnly(
        values
            .Select(value => value with
            {
                Value = GraphScalarValueCodec.Clone(value.Value),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    private static GraphVersionProof CopyProof(
        GraphVersionProof proof
    ) => proof with
    {
        Address = Copy(proof.Address),
        Value = GraphScalarValueCodec.Clone(proof.Value),
    };
}
