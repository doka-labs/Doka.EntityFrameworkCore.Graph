namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Consumes one validated adjacency generation inside the operation's existing Host read view.</summary>
/// <remarks>
/// This owner never creates coverage, allocates compact references or acquires writer locks.
/// Original source/admission queries remain authoritative for payloads, participation and provenance.
/// </remarks>
internal sealed partial class MySqlGraphAdjacencyRead
{
    private readonly GraphInstanceKey _graphKey;

    private readonly GraphAdjacencyDescriptor _layout;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _scope;
    private readonly MySqlGraphSession _session;
    private readonly Dictionary<GraphAdjacencyTableRole, IEntityType> _tables = [];
    private ulong _generation;
    private string? _originalArcIndex;

    private MySqlGraphAdjacencyRead(
        MySqlGraphSession session,
        GraphInstanceKey graphKey
    )
    {
        _session = session;
        _graphKey = graphKey;
        _layout = session.Descriptor.Adjacency
            ?? throw Invalid("An adjacency read requires its actual configured layout.");

        var scopeKey = session
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        _scope = scopeKey is null
            ? [(byte)1]
            : graphKey.Split(scopeKey);

        // WHY: Bind each indexed adjacency table to the required model entity before constructing the native reader.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _layout.Tables.Count; index++)
        {
            var role = _layout.Tables[index];
            _tables.Add(
                role.Role,
                session.Context.Model.FindEntityType(role.EntityName)
                ?? throw Invalid("A configured adjacency role is absent from the actual model."));
        }
    }

    /// <summary>Qualifies only the actually consumed generation in the same coherent native read scope.</summary>
    internal static async ValueTask<MySqlGraphAdjacencyRead> OpenAsync(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        var owner = new MySqlGraphAdjacencyRead(session, graphKey);
        await owner
            .QualifyAsync(cancellationToken)
            .ConfigureAwait(false);

        return owner;
    }

    /// <summary>Restricts original candidates through an indexed endpoint and complete original decoder.</summary>
    internal Expression IncidentOriginal(
        GraphSourceDescriptor source,
        Expression original,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    )
    {
        _session.Validate(cancellationToken: _session.Execution.CancellationToken);
        var named = _session.Descriptor.IsMultigraph;
        var arcType = Table(
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var arc = Expression.Parameter(arcType.ClrType, "adjacentArc");
        var decoder = _layout.Originals.Single(item => item.SourcePaths.Contains(
            source.Path,
            StringComparer.Ordinal));

        var endpoint = Endpoint(arcType, arc, anchor, direction);
        Expression originalMatch;

        if (named)
        {
            // WHY: A locking derived root cannot rely on the optimizer to infer the key
            // equality through the nested owner. Keep its native index predicate explicit.
            endpoint = Expression.AndAlso(
                endpoint,
                GraphRelationalAdjacencyIdentity.LogicalOriginal(
                    arcType,
                    arc,
                    source,
                    original));

            var ownerType = Table(GraphAdjacencyTableRole.MultiOwner);
            var owner = Expression.Parameter(ownerType.ClrType, "originalOwner");
            var match = MatchNamed(ownerType, owner, arcType, arc);
            match = Expression.AndAlso(match, MatchOriginal(ownerType, owner, decoder, original));

            // WHY: An owner-led semijoin inside the arc aggregate loses the arc's direct logical
            // key lookup and can scan the generation per original. Retain both correlated probes.
            originalMatch = GraphRelationalAdjacencyIdentity.HasOriginal(
                Root(ownerType),
                Expression.Lambda(match, owner));
        }
        else
        {
            originalMatch = MatchOriginal(arcType, arc, decoder, original);
        }

        return GraphRelationalAdjacencyIdentity.HasOriginal(
            Root(arcType, originalLookup: named),
            Expression.Lambda(Expression.AndAlso(endpoint, originalMatch), arc));
    }

    private IEntityType Table(
        GraphAdjacencyTableRole role
    ) => _tables[role];

    private static Expression Property(
        IEntityType metadata,
        Expression row,
        string name
    ) => MySqlGraphProjection.Property(
        row,
        metadata.FindProperty(name)
        ?? throw Invalid("A selected adjacency decoder column is absent from its actual model."));

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ActiveGeneration(
        ulong? Generation,
        byte? Proof,
        byte[]? Shape,
        int Format,
        byte[] Digest,
        byte[] Document,
        byte Coverage
    );
}
